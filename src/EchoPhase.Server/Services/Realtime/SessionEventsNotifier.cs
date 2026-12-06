// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

using EchoPhase.Security.Authentication.Jwt.Providers;
using EchoPhase.Types.Changes;
using EchoPhase.WebSockets.Cluster;

namespace EchoPhase.Server.Services.Realtime
{
    /// <summary>
    /// Closes the gateway connections of ended sessions on every replica,
    /// at once. If the backplane cannot take the order, the credential
    /// monitor closes them on its next pass. The user's other tabs and
    /// devices are told that the sessions are gone (their sessions page).
    /// </summary>
    public class SessionEventsNotifier : ISessionEvents
    {
        private readonly GatewayDispatcher _dispatcher;
        private readonly ILogger<SessionEventsNotifier> _logger;
        private readonly IDataChangeEvents _changes;

        public SessionEventsNotifier(GatewayDispatcher dispatcher, ILogger<SessionEventsNotifier> logger,
            IDataChangeEvents? changes = null)
        {
            _dispatcher = dispatcher;
            _logger = logger;
            _changes = changes ?? NullDataChangeEvents.Instance;
        }

        public async Task EndedAsync(Guid userId, IReadOnlyCollection<Guid> sessionIds, CancellationToken ct = default)
        {
            try
            {
                await _dispatcher.CloseSessionsAsync(userId, sessionIds, ct);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                // The sign-out itself succeeded; it must not fail over this.
                _logger.LogWarning(e, "Could not close the gateway connections of {Count} ended session(s) of user {UserId}",
                    sessionIds.Count, userId);
            }
            foreach (var session in sessionIds)
                await _changes.RemovedAsync(DataKind.Session, session, [userId], ct);
        }
    }
}
