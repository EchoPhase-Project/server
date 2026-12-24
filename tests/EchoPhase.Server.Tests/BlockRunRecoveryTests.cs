// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

using System.Reflection;
using System.Text.Json;
using EchoPhase.Configuration.Runner;
using EchoPhase.DAL.Scylla.Entities;
using EchoPhase.DAL.Scylla.Linq;
using EchoPhase.Runners.Blocks.Contexts;
using EchoPhase.Runners.Blocks.Handlers;
using EchoPhase.Runners.Blocks.Models;
using EchoPhase.Runners.Blocks.Runs;
using EchoPhase.Runners.Blocks.Validation;
using EchoPhase.Server.Services.Blocks;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace EchoPhase.Server.Tests
{
    /// <summary>
    /// BlockRunRecovery after a restart: a fresh queue and registry (the old
    /// process is gone) on the same ScyllaDB in memory.
    /// </summary>
    public class BlockRunRecoveryTests : IDisposable
    {
        private static readonly BlockTypeRegistry Types = new(typeof(BlockTypeAttribute).Assembly.GetTypes()
            .Where(t => t.GetCustomAttribute<BlockTypeAttribute>() is not null));

        private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 24, 12, 0, 0, TimeSpan.Zero));
        private readonly ScyllaTestDb _scylla;
        private readonly RunnerOptions _options = new();
        private readonly Guid _user = Guid.NewGuid();

        public BlockRunRecoveryTests()
        {
            _scylla = new ScyllaTestDb(_time);
            _options.Blocks.MaxActivePerUser = 2;
        }

        public void Dispose() => _scylla.Dispose();

        private static CancellationToken Ct => TestContext.Current.CancellationToken;

        private static BlockProgram Program() => JsonSerializer.Deserialize<BlockProgram>("""
            { "blocks": [ { "id": 1, "type": "ManualTrigger", "params": {} },
                          { "id": 2, "type": "Print", "params": { "text": "hi" } } ],
              "connections": [ { "from": 1, "to": 2 } ] }
            """, BlockParamsBinder.Options) ?? throw new InvalidOperationException("The test program did not parse.");

        /// <summary>A process: its own queue and registry, on the shared data.</summary>
        private sealed record Process(BlockRunQueue Queue, BlockRunRegistry Registry);

        private Process NewProcess() => new(new BlockRunQueue(Options.Create(_options)), new BlockRunRegistry());

        private BlockRunService Service(Process process) => new(_scylla.Context(), process.Queue, process.Registry,
            Options.Create(_options), _time, new BlockProgramValidator(Types), new WorkflowVersionTests.NoWorkflows());

        private async Task<BlockRun> Start(Process process, BlockRunStart start)
        {
            var result = await Service(process).StartAsync(_user, null, start, Ct);
            Assert.True(result.Successful, result.Error.Message);
            return result.Ok();
        }

        private async Task<(int Queued, int Interrupted)> Restart(Process process)
        {
            using var db = _scylla.Context();
            return await new BlockRunRecovery(process.Queue, process.Registry, Options.Create(_options), _time,
                    new BlockProgramValidator(Types))
                .RecoverAsync(db, Ct);
        }

        /// <summary>The next job in the queue, or null if none comes soon.</summary>
        private static async Task<BlockRunJob?> Next(BlockRunQueue queue)
        {
            using var none = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));
            try
            {
                await foreach (var job in queue.ReadAllAsync(none.Token))
                    return job;
            }
            catch (OperationCanceledException)
            {
            }
            return null;
        }

        private async Task<string> StatusOf(Guid runId)
        {
            using var db = _scylla.Context();
            var run = await db.BlockRuns.Where(r => r.UserId == _user && r.RunId == runId).FirstOrDefaultAsync(Ct);
            return Must.Present(run).Status;
        }

        private async Task<bool> MarkerOf(Guid runId)
        {
            using var db = _scylla.Context();
            return await db.ActiveBlockRuns.Where(a => a.RunId == runId).FirstOrDefaultAsync(Ct) is not null;
        }

        [Fact]
        public async Task AQueuedRun_IsQueuedAgain_WithItsRunId_StartAndInput()
        {
            var input = JsonSerializer.SerializeToElement(new { name = "Anna" });
            var run = await Start(NewProcess(), new BlockRunStart(Program(), [1], input, Trigger: BlockRunTriggers.Webhook));

            var next = NewProcess();
            Assert.Equal((1, 0), await Restart(next));

            var job = Must.Present(await Next(next.Queue));
            Assert.Equal(run.RunId, job.Run.RunId);
            Assert.Equal(BlockRunTriggers.Webhook, job.Run.Trigger);
            Assert.Equal([1], job.StartIds);
            Assert.Equal(2, job.Program.Blocks.Count);
            Assert.Equal("""{"name":"Anna"}""", JsonSerializer.Serialize(job.Input));
            Assert.Equal(2, Assert.NotNull(job.Start).GetProperty("program").GetProperty("blocks").GetArrayLength());
            Assert.Null(job.Reply);
            Assert.Equal(BlockRunStatus.Queued, await StatusOf(run.RunId));
            Assert.True(await MarkerOf(run.RunId)); // removed when the run finishes
            Assert.True(next.Registry.IsActive(run.RunId));
        }

        [Fact]
        public async Task ARunThatWasRunning_IsInterrupted_NotRunAgain()
        {
            var run = await Start(NewProcess(), new BlockRunStart(Program()));
            using (var db = _scylla.Context())
            {
                run.Status = BlockRunStatus.Running; // the worker had started it
                db.BlockRuns.Add(run);
                await db.SaveChangesAsync(Ct);
            }

            var next = NewProcess();
            Assert.Equal((0, 1), await Restart(next));

            Assert.Null(await Next(next.Queue));
            Assert.Equal(BlockRunStatus.Interrupted, await StatusOf(run.RunId));
            Assert.False(await MarkerOf(run.RunId));
        }

        [Fact]
        public async Task ARunAWebhookCallerWaitedFor_IsInterrupted()
        {
            // The caller's request ended with the old process: running it now answers no one.
            var before = NewProcess();
            var run = await Start(before,
                new BlockRunStart(Program(), Reply: new WebhookReply(WebhookRespondMode.OnFinish)));
            // Not with the marker, but still with the job: the result keeps it for a retry.
            Assert.NotNull(Must.Present(await Next(before.Queue)).Start);

            var next = NewProcess();
            Assert.Equal((0, 1), await Restart(next));

            Assert.Null(await Next(next.Queue));
            Assert.Equal(BlockRunStatus.Interrupted, await StatusOf(run.RunId));
        }

        [Fact]
        public async Task ARunWhoseStartWasTooLargeToKeep_IsInterrupted()
        {
            _options.Blocks.MaxResultBytes = 100; // the start may take half
            var run = await Start(NewProcess(), new BlockRunStart(Program()));

            Assert.Equal((0, 1), await Restart(NewProcess()));
            Assert.Equal(BlockRunStatus.Interrupted, await StatusOf(run.RunId));
        }

        [Theory]
        [InlineData(1, 2)] // the queue is smaller now
        [InlineData(100, 1)] // the limit is lower now
        public async Task ARunThatNoLongerFits_IsInterrupted_AndHoldsNoSlot(int queueCapacity, int maxActivePerUser)
        {
            var before = NewProcess();
            var first = await Start(before, new BlockRunStart(Program()));
            var second = await Start(before, new BlockRunStart(Program()));

            _options.Blocks.QueueCapacity = queueCapacity;
            _options.Blocks.MaxActivePerUser = maxActivePerUser;
            var next = NewProcess();
            Assert.Equal((1, 1), await Restart(next));

            Assert.Equal(first.RunId, Must.Present(await Next(next.Queue)).Run.RunId);
            Assert.Equal(BlockRunStatus.Interrupted, await StatusOf(second.RunId));
            Assert.False(next.Registry.IsActive(second.RunId));
            Assert.False(await MarkerOf(second.RunId));
        }

        [Fact]
        public async Task ARunStillQueuedAtASecondRestart_IsQueuedAgainOnce()
        {
            var run = await Start(NewProcess(), new BlockRunStart(Program()));
            Assert.Equal((1, 0), await Restart(NewProcess())); // that process stops before a worker takes it

            var last = NewProcess();
            Assert.Equal((1, 0), await Restart(last));

            Assert.Equal(run.RunId, Must.Present(await Next(last.Queue)).Run.RunId);
            Assert.Null(await Next(last.Queue));
        }

        /// <summary>Replaces the start kept with a run's marker.</summary>
        private async Task KeepStart(Guid runId, string start)
        {
            using var db = _scylla.Context();
            db.ActiveBlockRuns.Add(new ActiveBlockRun { RunId = runId, UserId = _user, Start = start });
            await db.SaveChangesAsync(Ct);
        }

        [Theory]
        [InlineData("""{ "program": { "blocks": [ { "id": 1, "type": "NoSuchBlock" } ] }, "startIds": [1] }""")] // no longer reads
        [InlineData("""{ "program": { "blocks": [ { "id": 1, "type": "Print", "params": {} } ] }, "startIds": [1] }""")] // no longer valid
        [InlineData("""{ "startIds": [1] }""")]
        public async Task AStartThatCannotRunNow_IsInterrupted(string start)
        {
            var run = await Start(NewProcess(), new BlockRunStart(Program()));
            await KeepStart(run.RunId, start);

            var next = NewProcess();
            Assert.Equal((0, 1), await Restart(next));

            Assert.Null(await Next(next.Queue));
            Assert.False(next.Registry.IsActive(run.RunId));
            Assert.Equal(BlockRunStatus.Interrupted, await StatusOf(run.RunId));
        }

        [Fact]
        public async Task ARunCancelledWhileQueued_StaysCancelled()
        {
            var before = NewProcess();
            var run = await Start(before, new BlockRunStart(Program()));
            Assert.True((await Service(before).CancelAsync(_user, run.RunId, Ct)).Successful);

            var next = NewProcess();
            Assert.Equal((0, 0), await Restart(next));

            Assert.Null(await Next(next.Queue));
            Assert.Equal(BlockRunStatus.Cancelled, await StatusOf(run.RunId));
            Assert.False(await MarkerOf(run.RunId));
        }

        [Fact]
        public async Task ARunQueuedAgain_CountsAgainstTheActiveLimit()
        {
            var before = NewProcess();
            await Start(before, new BlockRunStart(Program()));
            await Start(before, new BlockRunStart(Program()));

            var next = NewProcess();
            Assert.Equal((2, 0), await Restart(next));

            var third = await Service(next).StartAsync(_user, null, new BlockRunStart(Program()), Ct);
            Assert.Equal(BlockRunErrors.TooManyActive, third.Error.Code);
        }
    }
}
