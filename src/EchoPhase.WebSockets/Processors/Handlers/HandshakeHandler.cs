// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

using System.Text.Json;
using EchoPhase.Configuration.WebSocket;
using EchoPhase.WebSockets.Cluster;
using EchoPhase.WebSockets.Constants;
using EchoPhase.WebSockets.EventLog;
using EchoPhase.WebSockets.Processors.Payloads;
using Microsoft.Extensions.Options;

namespace EchoPhase.WebSockets.Processors.Handlers
{
    /// <summary>
    /// Optionally sets intents and the shard pool; answers with them and the
    /// heartbeat interval. The pool's members are known to every replica.
    /// With a last event id, a shared connection then gets what it missed
    /// (<see cref="OpCodes.Replay"/>, in batches), or a resync in the ack;
    /// live events wait until the replay is out.
    /// </summary>
    public class HandshakeHandler : OpCodeHandlerBase<HandshakePayload>
    {
        private readonly IntentAuthorization _intents;
        private readonly IGatewayBackplane _backplane;
        private readonly GatewayReplay _replay;
        private readonly WebSocketOptions _settings;

        public HandshakeHandler(WebSocketService sockets, IntentAuthorization intents, IGatewayBackplane backplane,
            GatewayReplay replay, IOptions<WebSocketOptions> settings)
            : base(sockets)
        {
            _intents = intents;
            _backplane = backplane;
            _replay = replay;
            _settings = settings.Value;
        }

        protected override async Task HandleAsync(WebSocketConnection connection, HandshakePayload payload, CancellationToken ct)
        {
            if (payload.Intents is not null && _intents.TryApply(connection, payload.Intents) is { } error)
            {
                await Sockets.SendAsync(connection, error, ct);
                return;
            }

            if (payload.ShardPool is { } pool && pool != connection.ShardPool)
            {
                await _backplane.LeaveAsync(connection, ct);
                connection.ShardPool = pool;
            }
            var resume = payload.LastEventId is { } last && connection.ShardPool is null ? last : (Guid?)null;
            // Held before the read: an event sent meanwhile goes out after the replay.
            if (resume is not null)
                connection.Hold();
            try
            {
                // Listed again with the intents it has now.
                await _backplane.JoinAsync(connection, ct);
                var replay = resume is { } since
                    ? await _replay.ReadAsync(connection, since, ct)
                    : GatewayReplayResult.None;

                await Sockets.SendAsync(connection, EventMessage<HandshakeAckPayload>.Create(OpCodes.HandshakeAck, p =>
                {
                    p.HeartbeatInterval = _settings.HeartbeatInterval.TotalMilliseconds;
                    p.Intents = _intents.Names(connection.Intents);
                    p.ShardPool = connection.ShardPool;
                    p.Resync = replay.Resync;
                    p.Cursor = _replay.Cursor();
                }), ct);

                foreach (var batch in replay.Events.Chunk(_settings.ReplayBatchSize))
                    await Sockets.SendAsync(connection, EventMessage<ReplayPayload>.Create(OpCodes.Replay, p =>
                        p.Events = [.. batch.Select(e => JsonElementOf(e.Json))]), ct);
            }
            finally
            {
                if (resume is not null)
                    await connection.ReleaseAsync(ct);
            }
        }

        private static JsonElement JsonElementOf(string json)
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.Clone();
        }
    }
}
