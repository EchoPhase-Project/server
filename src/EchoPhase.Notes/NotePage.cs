// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

using EchoPhase.Types.Paging;

namespace EchoPhase.Notes
{
    /// <summary>A page of notes and the cursor of the next one (null: the last page).</summary>
    public sealed record NotePage(IReadOnlyList<NoteView> Items, string? Next);

    /// <summary>
    /// Where a page of notes ended, in their order: pinned by the user, the
    /// last change, the id. Opaque to clients (base64url).
    /// </summary>
    public sealed record NoteCursor(bool Pinned, DateTime UpdatedAt, Guid Id)
    {
        public static string Encode(NoteCursor cursor)
            => OpaqueCursor.Encode(cursor.Pinned ? "1" : "0", OpaqueCursor.Time(cursor.UpdatedAt), cursor.Id.ToString("N"));

        /// <summary>The cursor, or null for one that cannot be read.</summary>
        public static NoteCursor? Decode(string? text)
            => OpaqueCursor.Decode(text, 3) is [var pinned and ("0" or "1"), var time, var id]
               && OpaqueCursor.Time(time) is { } updatedAt && OpaqueCursor.Id(id) is { } value
                ? new NoteCursor(pinned == "1", updatedAt, value)
                : null;
    }
}
