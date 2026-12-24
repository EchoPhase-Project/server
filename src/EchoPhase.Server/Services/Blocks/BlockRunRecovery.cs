// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

using System.Text.Json;
using EchoPhase.Configuration.Runner;
using EchoPhase.Configuration.Runner.Blocks;
using EchoPhase.DAL.Scylla;
using EchoPhase.DAL.Scylla.Entities;
using EchoPhase.DAL.Scylla.Linq;
using EchoPhase.DAL.Scylla.Models;
using EchoPhase.Runners.Blocks.Models;
using EchoPhase.Runners.Blocks.Runs;
using EchoPhase.Runners.Blocks.Validation;
using EchoPhase.Scripting;
using Microsoft.Extensions.Options;

namespace EchoPhase.Server.Services.Blocks
{
    /// <summary>
    /// On startup, the runs a previous process left in block_runs_active: a
    /// run that was still queued (it never started, so it had no effects) is
    /// queued again with its run id; a run that was running, one a webhook
    /// caller waited for, and one without a kept start are recorded as
    /// interrupted. Assumes a single instance, like the queue.
    /// </summary>
    public sealed class BlockRunRecovery
    {
        private readonly BlockRunQueue _queue;
        private readonly BlockRunRegistry _registry;
        private readonly BlocksOptions _options;
        private readonly TimeProvider _time;
        private readonly BlockProgramValidator _validator;

        public BlockRunRecovery(
            BlockRunQueue queue, BlockRunRegistry registry, IOptions<RunnerOptions> options, TimeProvider time,
            BlockProgramValidator validator)
        {
            _queue = queue;
            _registry = registry;
            _options = options.Value.Blocks;
            _time = time;
            _validator = validator;
        }

        /// <summary>The runs queued again and the runs marked interrupted.</summary>
        public async Task<(int Queued, int Interrupted)> RecoverAsync(ScyllaContext db, CancellationToken ct)
        {
            int queued = 0, interrupted = 0;
            foreach (var active in await db.ActiveBlockRuns.ToListAsync(ct))
            {
                if (_registry.IsActive(active.RunId))
                    continue;

                var run = await db.BlockRuns
                    .Where(r => r.UserId == active.UserId && r.RunId == active.RunId)
                    .FirstOrDefaultAsync(ct);

                if (run is not null && !BlockRunStatus.IsFinished(run.Status))
                {
                    if (run.Status == BlockRunStatus.Queued && Requeue(run, active.Start))
                    {
                        queued++;
                        continue; // the marker stays until the run finishes
                    }

                    run.Status = BlockRunStatus.Interrupted;
                    run.FinishedAt = _time.GetUtcNow();
                    db.BlockRuns.Add(run, History);
                    interrupted++;
                }

                db.ActiveBlockRuns.Remove(active);
            }

            await db.SaveChangesAsync(ct);
            return (queued, interrupted);
        }

        private WriteOptions History => new(Ttl: _options.HistoryTtl);

        private bool Requeue(BlockRun run, string? start)
        {
            if (start is null)
                return false;

            BlockProgram program;
            List<int> startIds;
            object? input;
            JsonElement kept;
            try
            {
                using var json = JsonDocument.Parse(start);
                kept = json.RootElement.Clone();
                (var keptProgram, startIds, var plain) = BlockRunStartJson.Read(kept);
                program = BlockRunStartJson.ProgramOf(keptProgram);
                input = Eval.Plain(plain);
            }
            catch (Exception ex) when (ex is JsonException or NotSupportedException)
            {
                return false;
            }

            // Checked again as for a new run: a block's params may have changed meaning since.
            if (_validator.Validate(program, _options.MaxBlocks).Count > 0)
                return false;
            // The limit as for a new run: a run beyond it (the limit was lowered) is interrupted.
            if (_registry.TryReserve(run.UserId, run.RunId, _options.MaxActivePerUser) is not { } cancelled)
                return false;

            var job = new BlockRunJob(run, program, startIds, input, cancelled, kept);
            if (_queue.TryEnqueue(job))
                return true;
            _registry.Release(run.RunId);
            return false;
        }
    }
}
