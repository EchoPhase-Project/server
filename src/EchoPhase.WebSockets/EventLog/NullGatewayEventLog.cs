// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

namespace EchoPhase.WebSockets.EventLog
{
    /// <summary>No log: nothing kept, nothing to replay. The default until a store is registered.</summary>
    public sealed class NullGatewayEventLog : IGatewayEventLog
    {
        public Task AppendAsync(IReadOnlyCollection<Guid> userIds, GatewayLoggedEvent logged, TimeSpan ttl, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task<IReadOnlyList<GatewayLoggedEvent>> ReadAsync(Guid userId, Guid after, int limit, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<GatewayLoggedEvent>>([]);
    }
}
