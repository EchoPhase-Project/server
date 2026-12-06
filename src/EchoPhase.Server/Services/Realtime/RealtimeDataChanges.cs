// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

using EchoPhase.Server.Realtime;
using EchoPhase.Types.Changes;
using EchoPhase.WebSockets;

namespace EchoPhase.Server.Services.Realtime
{
    /// <summary>
    /// Sends the gateway events for changes of the data
    /// (<see cref="DataChangeEvents"/>): to the users who may read the item,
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

        /// <summary>The event of a change of an item of this kind.</summary>
        public static object Changed(DataKind kind, ItemChangedData item) => kind switch
        {
            DataKind.Note => new NoteChangedEvent(item),
            DataKind.Package => new PackageChangedEvent(item),
            DataKind.Workflow => new WorkflowChangedEvent(item),
            DataKind.File => new FileChangedEvent(item),
            DataKind.Session => new SessionChangedEvent(item),
            DataKind.ApiClient => new ApiClientChangedEvent(item),
            DataKind.Connection => new ConnectionChangedEvent(item),
            DataKind.User => new UserChangedEvent(item),
            DataKind.Notification => new NotificationChangedEvent(item),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "This kind has no change event."),
        };

        /// <summary>The event of an item of this kind gone for its users.</summary>
        public static object Removed(DataKind kind, ItemRemovedData item) => kind switch
        {
            DataKind.Note => new NoteRemovedEvent(item),
            DataKind.Package => new PackageRemovedEvent(item),
            DataKind.Workflow => new WorkflowRemovedEvent(item),
            DataKind.File => new FileRemovedEvent(item),
            DataKind.Session => new SessionRemovedEvent(item),
            DataKind.ApiClient => new ApiClientRemovedEvent(item),
            DataKind.Connection => new ConnectionRemovedEvent(item),
            DataKind.Notification => new NotificationRemovedEvent(item),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "This kind has no removal event."),
        };

        private async Task SendAsync(DataKind kind, string change, object message, IReadOnlyCollection<Guid> audience,
            CancellationToken ct)
        {
            if (audience.Count == 0)
                return;
            var intent = message.GetType().GetCustomAttributes(typeof(RealtimeEventAttribute), false)
                .OfType<RealtimeEventAttribute>().Single().Intent;
            try
            {
                await _sockets.SendMessageToUsersAsync(new HashSet<Guid>(audience), message, new HashSet<string> { intent }, ct);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                _logger.LogWarning(e, "Could not send the {Kind} {Change} event to {Count} user(s)",
                    kind, change, audience.Count);
            }
        }
    }
}
