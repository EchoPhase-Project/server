// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

namespace EchoPhase.WebSockets.EventLog
{
    /// <summary>
    /// The events each user was sent, kept for a while so a client that
    /// reconnects gets what it missed. One row per recipient.
    /// </summary>
    public interface IGatewayEventLog
    {
        /// <summary>Keeps <paramref name="logged"/> for each of <paramref name="userIds"/>, for <paramref name="ttl"/>.</summary>
        Task AppendAsync(IReadOnlyCollection<Guid> userIds, GatewayLoggedEvent logged, TimeSpan ttl, CancellationToken ct = default);

        /// <summary>The user's events with an id after <paramref name="after"/>, oldest first, at most <paramref name="limit"/>.</summary>
        Task<IReadOnlyList<GatewayLoggedEvent>> ReadAsync(Guid userId, Guid after, int limit, CancellationToken ct = default);
    }
}
