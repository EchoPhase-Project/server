// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

using System.Text.Json;
using Cassandra;
using EchoPhase.Configuration.Runner;
using EchoPhase.Configuration.Runner.Blocks;
using EchoPhase.DAL.Scylla;
using EchoPhase.DAL.Scylla.Entities;
using EchoPhase.DAL.Scylla.Linq;
using EchoPhase.DAL.Scylla.Models;
using EchoPhase.Runners.Blocks;
using EchoPhase.Runners.Blocks.Models;
using EchoPhase.Runners.Blocks.Runs;
using EchoPhase.Runners.Blocks.Validation;
using EchoPhase.Scripting;
using EchoPhase.Types.Paging;
using EchoPhase.Types.Result;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;
using UUIDNext;

namespace EchoPhase.Server.Services.Blocks
{

    public sealed record BlockRunDetails(BlockRun Run, JsonElement? Result);

    /// <summary>
    /// Accepts block programs for background execution and reads their
    /// history. Every read is keyed by the caller's user id, which is the
    /// partition key: another user's run is simply not found.
    /// </summary>
    public class BlockRunService
    {
        private const int MaxPageSize = 100;

        private readonly ScyllaContext _db;
        private readonly BlockRunQueue _queue;
        private readonly BlockRunRegistry _registry;
        private readonly BlocksOptions _options;
        private readonly TimeProvider _time;
        private readonly BlockProgramValidator _validator;
        private readonly IWorkflowSource _workflows;

        public BlockRunService(
            ScyllaContext db,
            BlockRunQueue queue,
            BlockRunRegistry registry,
            IOptions<RunnerOptions> options,
            TimeProvider time,
            BlockProgramValidator validator,
            IWorkflowSource workflows)
        {
            _db = db;
            _queue = queue;
            _registry = registry;
            _options = options.Value.Blocks;
            _time = time;
            _validator = validator;
            _workflows = workflows;
        }

        public async Task<IServiceResult<BlockRun>> StartAsync(
            Guid userId,
            Guid? actorId,
            BlockRunStart start,
            CancellationToken ct = default)
        {
            var issues = _validator.Validate(start.Program, _options.MaxBlocks);
            if (issues.Count > 0)
                return Failure<BlockRun>(BlockRunErrors.Invalid, Describe(issues));

            var startIds = start.StartIds ?? _validator.ManualStartIds(start.Program);
            if (startIds.Count == 0)
                return Failure<BlockRun>(BlockRunErrors.Invalid, "Nothing to start: add a ManualTrigger or set startIds.");
            foreach (int id in startIds)
                if (start.Program.Blocks.All(b => b.Id != id))
                    return Failure<BlockRun>(BlockRunErrors.Invalid, $"Start block {id} does not exist.");

            var run = new BlockRun
            {
                UserId = userId,
                RunId = Uuid.NewSequential(),
                Status = BlockRunStatus.Queued,
                ActorId = actorId,
                WorkflowId = start.Workflow?.Id,
                PackageId = start.Workflow?.PackageId,
                ProgramHash = BlockProgramHash.Of(start.Program),
                Trigger = start.Trigger,
                BlockCount = start.Program.Blocks.Count,
                CreatedAt = _time.GetUtcNow()
            };

            if (_registry.TryReserve(userId, run.RunId, _options.MaxActivePerUser) is not { } cancelled)
                return Failure<BlockRun>(BlockRunErrors.TooManyActive,
                    $"At most {_options.MaxActivePerUser} runs may be queued or running at once.");

            object? input = Eval.Plain(start.Input);
            // Written once: kept with the marker for a restart, and with the result for a retry.
            var kept = BlockRunStartJson.Of(start.Program, startIds, input, _options.MaxResultBytes / 2);
            try
            {
                // Stored before it is queued, so the worker always finds the row.
                _db.BlockRuns.Add(run, History);
                if (run.WorkflowId is { } workflowId)
                    _db.WorkflowRuns.Add(new WorkflowRun { WorkflowId = workflowId, RunId = run.RunId, UserId = userId }, History);
                if (run.PackageId is { } packageId)
                    _db.PackageRuns.Add(new PackageRun { PackageId = packageId, RunId = run.RunId, UserId = userId }, History);
                _db.ActiveBlockRuns.Add(new ActiveBlockRun
                {
                    RunId = run.RunId,
                    UserId = userId,
                    // A restart queues it again from this; not when a webhook caller
                    // waits for the answer: that request ends with the old process.
                    Start = start.Reply is null ? kept?.GetRawText() : null
                });
                await _db.SaveChangesAsync(ct);

                if (!_queue.TryEnqueue(new BlockRunJob(run, start.Program, startIds, input, cancelled, kept, start.Reply)))
                {
                    await ForgetAsync(run);
                    _registry.Release(run.RunId);
                    return Failure<BlockRun>(BlockRunErrors.QueueFull, "Too many runs are waiting; try again later.");
                }
            }
            catch
            {
                _registry.Release(run.RunId);
                throw;
            }

            return ServiceResult<BlockRun>.Success(run);
        }

