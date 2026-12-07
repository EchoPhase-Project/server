// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

using System.Net.WebSockets;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using EchoPhase.Configuration.WebSocket;
using EchoPhase.Identity;
using EchoPhase.WebSockets.Cluster;
using EchoPhase.WebSockets.EventLog;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EchoPhase.WebSockets
{
    /// <summary>
    /// Sends to gateway connections. A message is serialized once and the
    /// same bytes go to every recipient (through <see cref="GatewayDispatcher"/>,
    /// on every replica); a connection without the required intents is
    /// skipped; a failed send is logged and does not stop the rest. An event
    /// to users gets an id and goes into the event log first, so a client that
    /// reconnects gets it (<see cref="GatewayReplay"/>).
    /// </summary>
    public class WebSocketService
    {
        // Sent to clients, never embedded in HTML: keep quotes and non-ASCII readable.
        public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
        {
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        private readonly IRoleService _roleService;
        private readonly GatewayDispatcher _dispatcher;
        private readonly GatewayLogGaps _gaps;
        private readonly IGatewayEventLog _log;
        private readonly TimeProvider _time;
        private readonly WebSocketOptions _options;
        private readonly ILogger<WebSocketService> _logger;

        public WebSocketService(
            IRoleService roleService,
            GatewayDispatcher dispatcher,
            IGatewayEventLog log,
            TimeProvider time,
            IOptions<WebSocketOptions> options,
            ILogger<WebSocketService> logger,
            GatewayLogGaps? gaps = null)
        {
            _roleService = roleService;
            _dispatcher = dispatcher;
            _log = log;
            _time = time;
            _options = options.Value;
            _logger = logger;
            _gaps = gaps ?? new GatewayLogGaps();
        }

        /// <summary>To one connection, whatever its intents (protocol replies).</summary>
        public Task SendAsync<T>(WebSocketConnection connection, T message, CancellationToken ct = default)
            => SendBytesAsync(connection, Serialize(message), ct);

        /// <summary>
        /// To the connections of <paramref name="userIds"/>, on every replica:
        /// all shared ones, and one member of each shard pool.
        /// </summary>
        /// <param name="userIds">The users.</param>
        /// <param name="message">The message; an event (an object with a type) gets an id and goes into the event log.</param>
        /// <param name="requiredIntents">The intents a connection must have, all of them.</param>
        /// <param name="ct">Cancels the send.</param>
        /// <param name="shardKey">Picks the member in each pool (the same key, the same member while it stays); null: any.</param>
        public Task SendMessageToUsersAsync<T>(
            ISet<Guid> userIds, T message, ISet<string> requiredIntents, CancellationToken ct = default, string? shardKey = null)
            => SendToUsersAsync(userIds, message, requiredIntents, logged: true, ct, shardKey);

        /// <summary>The same, to every user.</summary>
        public Task BroadcastMessageAsync<T>(
            T message, ISet<string> requiredIntents, CancellationToken ct = default, string? shardKey = null)
            => _dispatcher.SendAsync(null, Serialize(message), [.. requiredIntents], shardKey, ct);

        public async Task SendMessageToRoleAsync<T>(
            string role, T message, ISet<string> requiredIntents, CancellationToken ct = default, string? shardKey = null)
            => await SendToUsersAsync(await UsersInAsync(new HashSet<string> { role }), message, requiredIntents, logged: false, ct, shardKey);

        public async Task SendMessageToRolesAsync<T>(
            ISet<string> roles, T message, ISet<string> requiredIntents, CancellationToken ct = default, string? shardKey = null)
            => await SendToUsersAsync(await UsersInAsync(roles), message, requiredIntents, logged: false, ct, shardKey);

        // Role messages are not logged: a row for every member of a role is
        // the wrong shape (a shared feed read on replay would be the one).
        private async Task SendToUsersAsync<T>(ISet<Guid> userIds, T message, ISet<string> requiredIntents, bool logged,
            CancellationToken ct, string? shardKey)
        {
            if (userIds.Count == 0)
                return;
            var users = userIds.ToArray();
            string[] intents = requiredIntents.ToArray();
            byte[] bytes = logged && Stamp(message) is { } entry
                ? await LogAsync(users, entry, ct)
                : Serialize(message);
            await _dispatcher.SendAsync(users, bytes, intents, shardKey, ct);

            async Task<byte[]> LogAsync(Guid[] recipients, (Guid Id, string Type, JsonObject Json) e, CancellationToken token)
            {
                string json = e.Json.ToJsonString(JsonOptions);
                try
                {
                    await _log.AppendAsync(recipients, new GatewayLoggedEvent(e.Id, e.Type, json, intents),
                        _options.EventLogTtl, token);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // The live path does not depend on the log. A client that
                    // missed this one replays from before it: the gap makes
                    // that replay answer resync (GatewayReplay).
                    _gaps.Missed(recipients, _time.GetUtcNow());
                    _logger.LogWarning(ex, "Could not log event {Type} {Id}", e.Type, e.Id);
                }
                return Encoding.UTF8.GetBytes(json);
            }
        }

        // An event (a JSON object with a type) that is logged, with its new id;
        // null for a frequent preview or anything that is not an event.
        private (Guid Id, string Type, JsonObject Json)? Stamp<T>(T message)
        {
            if (message is string || JsonSerializer.SerializeToNode(message, JsonOptions) is not JsonObject json)
                return null;
            if (json["type"] is not JsonValue value || !value.TryGetValue<string>(out string? type)
                || _options.UnloggedEvents.Contains(type, StringComparer.Ordinal))
                return null;
            var id = EventIds.New(_time.GetUtcNow());
            json["id"] = id.ToString();
            return (id, type, json);
        }

        public static byte[] Serialize<T>(T message)
            => message is string text ? Encoding.UTF8.GetBytes(text) : JsonSerializer.SerializeToUtf8Bytes(message, JsonOptions);

        private async Task<HashSet<Guid>> UsersInAsync(ISet<string> roles)
            => (await _roleService.GetUsersInRolesAsync(roles)).Select(u => u.Id).ToHashSet();

        private async Task SendBytesAsync(WebSocketConnection connection, byte[] bytes, CancellationToken ct)
        {
            try
            {
                await connection.SendAsync(bytes, ct);
            }
            catch (Exception ex) when (ex is WebSocketException or ObjectDisposedException or OperationCanceledException)
            {
                _logger.LogDebug(ex, "Could not send to connection {ConnectionId}", connection.Id);
            }
        }
    }
}
