// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

using EchoPhase.Server.Realtime;
using EchoPhase.Types.Changes;
using EchoPhase.WebSockets;

namespace EchoPhase.Server.Services.Realtime
{
    /// <summary>
    /// Sends the gateway events for changes of the data
    /// (DataChangeEvents.cs): to the users who may read the item,
    /// with the intent of its kind, over the gateway only (not to webhooks:
    /// they are for what happens, not for the state of the user's pages). A
    /// failure is logged, never thrown: the change is saved already, and the
    /// users' next read shows it.
    /// </summary>
    public class RealtimeDataChanges : IDataChangeEvents
    {
        private readonly WebSocketService _sockets;
        private readonly ILogger<RealtimeDataChanges> _logger;

        public RealtimeDataChanges(WebSocketService sockets, ILogger<RealtimeDataChanges> logger)
        {
            _sockets = sockets;
            _logger = logger;
        }

        public Task ChangedAsync(DataKind kind, Guid id, Guid? stamp, IReadOnlyCollection<Guid> audience,
            CancellationToken ct = default)
            => SendAsync(kind, "changed", Changed(kind, new ItemChangedData(id, stamp)), audience, ct);

        public Task RemovedAsync(DataKind kind, Guid id, IReadOnlyCollection<Guid> audience,
            CancellationToken ct = default)
            => SendAsync(kind, "removed", Removed(kind, new ItemRemovedData(id)), audience, ct);

        // Each kind's events: one row to add with a kind (RealtimeDataChangesTests
        // fails for a kind without one). The profile cannot be removed.
        private static readonly Dictionary<DataKind, (Func<ItemChangedData, object> Changed, Func<ItemRemovedData, object>? Removed)> Events = new()
        {
            [DataKind.Note] = (i => new NoteChangedEvent(i), i => new NoteRemovedEvent(i)),
            [DataKind.Package] = (i => new PackageChangedEvent(i), i => new PackageRemovedEvent(i)),
            [DataKind.Workflow] = (i => new WorkflowChangedEvent(i), i => new WorkflowRemovedEvent(i)),
            [DataKind.File] = (i => new FileChangedEvent(i), i => new FileRemovedEvent(i)),
            [DataKind.Session] = (i => new SessionChangedEvent(i), i => new SessionRemovedEvent(i)),
            [DataKind.ApiClient] = (i => new ApiClientChangedEvent(i), i => new ApiClientRemovedEvent(i)),
            [DataKind.Connection] = (i => new ConnectionChangedEvent(i), i => new ConnectionRemovedEvent(i)),
            [DataKind.User] = (i => new UserChangedEvent(i), null),
            [DataKind.Notification] = (i => new NotificationChangedEvent(i), i => new NotificationRemovedEvent(i)),
        };

        /// <summary>The event of a change of an item of this kind.</summary>
        public static object Changed(DataKind kind, ItemChangedData item)
            => Events.TryGetValue(kind, out var events)
                ? events.Changed(item)
                : throw new ArgumentOutOfRangeException(nameof(kind), kind, "This kind has no change event.");

        /// <summary>The event of an item of this kind gone for its users.</summary>
        public static object Removed(DataKind kind, ItemRemovedData item)
            => Events.TryGetValue(kind, out var events) && events.Removed is { } removed
                ? removed(item)
                : throw new ArgumentOutOfRangeException(nameof(kind), kind, "This kind has no removal event.");

        private async Task SendAsync(DataKind kind, string change, object message, IReadOnlyCollection<Guid> audience,
            CancellationToken ct)
        {
            if (audience.Count == 0)
                return;
            try
            {
                await _sockets.SendMessageToUsersAsync(new HashSet<Guid>(audience), message, RealtimeEvents.IntentsOf(message), ct);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                _logger.LogWarning(e, "Could not send the {Kind} {Change} event to {Count} user(s)",
                    kind, change, audience.Count);
            }
        }
    }
}