        public async Task<IServiceResult<Page<BlockRun>>> ListAsync(
            Guid userId, int limit, string? cursor, CancellationToken ct = default)
        {
            byte[]? pagingState = null;
            if (cursor is not null)
            {
                try
                {
                    pagingState = WebEncoders.Base64UrlDecode(cursor);
                }
                catch (FormatException)
                {
                    return Failure<Page<BlockRun>>(BlockRunErrors.Invalid, "Invalid cursor.");
                }
            }

            try
            {
                var page = await _db.BlockRuns
                    .Where(r => r.UserId == userId)
                    .ToPageAsync(Math.Clamp(limit, 1, MaxPageSize), pagingState, ct);

                return ServiceResult<Page<BlockRun>>.Success(new Page<BlockRun>(
                    page.Items,
                    page.NextPagingState is { } next ? WebEncoders.Base64UrlEncode(next) : null));
            }
            // A tampered paging state is rejected by the server.
            catch (DriverException) when (pagingState is not null)
            {
                return Failure<Page<BlockRun>>(BlockRunErrors.Invalid, "Invalid cursor.");
            }
        }

        /// <summary>
        /// A workflow's runs, newest first, a page at a time (the caller checks
        /// the workflow is the user's). From the workflow_runs index; runs gone
        /// since (expired, forgotten) are left out.
        /// </summary>
        public Task<IServiceResult<Page<BlockRun>>> ListByWorkflowAsync(
            Guid userId, Guid workflowId, int limit, string? cursor, CancellationToken ct = default)
            => ListIndexedAsync(userId, async (state, size) =>
            {
                var page = await _db.WorkflowRuns.Where(r => r.WorkflowId == workflowId).ToPageAsync(size, state, ct);
                return (page.Items.Select(r => (r.RunId, r.UserId)).ToList(), page.NextPagingState);
            }, limit, cursor, ct);

        /// <summary>
        /// The runs of a package's workflows, newest first, a page at a time
        /// (the caller checks the package is the user's), from the package_runs index.
        /// </summary>
        public Task<IServiceResult<Page<BlockRun>>> ListByPackageAsync(
            Guid userId, Guid packageId, int limit, string? cursor, CancellationToken ct = default)
            => ListIndexedAsync(userId, async (state, size) =>
            {
                var page = await _db.PackageRuns.Where(r => r.PackageId == packageId).ToPageAsync(size, state, ct);
                return (page.Items.Select(r => (r.RunId, r.UserId)).ToList(), page.NextPagingState);
            }, limit, cursor, ct);

