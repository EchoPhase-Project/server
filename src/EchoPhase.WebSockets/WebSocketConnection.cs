// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

using System.Collections;
using System.Net.WebSockets;
using System.Security.Claims;
using EchoPhase.Types.Attributes;
using EchoPhase.Types.BitMask;
using EchoPhase.Types.Claims;
using UUIDNext;

namespace EchoPhase.WebSockets
{
    /// <summary>
    /// One client socket. Sends go through <see cref="SendAsync"/>: replies,
    /// events and broadcasts can come from different threads at once, and a
    /// WebSocket allows one outstanding send.
    /// </summary>
    public sealed class WebSocketConnection : IDisposable
    {
        private readonly SemaphoreSlim _sendLock = new(1, 1);
        private readonly Lock _holdLock = new();
        // Live events held while a replay is sent; null: not held.
        private List<byte[]>? _held;
        private long _lastSeen;
        private int _closing;

        public WebSocketConnection(Guid userId, WebSocket webSocket, ClaimsPrincipal user, long now)
        {
            UserId = userId;
            WebSocket = webSocket;
            User = user;
            SessionId = Guid.TryParse(user.FindFirstValue(EchoPhaseClaimTypes.SessionId), out var sessionId) ? sessionId : null;
            _lastSeen = now;
        }

        public Guid Id { get; } = Uuid.NewSequential();

        public Guid UserId { get; }

        public WebSocket WebSocket { get; }

        /// <summary>The principal of the token the socket was opened with; re-checked by the credential monitor.</summary>
        public ClaimsPrincipal User { get; }

        /// <summary>
        /// The session of the token (its <c>sid</c> claim); the connection
        /// closes when that session ends. Null: an API client, an
        /// impersonation, or a token from before the claim.
        /// </summary>
        public Guid? SessionId { get; }

        /// <summary>Which events it receives; replaced as a whole on handshake/adjust.</summary>
        [AlwaysMerge]
        public BitArray Intents
        {
            get => Volatile.Read(ref field);
            set => Volatile.Write(ref field, value);
        } = BitMaskBase.Empty;

        /// <summary>
        /// The shard pool it joined at handshake; null: shared (it gets every
        /// event of its user). A pool gets each event once, on one member.
        /// </summary>
        public string? ShardPool
        {
            get => Volatile.Read(ref field);
            set => Volatile.Write(ref field, value);
        }

        /// <summary>Timestamp (TimeProvider) of the last message from the client.</summary>
        public long LastSeen => Interlocked.Read(ref _lastSeen);

        public bool IsOpen => WebSocket.State == WebSocketState.Open && Volatile.Read(ref _closing) == 0;

        public void Touch(long now) => Interlocked.Exchange(ref _lastSeen, now);

        public async Task SendAsync(ReadOnlyMemory<byte> utf8Json, CancellationToken ct)
        {
            await _sendLock.WaitAsync(ct);
            try
            {
                if (IsOpen)
                    await WebSocket.SendAsync(utf8Json, WebSocketMessageType.Text, endOfMessage: true, ct);
            }
            finally
            {
                _sendLock.Release();
            }
        }

        /// <summary>
        /// A live event: sent now, or kept while the connection is held
        /// (<see cref="Hold"/>) and sent after the replay.
        /// </summary>
        public Task SendEventAsync(ReadOnlyMemory<byte> utf8Json, CancellationToken ct)
        {
            lock (_holdLock)
            {
                if (_held is { } held)
                {
                    held.Add(utf8Json.ToArray());
                    return Task.CompletedTask;
                }
            }
            return SendAsync(utf8Json, ct);
        }

        /// <summary>
        /// Keeps live events back (a replay is about to be read and sent), so
        /// none goes out before the events it follows. <see cref="ReleaseAsync"/> ends it.
        /// </summary>
        public void Hold()
        {
            lock (_holdLock)
                _held ??= [];
        }

        /// <summary>
        /// Sends the events held, in order, then sends live ones again. If a
        /// send fails (the socket is gone), the hold ends all the same: events
        /// must not pile up unsent behind it.
        /// </summary>
        public async Task ReleaseAsync(CancellationToken ct)
        {
            try
            {
                while (true)
                {
                    List<byte[]> batch;
                    lock (_holdLock)
                    {
                        if (_held is not { Count: > 0 } held)
                        {
                            _held = null;
                            return;
                        }
                        batch = held;
                        _held = [];
                    }
                    foreach (byte[] bytes in batch)
                        await SendAsync(bytes, ct);
                }
            }
            catch
            {
                lock (_holdLock)
                    _held = null;
                throw;
            }
        }

        /// <summary>
        /// Starts the closing handshake once (later calls do nothing). Uses
        /// CloseOutput: the receive loop owns reading and sees the client's reply.
        /// </summary>
        public async Task CloseAsync(WebSocketCloseStatus status, string description, TimeSpan timeout)
        {
            if (Interlocked.Exchange(ref _closing, 1) == 1)
                return;

            using var cts = new CancellationTokenSource(timeout);
            try
            {
                await _sendLock.WaitAsync(cts.Token);
                try
                {
                    if (WebSocket.State is WebSocketState.Open or WebSocketState.CloseReceived)
                        await WebSocket.CloseOutputAsync(status, description, cts.Token);
                }
                finally
                {
                    _sendLock.Release();
                }
            }
            catch (Exception ex) when (ex is OperationCanceledException or WebSocketException or ObjectDisposedException)
            {
                WebSocket.Abort();
            }
        }

        public void Dispose() => _sendLock.Dispose();
    }
}
