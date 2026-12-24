// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

using System.Reflection;
using System.Text.Json;
using EchoPhase.Configuration.Runner;
using EchoPhase.DAL.Scylla.Entities;
using EchoPhase.DAL.Scylla.Linq;
using EchoPhase.Runners.Blocks;
using EchoPhase.Runners.Blocks.Handlers;
using EchoPhase.Runners.Blocks.Models;
using EchoPhase.Runners.Blocks.Runs;
using EchoPhase.Runners.Blocks.Validation;
using EchoPhase.Server.Services.Blocks;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace EchoPhase.Server.Tests
{
    /// <summary>BlockRunService on ScyllaDB in memory: starting, listing, reading and cancelling runs.</summary>
    public class BlockRunServiceTests : IDisposable
    {
        private static readonly BlockTypeRegistry Types = new(typeof(BlockTypeAttribute).Assembly.GetTypes()
            .Where(t => t.GetCustomAttribute<BlockTypeAttribute>() is not null));

        private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 10, 25, 12, 0, 0, TimeSpan.Zero));
        private readonly ScyllaTestDb _scylla;
        private readonly RunnerOptions _options = new();
        private readonly BlockRunRegistry _registry = new();
        private readonly BlockRunQueue _queue;
        private readonly Guid _user = Guid.NewGuid();
        private IWorkflowSource _workflows = new NoWorkflows();

        public BlockRunServiceTests()
        {
            _scylla = new ScyllaTestDb(_time);
            _options.Blocks.MaxActivePerUser = 2;
            _queue = new BlockRunQueue(Options.Create(_options));
        }

        public void Dispose() => _scylla.Dispose();

        private static CancellationToken Ct => TestContext.Current.CancellationToken;

        private BlockRunService Service() => new(_scylla.Context(), _queue, _registry, Options.Create(_options), _time,
            new BlockProgramValidator(Types), _workflows);

        private static BlockProgram Program() => JsonSerializer.Deserialize<BlockProgram>("""
            { "blocks": [ { "id": 1, "type": "ManualTrigger", "params": {} },
                          { "id": 2, "type": "Print", "params": { "text": "hi" } } ],
              "connections": [ { "from": 1, "to": 2 } ] }
            """, BlockParamsBinder.Options) ?? throw new InvalidOperationException("The test program did not parse.");

        private async Task<BlockRun> Start()
        {
            var result = await Service().StartAsync(_user, null, new BlockRunStart(Program()), Ct);
            Assert.True(result.Successful, result.Error.Message);
            return result.Ok();
        }

        [Fact]
        public async Task Start_StoresAQueuedRun_AndItsActiveMarker()
        {
            var run = await Start();

            using var db = _scylla.Context();
            var stored = Must.Present(await db.BlockRuns.Where(r => r.UserId == _user && r.RunId == run.RunId).FirstOrDefaultAsync(Ct));
            Assert.Equal(BlockRunStatus.Queued, stored.Status);
            Assert.Equal(2, stored.BlockCount);
            Assert.NotNull(await db.ActiveBlockRuns.Where(a => a.RunId == run.RunId).FirstOrDefaultAsync(Ct));
        }

        [Fact]
        public async Task AWorkflowsRuns_AreListedNewestFirst_APageAtATime_AndOnlyItsOwn()
        {
            _options.Blocks.MaxActivePerUser = 10;
            Guid workflow = Guid.NewGuid(), other = Guid.NewGuid(), package = Guid.NewGuid();
            var runs = new List<BlockRun>();
            foreach (var id in new[] { workflow, other, workflow, workflow })
            {
                runs.Add((await Service().StartAsync(_user, null, new BlockRunStart(Program(), Workflow: new RunWorkflow(id, package)), Ct)).Ok());
                _time.Advance(TimeSpan.FromSeconds(1));
            }
            await Start(); // not a workflow's

            var first = (await Service().ListByWorkflowAsync(_user, workflow, 2, null, Ct)).Ok();
            Assert.Equal([runs[3].RunId, runs[2].RunId], first.Items.Select(r => r.RunId));
            Assert.NotNull(first.NextCursor);
            var second = (await Service().ListByWorkflowAsync(_user, workflow, 2, first.NextCursor, Ct)).Ok();
            Assert.Equal([runs[0].RunId], second.Items.Select(r => r.RunId));

            // Another user asking for the same workflow id sees nothing.
            Assert.Empty((await Service().ListByWorkflowAsync(Guid.NewGuid(), workflow, 10, null, Ct)).Ok().Items);

            // The package lists the runs of all its workflows.
            var byPackage = (await Service().ListByPackageAsync(_user, package, 10, null, Ct)).Ok();
            Assert.Equal(runs.AsEnumerable().Reverse().Select(r => r.RunId), byPackage.Items.Select(r => r.RunId));
            Assert.All(byPackage.Items, r => Assert.Equal(package, r.PackageId));
        }

        [Fact]
        public async Task Start_BeyondTheActiveLimit_IsRefused()
        {
            await Start();
            await Start();

            var third = await Service().StartAsync(_user, null, new BlockRunStart(Program()), Ct);

            Assert.Equal(BlockRunErrors.TooManyActive, third.Error.Code);
        }

        [Fact]
        public async Task List_IsNewestFirst_APageAtATime()
        {
            var first = await Start();
            _registry.Release(first.RunId);
            _time.Advance(TimeSpan.FromSeconds(1));
            var second = await Start();

            var page = (await Service().ListAsync(_user, 1, null, Ct)).Ok();
            var next = (await Service().ListAsync(_user, 1, page.NextCursor, Ct)).Ok();

            Assert.Equal(second.RunId, Assert.Single(page.Items).RunId);
            Assert.Equal(first.RunId, Assert.Single(next.Items).RunId);
            Assert.Equal(BlockRunErrors.Invalid, (await Service().ListAsync(_user, 1, "not base64!", Ct)).Error.Code);
        }

        [Fact]
        public async Task AnotherUsersRun_IsNotFound()
        {
            var run = await Start();

            Assert.Equal(BlockRunErrors.NotFound, (await Service().GetAsync(Guid.NewGuid(), run.RunId, Ct)).Error.Code);
            Assert.Equal(BlockRunErrors.NotFound, (await Service().CancelAsync(Guid.NewGuid(), Guid.NewGuid(), Ct)).Error.Code);
        }

        [Fact]
        public async Task Get_WithoutAResultYet_HasNoPayload()
        {
            var run = await Start();

            var details = (await Service().GetAsync(_user, run.RunId, Ct)).Ok();

            Assert.Equal(run.RunId, details.Run.RunId);
            Assert.Null(details.Result);
        }

        [Fact]
        public async Task Retry_OfAnUnfinishedRun_IsRefused()
        {
            var run = await Start();

            Assert.Equal(BlockRunErrors.NotFinished, (await Service().RetryAsync(_user, null, run.RunId, false, Ct)).Error.Code);
        }

        /// <summary>A failed run of a workflow, with <paramref name="start"/> kept in its result.</summary>
        private async Task<BlockRun> FailedRun(Guid workflowId, object? start)
        {
            var run = (await Service().StartAsync(_user, null,
                new BlockRunStart(Program(), Workflow: new RunWorkflow(workflowId, Guid.NewGuid())), Ct)).Ok();
            _registry.Release(run.RunId);
            Assert.NotNull(await Next()); // the first run's job
            using var db = _scylla.Context();
            run.Status = BlockRunStatus.Failed;
            db.BlockRuns.Add(run);
            db.BlockRunResults.Add(new BlockRunResult
            {
                UserId = _user,
                RunId = run.RunId,
                Payload = JsonSerializer.Serialize(new { output = Array.Empty<string>(), start })
            });
            await db.SaveChangesAsync(Ct);
            return run;
        }

        /// <summary>The next job in the queue, or null if none comes soon.</summary>
        private async Task<BlockRunJob?> Next()
        {
            using var none = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));
            try
            {
                await foreach (var job in _queue.ReadAllAsync(none.Token))
                    return job;
            }
            catch (OperationCanceledException)
            {
            }
            return null;
        }

        [Fact]
        public async Task Retry_StartsTheRunAgain_FromTheStartKeptWithItsResult()
        {
            var input = JsonSerializer.SerializeToElement(new { n = 3 });
            var run = await FailedRun(Guid.NewGuid(),
                BlockRunStartJson.Of(Program(), [1], JsonSerializer.Deserialize<object>(input.GetRawText()), 64 * 1024));

            var retry = (await Service().RetryAsync(_user, null, run.RunId, false, Ct)).Ok();

            var job = Must.Present(await Next());
            Assert.Equal(retry.RunId, job.Run.RunId);
            Assert.Equal(BlockRunTriggers.Retry, job.Run.Trigger);
            Assert.Equal([1], job.StartIds);
            Assert.Equal("""{"n":3}""", JsonSerializer.Serialize(job.Input));
        }

        [Fact]
        public async Task Retry_WhenTheKeptProgramNoLongerReads_IsRefused_ButTheCurrentWorkflowRuns()
        {
            // A block type removed since the run, for example.
            var workflowId = Guid.NewGuid();
            var run = await FailedRun(workflowId, new
            {
                program = new { blocks = new[] { new { id = 1, type = "NoSuchBlock", @params = new { } } } },
                startIds = new[] { 1 },
                input = (object?)null
            });
            _workflows = new OneWorkflow(new SavedProgram(workflowId, Guid.NewGuid(), Program()));

            Assert.Equal(BlockRunErrors.NotFound, (await Service().RetryAsync(_user, null, run.RunId, false, Ct)).Error.Code);

            var retry = (await Service().RetryAsync(_user, null, run.RunId, true, Ct)).Ok();
            Assert.Equal(retry.RunId, Must.Present(await Next()).Run.RunId);
        }

        [Fact]
        public async Task Cancel_OfAQueuedRun_Succeeds()
        {
            var run = await Start();

            Assert.True((await Service().CancelAsync(_user, run.RunId, Ct)).Successful);
        }

        private sealed class OneWorkflow : IWorkflowSource
        {
            private readonly SavedProgram _saved;

            public OneWorkflow(SavedProgram saved)
            {
                _saved = saved;
            }

            public Task<SavedProgram?> FindAsync(Guid userId, Guid workflowId, CancellationToken ct)
                => Task.FromResult(workflowId == _saved.WorkflowId ? _saved : null);

            public Task<SavedProgram?> FindInPackageAsync(Guid userId, Guid packageId, Guid key, CancellationToken ct)
                => Task.FromResult<SavedProgram?>(null);
        }

        private sealed class NoWorkflows : IWorkflowSource
        {
            public Task<SavedProgram?> FindAsync(Guid userId, Guid workflowId, CancellationToken ct)
                => Task.FromResult<SavedProgram?>(null);

            public Task<SavedProgram?> FindInPackageAsync(Guid userId, Guid packageId, Guid key, CancellationToken ct)
                => Task.FromResult<SavedProgram?>(null);
        }
    }
}
