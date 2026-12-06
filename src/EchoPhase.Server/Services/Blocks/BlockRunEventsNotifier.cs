// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

using EchoPhase.DAL.Scylla.Entities;
using EchoPhase.Security.BitMasks.Constants;
using EchoPhase.Server.Interfaces.Services;
using EchoPhase.Server.Realtime;

namespace EchoPhase.Server.Services.Blocks
{
    /// <summary>
    /// Tells the owner that a run started or finished. Events carry the status
    /// only: the result is fetched from the API, which also covers clients that
    /// were offline when the event was sent.
    /// </summary>
    public class BlockRunEventsNotifier
    {
        private readonly IEventService _events;

        public BlockRunEventsNotifier(IEventService events)
        {
            _events = events;
        }

        public Task StartedAsync(BlockRun run, CancellationToken ct = default)
            => SendAsync(run.UserId, new BlockRunStartedEvent(new BlockRunStartedData(run.RunId, run.Status)), ct);

        public Task CompletedAsync(BlockRun run, CancellationToken ct = default)
            => SendAsync(run.UserId, new BlockRunCompletedEvent(
                new BlockRunCompletedData(run.RunId, run.Status, run.DurationMs, run.ErrorCount)), ct);

        /// <summary>Where a running run is: steps so far and the block just finished.</summary>
        public Task ProgressAsync(Guid userId, Guid runId, int steps, int blockId, string blockType, CancellationToken ct = default)
            => SendAsync(userId, new BlockRunProgressEvent(new BlockRunProgressData(runId, steps, blockId, blockType)), ct);

        /// <summary>A block failed; the run may stop (handler error) or go on (skipped block).</summary>
        public Task BlockFailedAsync(Guid userId, Guid runId, int blockId, string errorType, string message, CancellationToken ct = default)
            => SendAsync(userId, new BlockRunBlockFailedEvent(new BlockRunBlockFailedData(runId, blockId, errorType, message)), ct);

        private Task SendAsync<T>(Guid userId, T message, CancellationToken ct)
            => _events.SendMessageToUsersAsync(
                new HashSet<Guid> { userId },
                message,
                new HashSet<string> { Intents.Blocks },
                ct);
    }
}
