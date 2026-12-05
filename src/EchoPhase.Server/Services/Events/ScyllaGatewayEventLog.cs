// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

using EchoPhase.DAL.Scylla;
using EchoPhase.DAL.Scylla.Entities;
using EchoPhase.DAL.Scylla.Linq;
using EchoPhase.DAL.Scylla.Models;
using EchoPhase.WebSockets.EventLog;

namespace EchoPhase.Server.Services.Events
{
    /// <summary>The gateway's event log in ScyllaDB: a partition per user, rows expiring by TTL.</summary>
    public class ScyllaGatewayEventLog : IGatewayEventLog
    {
        private readonly ScyllaContext _db;
        private readonly TimeProvider _time;

        public ScyllaGatewayEventLog(ScyllaContext db, TimeProvider time)
        {
            _db = db;
            _time = time;
        }

        public async Task AppendAsync(IReadOnlyCollection<Guid> userIds, GatewayLoggedEvent logged, TimeSpan ttl,
            CancellationToken ct = default)
        {
            var now = _time.GetUtcNow();
            foreach (var userId in userIds)
                _db.UserEvents.Add(new UserEvent
                {
                    UserId = userId,
                    Id = logged.Id,
                    Type = logged.Type,
                    Payload = logged.Json,
                    Intents = logged.Intents,
                    CreatedAt = now,
                }, new WriteOptions(Ttl: ttl));
            await _db.SaveChangesAsync(ct);
        }

        public async Task<IReadOnlyList<GatewayLoggedEvent>> ReadAsync(Guid userId, Guid after, int limit,
            CancellationToken ct = default)
        {
            var page = await _db.UserEvents
                .Where(e => e.UserId == userId && e.Id > after)
                .ToPageAsync(limit, null, ct);
            return [.. page.Items.Select(e => new GatewayLoggedEvent(e.Id, e.Type, e.Payload, e.Intents))];
        }
    }
}