        // A page of an index (run ids, newest first), read back from block_runs; runs gone since are left out.
        private async Task<IServiceResult<Page<BlockRun>>> ListIndexedAsync(
            Guid userId, Func<byte[]?, int, Task<(List<(Guid RunId, Guid UserId)> Items, byte[]? Next)>> page,
            int limit, string? cursor, CancellationToken ct)
        {
            byte[]? pagingState = null;
            if (cursor is not null)
            {
                try
                {
                    pagingState = WebEncoders.Base64UrlDecode(cursor);
                }
                catch (FormatException)
                {
                    return Failure<Page<BlockRun>>(BlockRunErrors.Invalid, "Invalid cursor.");
                }
            }

            try
            {
                var index = await page(pagingState, Math.Clamp(limit, 1, MaxPageSize));
                var ids = index.Items.Where(r => r.UserId == userId).Select(r => r.RunId).ToList();
                var runs = ids.Count == 0
                    ? []
                    : await _db.BlockRuns.Where(r => r.UserId == userId && ids.Contains(r.RunId)).ToListAsync(ct);
                // In the index's order: newest first.
                var byId = runs.ToDictionary(r => r.RunId);
                var ordered = ids.Where(byId.ContainsKey).Select(id => byId[id]).ToList();

                return ServiceResult<Page<BlockRun>>.Success(new Page<BlockRun>(
                    ordered,
                    index.Next is { } next ? WebEncoders.Base64UrlEncode(next) : null));
            }
            catch (DriverException) when (pagingState is not null)
            {
                return Failure<Page<BlockRun>>(BlockRunErrors.Invalid, "Invalid cursor.");
            }
        }

        public async Task<IServiceResult<BlockRunDetails>> GetAsync(
            Guid userId, Guid runId, CancellationToken ct = default)
        {
            var run = await FindAsync(userId, runId, ct);
            if (run is null)
                return Failure<BlockRunDetails>(BlockRunErrors.NotFound, "Run not found.");

            var result = await _db.BlockRunResults
                .Where(r => r.UserId == userId && r.RunId == runId)
                .FirstOrDefaultAsync(ct);

            JsonElement? payload = null;
            if (result is not null)
            {
                using var doc = JsonDocument.Parse(result.Payload);
                payload = doc.RootElement.Clone();
            }

            return ServiceResult<BlockRunDetails>.Success(new BlockRunDetails(run, payload));
        }

        /// <summary>
        /// Starts a run that did not succeed again, with the same start blocks
        /// and input: with the program as it ran, or, for a workflow's run, its
        /// currently saved version (n8n's "retry with current workflow").
        /// Possible while the run's result is kept.
        /// </summary>
        public async Task<IServiceResult<BlockRun>> RetryAsync(
            Guid userId, Guid? actorId, Guid runId, bool currentWorkflow, CancellationToken ct = default)
        {
            var run = await FindAsync(userId, runId, ct);
            if (run is null)
                return Failure<BlockRun>(BlockRunErrors.NotFound, "Run not found.");
            if (!BlockRunStatus.IsFinished(run.Status))
                return Failure<BlockRun>(BlockRunErrors.NotFinished, "The run has not finished yet.");
            if (run.Status == BlockRunStatus.Succeeded)
                return Failure<BlockRun>(BlockRunErrors.Invalid, "Only runs that did not succeed can be retried.");

            var result = await _db.BlockRunResults
                .Where(r => r.UserId == userId && r.RunId == runId)
                .FirstOrDefaultAsync(ct);
            if (result is null)
                return Failure<BlockRun>(BlockRunErrors.NotFound, "The run's result has expired; start it again instead.");

            using var payload = JsonDocument.Parse(result.Payload);
            if (!payload.RootElement.TryGetProperty("start", out var start) || start.ValueKind != JsonValueKind.Object)
                return Failure<BlockRun>(BlockRunErrors.NotFound, "The run's start was too large to keep; start it again instead.");

            SavedProgram? current = null;
            if (currentWorkflow)
            {
                if (run.WorkflowId is not { } workflowId)
                    return Failure<BlockRun>(BlockRunErrors.Invalid, "The run is not a workflow's; retry it as it ran.");
                current = await _workflows.FindAsync(userId, workflowId, ct);
                if (current is null)
                    return Failure<BlockRun>(BlockRunErrors.NotFound, "The run's workflow no longer exists.");
            }

            List<int> startIds;
            JsonElement? input;
            BlockProgram program;
            try
            {
                (var kept, startIds, input) = BlockRunStartJson.Read(start);
                // The kept program only when it is used: the current workflow may run where it no longer reads.
                program = current?.Program ?? BlockRunStartJson.ProgramOf(kept);
            }
            catch (JsonException)
            {
                return Failure<BlockRun>(BlockRunErrors.NotFound, currentWorkflow
                    ? "The run's start can no longer be read; start it again instead."
                    : "The program the run started with can no longer be read; retry it with the current workflow.");
            }

            return await StartAsync(userId, actorId,
                new BlockRunStart(program, startIds, input, await WorkflowOfAsync(run, ct), BlockRunTriggers.Retry), ct);
        }

