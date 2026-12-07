// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

using EchoPhase.DAL.Postgres;
using EchoPhase.DAL.Postgres.Models;
using EchoPhase.Notes;
using EchoPhase.Types.Changes;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace EchoPhase.Server.Tests
{
    /// <summary>NoteService's rules (titles, access, sharing, reminders) on EF's in-memory provider.</summary>
    public class NoteServiceTests : IDisposable
    {
        private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 10, 25, 12, 0, 0, TimeSpan.Zero));
        private readonly string _dbName = Guid.NewGuid().ToString();
        private readonly InMemoryDatabaseRoot _root = new();
        private readonly PostgresContext _db;
        private readonly RecordingEvents _events = new();
        private readonly RecordingDataChanges _changes = new();
        private readonly User _alice;
        private readonly User _bob;
        private readonly User _carol;

        public NoteServiceTests()
        {
            _db = new PostgresContext(new DbContextOptionsBuilder<PostgresContext>()
                .UseInMemoryDatabase(_dbName, _root)
                .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
                .Options);
            _alice = new User("Alice") { UserName = "alice", NormalizedUserName = "ALICE" };
            _bob = new User("Bob") { UserName = "bob", NormalizedUserName = "BOB" };
            _carol = new User("Carol") { UserName = "carol", NormalizedUserName = "CAROL" };
            _db.Users.AddRange(_alice, _bob, _carol);
            _db.SaveChanges();
        }

        public void Dispose() => _db.Dispose();

        private static CancellationToken Ct => TestContext.Current.CancellationToken;

        private NoteService Notes() => new(_db, _events, _time, NullLogger<NoteService>.Instance, _changes);

        private async Task<Note> Create(User owner, string? title, string body = "text", bool pinned = false)
            => (await Notes().CreateAsync(owner.Id, new NoteInput(title, body, pinned), Ct)).Ok().Note;

        [Fact]
        public async Task Create_WithoutATitle_TakesTheFirstLine()
        {
            var note = await Create(_alice, "  ", "\n\n## Groceries\n- milk");

            Assert.Equal("Groceries", note.Title);
        }

        [Fact]
        public async Task Create_EmptyNote_IsRefused()
        {
            var result = await Notes().CreateAsync(_alice.Id, new NoteInput(" ", ""), Ct);

            Assert.Equal(NoteErrors.Invalid, result.Error.Code);
            Assert.Equal("body", result.Error.Field);
        }

        [Fact]
        public async Task TooLongTitle_NamesTheField()
        {
            var result = await Notes().CreateAsync(_alice.Id, new NoteInput(new string('t', 201), "x"), Ct);

            Assert.Equal("title", result.Error.Field);
        }

        [Fact]
        public async Task List_HasOwnAndSharedNotes_PinnedFirst()
        {
            var old = await Create(_alice, "old", pinned: true);
            _time.Advance(TimeSpan.FromMinutes(1));
            var recent = await Create(_alice, "recent");
            _time.Advance(TimeSpan.FromMinutes(1));
            var bobs = await Create(_bob, "bob's");
            await Create(_carol, "carol's");
            await Notes().ShareAsync(_bob.Id, bobs.Id, "alice", canEdit: false, Ct);

            var list = (await Notes().ListAsync(_alice.Id, null, 100, null, Ct)).Ok().Items;

            // Pinned first, then the latest change first.
            Assert.Equal(["old", "bob's", "recent"], list.Select(v => v.Note.Title));
            Assert.Equal(3, list.Count);
            Assert.Equal(NoteAccess.Read, list.Single(v => v.Note.Id == bobs.Id).Access);
            Assert.Equal("bob", list.Single(v => v.Note.Id == bobs.Id).Note.Owner?.UserName);
            Assert.DoesNotContain(list, v => v.Note.Title == "carol's");
        }

        [Fact]
        public async Task List_SearchesTitleAndText_IgnoringCase()
        {
            await Create(_alice, "Shopping", "Milk and bread");
            await Create(_alice, "Ideas", "a bot that says hi");

            var found = (await Notes().ListAsync(_alice.Id, "MILK", 100, null, Ct)).Ok().Items;

            Assert.Equal(["Shopping"], found.Select(v => v.Note.Title));
        }

        [Fact]
        public async Task List_InPages_HasEveryNoteOnce_InOrder_AndNoCursorAfterTheLast()
        {
            var expected = new List<string>();
            for (int i = 0; i < 5; i++)
            {
                await Create(_alice, $"n{i}", pinned: i == 1);
                _time.Advance(TimeSpan.FromMinutes(1));
            }
            // Two with the same time: the id decides, and neither is lost.
            await Create(_alice, "same-a");
            await Create(_alice, "same-b");
            var all = (await Notes().ListAsync(_alice.Id, null, 100, null, Ct)).Ok().Items.Select(v => v.Note.Title).ToList();

            var seen = new List<string>();
            string? after = null;
            int pages = 0;
            do
            {
                var page = (await Notes().ListAsync(_alice.Id, null, 2, after, Ct)).Ok();
                seen.AddRange(page.Items.Select(v => v.Note.Title));
                after = page.NextCursor;
                pages++;
            }
            while (after is not null && pages < 10);

            Assert.Equal(7, all.Count);
            Assert.Equal("n1", all[0]);
            Assert.Equal(all, seen);
            Assert.Equal(4, pages);
        }

        [Fact]
        public async Task ACursorThisListDidNotGive_IsRefused()
        {
            var result = await Notes().ListAsync(_alice.Id, null, 10, "not a cursor", Ct);

            Assert.Equal(NoteErrors.Invalid, result.Error.Code);
            Assert.Equal("cursor", result.Error.Field);
            Assert.Null(NoteCursor.Decode(""));
            var cursor = new NoteCursor(true, new DateTime(2026, 12, 5, 0, 0, 0, DateTimeKind.Utc), Guid.NewGuid());
            Assert.Equal(cursor, NoteCursor.Decode(NoteCursor.Encode(cursor)));
        }

        [Fact]
        public async Task OthersNote_IsNotFound()
        {
            var note = await Create(_alice, "secret");

            Assert.Equal(NoteErrors.NotFound, (await Notes().GetAsync(_bob.Id, note.Id, Ct)).Error.Code);
            Assert.Equal(NoteErrors.NotFound,
                (await Notes().UpdateAsync(_bob.Id, note.Id, new NoteInput("x", "y"), Ct)).Error.Code);
        }

        [Fact]
        public async Task SharedToRead_CannotBeChanged()
        {
            var note = await Create(_alice, "plan");
            await Notes().ShareAsync(_alice.Id, note.Id, "bob", canEdit: false, Ct);

            var result = await Notes().UpdateAsync(_bob.Id, note.Id, new NoteInput("mine", "now"), Ct);

            Assert.Equal(NoteErrors.Forbidden, result.Error.Code);
        }

        [Fact]
        public async Task SharedToEdit_ChangesTheTextButNotPinOrReminder()
        {
            var note = await Create(_alice, "plan", pinned: true);
            await Notes().ShareAsync(_alice.Id, note.Id, "BOB", canEdit: true, Ct);

            var result = await Notes().UpdateAsync(_bob.Id, note.Id,
                new NoteInput("plan v2", "more", Pinned: false, RemindAt: _time.GetUtcNow().AddDays(1)), Ct);

            Assert.True(result.Successful);
            var stored = await _db.Notes.AsNoTracking().SingleAsync(n => n.Id == note.Id, Ct);
            Assert.Equal("plan v2", stored.Title);
            Assert.True(stored.Pinned);
            Assert.Null(stored.RemindAt);
        }

        [Fact]
        public async Task OnlyTheOwner_DeletesAndShares()
        {
            var note = await Create(_alice, "plan");
            await Notes().ShareAsync(_alice.Id, note.Id, "bob", canEdit: true, Ct);

            Assert.Equal(NoteErrors.Forbidden, (await Notes().DeleteAsync(_bob.Id, note.Id, Ct)).Error.Code);
            Assert.Equal(NoteErrors.Forbidden, (await Notes().ShareAsync(_bob.Id, note.Id, "carol", false, Ct)).Error.Code);
            Assert.Equal(NoteErrors.Forbidden, (await Notes().SharesAsync(_bob.Id, note.Id, Ct)).Error.Code);
            Assert.True((await Notes().DeleteAsync(_alice.Id, note.Id, Ct)).Successful);
        }

        [Fact]
        public async Task Share_TellsTheUserOnce()
        {
            var note = await Create(_alice, "plan");

            await Notes().ShareAsync(_alice.Id, note.Id, "bob", canEdit: false, Ct);
            await Notes().ShareAsync(_alice.Id, note.Id, "bob", canEdit: true, Ct);

            var (shared, userId, by, canEdit) = Assert.Single(_events.Shared);
            Assert.Equal(note.Id, shared.Id);
            Assert.Equal(_bob.Id, userId);
            Assert.Equal("alice", by);
            Assert.False(canEdit);
            var share = Assert.Single((await Notes().SharesAsync(_alice.Id, note.Id, Ct)).Ok());
            Assert.True(share.CanEdit);
        }

        [Fact]
        public async Task Share_WithSelfOrNobody_IsRefused()
        {
            var note = await Create(_alice, "plan");

            Assert.Equal(NoteErrors.Invalid, (await Notes().ShareAsync(_alice.Id, note.Id, "alice", false, Ct)).Error.Code);
            var nobody = await Notes().ShareAsync(_alice.Id, note.Id, "nobody", false, Ct);
            Assert.Equal(NoteErrors.NotFound, nobody.Error.Code);
            Assert.Equal("userName", nobody.Error.Field);
        }

        [Fact]
        public async Task SharedUser_MayLeave()
        {
            var note = await Create(_alice, "plan");
            await Notes().ShareAsync(_alice.Id, note.Id, "bob", false, Ct);

            Assert.True((await Notes().UnshareAsync(_bob.Id, note.Id, _bob.Id, Ct)).Successful);
            Assert.Equal(NoteErrors.NotFound, (await Notes().GetAsync(_bob.Id, note.Id, Ct)).Error.Code);
        }

        [Fact]
        public async Task Append_AddsAParagraph()
        {
            var note = await Create(_alice, "log", "first");

            var result = await Notes().AppendAsync(_alice.Id, note.Id, "second", Ct);

            Assert.Equal("first\n\nsecond", result.Ok().Note.Body);
        }

        [Fact]
        public async Task DueReminders_AreSentOnceAndCleared()
        {
            var soon = (await Notes().CreateAsync(_alice.Id,
                new NoteInput("call", "x", RemindAt: _time.GetUtcNow().AddMinutes(5)), Ct)).Ok().Note;
            await Notes().CreateAsync(_alice.Id, new NoteInput("later", "x", RemindAt: _time.GetUtcNow().AddDays(1)), Ct);

            Assert.Equal(0, await Notes().SendDueRemindersAsync(100, Ct));
            _time.Advance(TimeSpan.FromMinutes(6));
            Assert.Equal(1, await Notes().SendDueRemindersAsync(100, Ct));
            Assert.Equal(0, await Notes().SendDueRemindersAsync(100, Ct));

            Assert.Equal([soon.Id], _events.Reminded.Select(n => n.Id));
            Assert.Null((await _db.Notes.AsNoTracking().SingleAsync(n => n.Id == soon.Id, Ct)).RemindAt);
        }

        [Fact]
        public async Task FailedReminder_StaysForTheNextRound()
        {
            await Notes().CreateAsync(_alice.Id, new NoteInput("call", "x", RemindAt: _time.GetUtcNow()), Ct);
            _events.FailReminders = true;

            Assert.Equal(0, await Notes().SendDueRemindersAsync(100, Ct));
            _events.FailReminders = false;
            Assert.Equal(1, await Notes().SendDueRemindersAsync(100, Ct));
        }

        [Fact]
        public async Task AReminderClaim_LosesToAnotherServersClaim()
        {
            await Notes().CreateAsync(_alice.Id, new NoteInput("call", "x", RemindAt: _time.GetUtcNow()), Ct);
            // A second server, its own context on the same database; both read it due.
            using var other = new PostgresContext(new DbContextOptionsBuilder<PostgresContext>()
                .UseInMemoryDatabase(_dbName, _root)
                .Options);
            var mine = await _db.Notes.SingleAsync(Ct);
            var theirs = await other.Notes.SingleAsync(Ct);

            theirs.RemindAt = null;
            await other.SaveChangesAsync(Ct);
            mine.RemindAt = null;

            // The save checks the stamp it read, which the other save renewed.
            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => _db.SaveChangesAsync(Ct));
        }

        [Fact]
        public async Task Update_OverAnOlderStamp_IsAConflict()
        {
            var created = (await Notes().CreateAsync(_alice.Id, new NoteInput("plan", "v1"), Ct)).Ok().Note;
            var stamp = created.ConcurrencyStamp;
            var first = await Notes().UpdateAsync(_alice.Id, created.Id, new NoteInput("plan", "v2", ExpectedStamp: stamp), Ct);

            var second = await Notes().UpdateAsync(_alice.Id, created.Id, new NoteInput("plan", "v2b", ExpectedStamp: stamp), Ct);

            Assert.True(first.Successful);
            Assert.NotEqual(stamp, first.Ok().Note.ConcurrencyStamp);
            Assert.Equal(NoteErrors.Conflict, second.Error.Code);
        }

        private static Guid[] Users(params User[] users) => [.. users.Select(u => u.Id).Order()];

        [Fact]
        public async Task Changes_GoToTheOwnerAndTheSharedWith_AndARevokedShareIsRemovedForThatUserOnly()
        {
            var note = await Create(_alice, "plan");
            (await Notes().ShareAsync(_alice.Id, note.Id, "bob", canEdit: true, Ct)).Ok();
            (await Notes().ShareAsync(_alice.Id, note.Id, "carol", canEdit: false, Ct)).Ok();
            var edited = (await Notes().UpdateAsync(_bob.Id, note.Id, new NoteInput("plan", "v2"), Ct)).Ok().Note;
            Assert.True((await Notes().UnshareAsync(_alice.Id, note.Id, _carol.Id, Ct)).Successful);
            Assert.True((await Notes().DeleteAsync(_alice.Id, note.Id, Ct)).Successful);

            Assert.Equal(
            [
                ("changed", note.Id, Users(_alice)),
                ("changed", note.Id, Users(_alice, _bob)),
                ("changed", note.Id, Users(_alice, _bob, _carol)),
                ("changed", note.Id, Users(_alice, _bob, _carol)),
                ("removed", note.Id, Users(_carol)),
                ("changed", note.Id, Users(_alice, _bob)),
                ("removed", note.Id, Users(_alice, _bob)),
            ], _changes.Of(DataKind.Note));
            // The stamp after the save: a tab holding it knows the change. A
            // share does not save the note: no stamp, so every tab loads it.
            Assert.Equal(edited.ConcurrencyStamp, _changes.Sent[3].Stamp);
            Assert.Null(_changes.Sent[1].Stamp);
            Assert.Null(_changes.Sent[5].Stamp);
        }

        [Fact]
        public async Task AFailedSave_SendsNoChange()
        {
            var note = await Create(_alice, "plan");
            _changes.Sent.Clear();

            await Notes().UpdateAsync(_alice.Id, note.Id, new NoteInput("plan", "v2", ExpectedStamp: Guid.NewGuid()), Ct);
            await Notes().DeleteAsync(_bob.Id, note.Id, Ct);

            Assert.Empty(_changes.Sent);
        }

        private sealed class RecordingEvents : INoteEvents
        {
            public List<(Note Note, Guid UserId, string By, bool CanEdit)> Shared { get; } = [];
            public List<Note> Reminded { get; } = [];
            public bool FailReminders { get; set; }

            public Task SharedAsync(Note note, Guid userId, string sharedBy, bool canEdit, CancellationToken ct = default)
            {
                Shared.Add((note, userId, sharedBy, canEdit));
                return Task.CompletedTask;
            }

            public Task ReminderAsync(Note note, CancellationToken ct = default)
            {
                if (FailReminders)
                    throw new InvalidOperationException("down");
                Reminded.Add(note);
                return Task.CompletedTask;
            }
        }
    }
}
