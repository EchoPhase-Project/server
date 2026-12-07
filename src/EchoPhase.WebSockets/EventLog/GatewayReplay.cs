// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

using EchoPhase.Configuration.WebSocket;
using EchoPhase.Security.BitMasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EchoPhase.WebSockets.EventLog
{
    /// <summary>What a reconnecting client missed: the events to send again, or a resync.</summary>
    /// <param name="Resync">Too far behind (past the log's TTL or its limit), or the log could not be read: the client refreshes what it holds.</param>
    /// <param name="Events">The events since its last one, oldest first, that the connection's intents allow.</param>
    public sealed record GatewayReplayResult(bool Resync, IReadOnlyList<GatewayLoggedEvent> Events)
    {
        public static readonly GatewayReplayResult None = new(false, []);
        public static readonly GatewayReplayResult ResyncNeeded = new(true, []);
    }

    /// <summary>
    /// Reads what a client missed since its last event. Starts a little before
    /// that event (<see cref="WebSocketOptions.ReplayOverlap"/>): a newer row
    /// can become visible before an older one, so a strict "after" could skip
    /// one. The client drops the ones it has.
    /// </summary>
    public class GatewayReplay
    {
        private readonly GatewayLogGaps _gaps;
        private readonly IGatewayEventLog _log;
        private readonly IntentsBitMask _intents;
        private readonly TimeProvider _time;
        private readonly WebSocketOptions _options;
        private readonly ILogger<GatewayReplay> _logger;

        public GatewayReplay(IGatewayEventLog log, IntentsBitMask intents, TimeProvider time,
            IOptions<WebSocketOptions> options, ILogger<GatewayReplay> logger, GatewayLogGaps? gaps = null)
        {
            _log = log;
            _gaps = gaps ?? new GatewayLogGaps();
            _intents = intents;
            _time = time;
            _options = options.Value;
            _logger = logger;
        }

        /// <summary>Where a client stands now, as an event id; null without a log.</summary>
        public Guid? Cursor() => _log is NullGatewayEventLog ? null : EventIds.New(_time.GetUtcNow());

        public async Task<GatewayReplayResult> ReadAsync(WebSocketConnection connection, Guid lastEventId, CancellationToken ct)
        {
            if (_log is NullGatewayEventLog)
                return GatewayReplayResult.None;
            var at = EventIds.TimeOf(lastEventId);
            var horizon = _time.GetUtcNow() - _options.EventLogTtl;
            if (at is null || at < horizon)
                return GatewayReplayResult.ResyncNeeded;
            // The log failed to keep an event since then: the replay would lack it.
            if (_gaps.MissedSince(connection.UserId, at.Value - _options.ReplayOverlap, horizon))
                return GatewayReplayResult.ResyncNeeded;

            IReadOnlyList<GatewayLoggedEvent> rows;
            try
            {
                rows = await _log.ReadAsync(connection.UserId, EventIds.Floor(at.Value - _options.ReplayOverlap),
                    _options.ReplayMaxEvents + 1, ct);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                _logger.LogWarning(e, "Could not read the event log of user {UserId}; the client resyncs", connection.UserId);
                return GatewayReplayResult.ResyncNeeded;
            }

            if (rows.Count > _options.ReplayMaxEvents)
                return GatewayReplayResult.ResyncNeeded;
            return new GatewayReplayResult(false,
                [.. rows.Where(r => _intents.Has(connection.Intents, r.Intents))]);
        }
    }
}