        // The run's workflow and package; runs from before packages are looked up.
        private async Task<RunWorkflow?> WorkflowOfAsync(BlockRun run, CancellationToken ct)
        {
            if (run.WorkflowId is not { } workflowId)
                return null;
            if (run.PackageId is { } packageId)
                return new RunWorkflow(workflowId, packageId);
            return await _workflows.FindAsync(run.UserId, workflowId, ct) is { } saved
                ? new RunWorkflow(workflowId, saved.PackageId)
                : null;
        }

        public async Task<IServiceResult> CancelAsync(Guid userId, Guid runId, CancellationToken ct = default)
        {
            if (_registry.TryCancel(userId, runId))
            {
                // Stored at once for a run still waiting: a restart before a worker
                // takes it would otherwise queue it again. A running run (or one the
                // worker takes meanwhile) ends as cancelled through its token.
                if (await FindAsync(userId, runId, ct) is { Status: BlockRunStatus.Queued } queued)
                {
                    queued.Status = BlockRunStatus.Cancelled;
                    queued.FinishedAt = _time.GetUtcNow();
                    _db.BlockRuns.Add(queued, History);
                    await _db.SaveChangesAsync(CancellationToken.None);
                }
                return ServiceResult.Success();
            }

            var run = await FindAsync(userId, runId, ct);
            return run is null
                ? ServiceResult.Failure(e => e.Set(BlockRunErrors.NotFound, "Run not found."))
                : ServiceResult.Failure(e => e.Set(BlockRunErrors.AlreadyFinished, "Run has already finished."));
        }

        private Task<BlockRun?> FindAsync(Guid userId, Guid runId, CancellationToken ct)
            => _db.BlockRuns
                .Where(r => r.UserId == userId && r.RunId == runId)
                .FirstOrDefaultAsync(ct);

        private WriteOptions History => new(Ttl: _options.HistoryTtl);

        // Every issue, so a program can be fixed in one go; capped for the response.
        private static string Describe(IReadOnlyList<ProgramIssue> issues)
            => string.Join(" ", issues.Take(20).Select(i =>
                i.BlockId is { } id ? $"Block {id}: {i.Message}" : i.Message));

        // The run never reached the queue: leave no trace of it.
        private async Task ForgetAsync(BlockRun run)
        {
            _db.BlockRuns.Remove(run);
            if (run.WorkflowId is { } workflowId)
                _db.WorkflowRuns.Remove(new WorkflowRun { WorkflowId = workflowId, RunId = run.RunId, UserId = run.UserId });
            if (run.PackageId is { } packageId)
                _db.PackageRuns.Remove(new PackageRun { PackageId = packageId, RunId = run.RunId, UserId = run.UserId });
            _db.ActiveBlockRuns.Remove(new ActiveBlockRun { RunId = run.RunId, UserId = run.UserId });
            await _db.SaveChangesAsync(CancellationToken.None);
        }

        private static IServiceResult<T> Failure<T>(string code, string message)
            => ServiceResult<T>.Failure(e => e.Set(code, message));
    }
}
