// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

using System.Net.WebSockets;
using System.Reflection;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using EchoPhase.Identity;
using EchoPhase.Security.BitMasks;
using EchoPhase.Security.BitMasks.Constants;
using EchoPhase.Server.Services.Events;
using EchoPhase.Types.BitMask;
using EchoPhase.WebSockets;
using EchoPhase.WebSockets.Cluster;
using EchoPhase.WebSockets.Constants;
using EchoPhase.WebSockets.EventLog;
using EchoPhase.WebSockets.Processors;
using EchoPhase.WebSockets.Processors.Handlers;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using GatewayOptions = EchoPhase.Configuration.WebSocket.WebSocketOptions;

namespace EchoPhase.Server.Tests
{
    /// <summary>Event ids: UUIDv7, their time, and the floor of a moment.</summary>
    public class EventIdsTests
    {
        private static readonly DateTimeOffset At = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);

        [Fact]
        public void AnId_KnowsItsTime_AndSortsAfterTheFloorOfThatMillisecond()
        {
            var id = EventIds.New(At);

            Assert.Equal(At, EventIds.TimeOf(id));
            Assert.True(EventIds.Floor(At).ToByteArray(bigEndian: true).AsSpan()
                .SequenceCompareTo(id.ToByteArray(bigEndian: true)) < 0);
            Assert.Equal(At, EventIds.TimeOf(EventIds.Floor(At)));
        }

        [Fact]
        public void IdsOfOneMillisecond_RiseInTheOrderTheyAreMade()
        {
            var late = new DateTimeOffset(2200, 1, 1, 0, 0, 0, TimeSpan.Zero);
            var ids = Enumerable.Range(0, 1000).Select(_ => EventIds.New(late)).ToList();
            // A clock that goes back again: its ids keep their own time.
            Assert.Equal(At, EventIds.TimeOf(EventIds.New(At)));

            var bytes = ids.Select(id => id.ToByteArray(bigEndian: true)).ToList();
            Assert.All(bytes.Zip(bytes.Skip(1)), pair => Assert.True(pair.First.AsSpan().SequenceCompareTo(pair.Second) < 0));
            Assert.All(ids, id => Assert.Equal(late, EventIds.TimeOf(id)));
        }

        [Fact]
        public void AnIdThatIsNotVersion7_HasNoTime()
        {
            Assert.Null(EventIds.TimeOf(Guid.NewGuid()));
            // Version 7, but its time is past year 9999: made up, not an error.
            Assert.Null(EventIds.TimeOf(Guid.Parse("ffffffff-ffff-7fff-bfff-ffffffffffff")));
        }
    }

    /// <summary>
    /// The event log end to end on one replica, its ScyllaDB store in memory:
    /// events to users get an id and are kept; a reconnect with the last id
    /// gets what came after (filtered by intents, in batches, before held live
    /// events), or a resync when too far behind.
    /// </summary>
    public class GatewayEventLogTests : IDisposable
    {
        private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero));
        private readonly GatewayOptions _options = new() { ReplayMaxEvents = 5, ReplayBatchSize = 2 };
        private readonly IntentsBitMask _intents = new();
        private readonly Lifetime _lifetime = new();
        private readonly ScyllaTestDb _scylla;
        private readonly WebSocketConnectionManager _manager;
        private readonly GatewayDispatcher _dispatcher;
        private readonly Guid _user = Guid.NewGuid();
        private readonly GatewayLogGaps _gaps = new();

        public GatewayEventLogTests()
        {
            _scylla = new ScyllaTestDb(_time);
            _manager = new WebSocketConnectionManager(NullLogger<WebSocketConnectionManager>.Instance,
                Options.Create(_options), _lifetime, _time);
            var backplane = new LocalGatewayBackplane(_manager);
            _dispatcher = new GatewayDispatcher(backplane, _manager, _intents, NullLogger<GatewayDispatcher>.Instance);
            backplane.SubscribeAsync(_dispatcher.DeliverAsync, _dispatcher.CloseAsync, Ct).GetAwaiter().GetResult();
            Backplane = backplane;
        }

        private LocalGatewayBackplane Backplane { get; }

        public void Dispose()
        {
            _lifetime.Dispose();
            _scylla.Dispose();
        }

        private static CancellationToken Ct => TestContext.Current.CancellationToken;

        private IGatewayEventLog Log() => new ScyllaGatewayEventLog(_scylla.Context(), _time);

        private WebSocketService Sockets(IGatewayEventLog? log = null)
            => new(DispatchProxy.Create<IRoleService, NoRoles>(), _dispatcher, log ?? Log(), _time,
                Options.Create(_options), NullLogger<WebSocketService>.Instance, _gaps);

        private HandshakeHandler Handshake(WebSocketService sockets)
            => new(sockets, new IntentAuthorization(_intents, new ResourcePermissionsBitMask()), Backplane,
                new GatewayReplay(Log(), _intents, _time, Options.Create(_options), NullLogger<GatewayReplay>.Instance, _gaps),
                Options.Create(_options));

        private (WebSocketConnection Connection, RecordingSocket Socket) Connect(string intent = Intents.Blocks,
            string? pool = null)
        {
            var socket = new RecordingSocket();
            var connection = _manager.Add(_user, socket, new ClaimsPrincipal());
            connection.Intents = _intents.Add(BitMaskBase.Empty, intent);
            connection.ShardPool = pool;
            return (connection, socket);
        }

        private Task SendAsync(string type, string intent = Intents.Blocks, WebSocketService? sockets = null)
            => (sockets ?? Sockets()).SendMessageToUsersAsync(new HashSet<Guid> { _user }, new { type, n = 1 },
                new HashSet<string> { intent }, Ct);

        // The id of the last event a socket got.
        private static Guid LastId(RecordingSocket socket)
            => Guid.Parse(Must.Present(socket.Messages.Last(m => m.TryGetProperty("type", out _))
                .GetProperty("id").GetString()));

        // Handshake as the connection's own handler run would: intents kept, a pool if any.
        private Task ReconnectAsync(WebSocketConnection connection, Guid? lastEventId)
        {
            var payload = JsonSerializer.SerializeToElement(new { lastEventId, shardPool = connection.ShardPool },
                WebSocketService.JsonOptions);
            return Handshake(Sockets()).HandleAsync(connection, payload, Ct);
        }

        private static JsonElement Ack(RecordingSocket socket)
            => socket.Messages.Single(m => m.TryGetProperty("op", out var op) && op.GetInt32() == (int)OpCodes.HandshakeAck)
                .GetProperty("d");

        private static string[] ReplayedTypes(RecordingSocket socket)
            => [.. socket.Messages
                .Where(m => m.TryGetProperty("op", out var op) && op.GetInt32() == (int)OpCodes.Replay)
                .SelectMany(m => m.GetProperty("d").GetProperty("events").EnumerateArray())
                .Select(e => Must.Present(e.GetProperty("type").GetString()))];

        [Fact]
        public async Task AnEventToAUser_GetsAnId_AndIsKept_ButAPreviewIsNot()
        {
            var (_, socket) = Connect();

            await SendAsync("block_run.completed");
            await SendAsync("block_run.progress");

            var kept = await Log().ReadAsync(_user, EventIds.Floor(_time.GetUtcNow().AddMinutes(-1)), 10, Ct);
            var logged = Assert.Single(kept);
            Assert.Equal("block_run.completed", logged.Type);
            Assert.Equal(logged.Id, LastId(new RecordingSocket { Messages = [socket.Messages[0]] }));
            Assert.False(socket.Messages[1].TryGetProperty("id", out _));
        }

        [Fact]
        public async Task WhenTheLogFails_TheEventIsStillSentLive()
        {
            var (_, socket) = Connect();

            await SendAsync("block_run.completed", sockets: Sockets(new FailingLog()));

            Assert.Single(socket.Messages);
        }

        [Fact]
        public async Task AnEventTheLogMissed_MakesAReplayFromBeforeItResync()
        {
            var (gone, socket) = Connect();
            await SendAsync("a");
            var last = LastId(socket);
            _manager.Remove(gone);
            _time.Advance(TimeSpan.FromSeconds(30));
            await SendAsync("lost", sockets: Sockets(new FailingLog()));

            var (again, next) = Connect();
            await ReconnectAsync(again, last);

            Assert.True(Ack(next).GetProperty("resync").GetBoolean());
        }

        [Fact]
        public async Task AReconnect_GetsWhatCameAfterItsLastEvent_ForItsIntents_InBatches()
        {
            var (first, old) = Connect();
            await SendAsync("a");
            var last = LastId(old);
            _manager.Remove(first);
            _time.Advance(TimeSpan.FromSeconds(30));
            await SendAsync("b");
            await SendAsync("not-mine", Intents.Notifications);
            await SendAsync("c");
            await SendAsync("d");

            var (again, socket) = Connect();
            await ReconnectAsync(again, last);

            var ack = Ack(socket);
            Assert.False(ack.GetProperty("resync").GetBoolean());
            Assert.NotNull(ack.GetProperty("cursor").GetString());
            // "a" is in the overlap: the client drops it by its id.
            Assert.Equal(["a", "b", "c", "d"], ReplayedTypes(socket));
            Assert.Equal(2, socket.Messages.Count(m => m.TryGetProperty("op", out var op) && op.GetInt32() == (int)OpCodes.Replay));
        }

        [Fact]
        public async Task TheReplay_StartsAFewSecondsEarly_SoARowWrittenLateIsNotSkipped()
        {
            var (gone, socket) = Connect();
            await SendAsync("a");
            var last = LastId(socket);
            _manager.Remove(gone);

            var (again, next) = Connect();
            await ReconnectAsync(again, last);

            Assert.Equal(["a"], ReplayedTypes(next));
        }

        [Fact]
        public async Task TooFarBehind_ByTimeOrByCount_IsAResync()
        {
            var (gone, socket) = Connect();
            await SendAsync("a");
            var last = LastId(socket);
            for (int i = 0; i < _options.ReplayMaxEvents + 1; i++)
                await SendAsync($"e{i}");
            _manager.Remove(gone);

            var (many, manySocket) = Connect();
            await ReconnectAsync(many, last);
            Assert.True(Ack(manySocket).GetProperty("resync").GetBoolean());
            Assert.Empty(ReplayedTypes(manySocket));

            _time.Advance(_options.EventLogTtl + TimeSpan.FromMinutes(1));
            var (old, oldSocket) = Connect();
            await ReconnectAsync(old, last);
            Assert.True(Ack(oldSocket).GetProperty("resync").GetBoolean());
        }

        [Fact]
        public async Task LiveEvents_WaitUntilTheReplayIsOut()
        {
            var (gone, socket) = Connect();
            await SendAsync("a");
            var last = LastId(socket);
            _manager.Remove(gone);
            var (again, next) = Connect();

            again.Hold();
            await SendAsync("live");
            Assert.Empty(next.Messages);
            await ReconnectAsync(again, last);

            string?[] types = next.Messages
                .Select(m => m.TryGetProperty("op", out var op) ? $"op{op.GetInt32()}" : m.GetProperty("type").GetString())
                .ToArray();
            Assert.Equal([$"op{(int)OpCodes.HandshakeAck}", $"op{(int)OpCodes.Replay}", "live"], types);
            Assert.Equal(["a", "live"], ReplayedTypes(next));
        }

        [Fact]
        public async Task AReleaseThatFails_EndsTheHold_SoLaterEventsAreNotKeptUnsent()
        {
            var socket = new RecordingSocket();
            var connection = new WebSocketConnection(Guid.NewGuid(), socket, new ClaimsPrincipal(), 0);
            static byte[] Event(string type) => Encoding.UTF8.GetBytes($"{{\"type\":\"{type}\"}}");

            connection.Hold();
            await connection.SendEventAsync(Event("held"), TestContext.Current.CancellationToken);
            socket.FailNext = true;
            await Assert.ThrowsAsync<WebSocketException>(() => connection.ReleaseAsync(TestContext.Current.CancellationToken));
            await connection.SendEventAsync(Event("later"), TestContext.Current.CancellationToken);

            Assert.Equal(["later"], socket.Messages.Select(m => m.GetProperty("type").GetString()));
        }

        [Fact]
        public async Task AShardPool_OrAFirstConnect_GetsNoReplay()
        {
            var (gone, socket) = Connect();
            await SendAsync("a");
            var last = LastId(socket);
            _manager.Remove(gone);

            var (bot, botSocket) = Connect(pool: "bots");
            await ReconnectAsync(bot, last);
            var (fresh, freshSocket) = Connect();
            await ReconnectAsync(fresh, null);

            Assert.Empty(ReplayedTypes(botSocket));
            Assert.Empty(ReplayedTypes(freshSocket));
            Assert.False(Ack(freshSocket).GetProperty("resync").GetBoolean());
        }

        /// <summary>Records each text message sent, as JSON.</summary>
        private sealed class RecordingSocket : WebSocket
        {
            public List<JsonElement> Messages { get; init; } = [];

            /// <summary>The next send fails, as on a socket that just went away.</summary>
            public bool FailNext { get; set; }

            public override WebSocketCloseStatus? CloseStatus => null;
            public override string? CloseStatusDescription => null;
            public override WebSocketState State => WebSocketState.Open;
            public override string? SubProtocol => null;

            public override Task SendAsync(ArraySegment<byte> buffer, WebSocketMessageType messageType, bool endOfMessage,
                CancellationToken cancellationToken)
            {
                if (FailNext)
                {
                    FailNext = false;
                    throw new WebSocketException("The socket went away.");
                }
                using var document = JsonDocument.Parse(Encoding.UTF8.GetString(buffer));
                Messages.Add(document.RootElement.Clone());
                return Task.CompletedTask;
            }

            public override void Abort() { }
            public override Task CloseAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken)
                => Task.CompletedTask;
            public override Task CloseOutputAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken)
                => Task.CompletedTask;
            public override Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> buffer, CancellationToken cancellationToken)
                => throw new NotSupportedException();
            public override void Dispose() { }
        }

        private sealed class FailingLog : IGatewayEventLog
        {
            public Task AppendAsync(IReadOnlyCollection<Guid> userIds, GatewayLoggedEvent logged, TimeSpan ttl, CancellationToken ct = default)
                => throw new InvalidOperationException("The log is down.");

            public Task<IReadOnlyList<GatewayLoggedEvent>> ReadAsync(Guid userId, Guid after, int limit, CancellationToken ct = default)
                => throw new InvalidOperationException("The log is down.");
        }

        /// <summary>No role service: these tests send to users only.</summary>
        public class NoRoles : DispatchProxy
        {
            protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
                => throw new NotSupportedException(targetMethod?.Name);
        }

        private sealed class Lifetime : IHostApplicationLifetime, IDisposable
        {
            private readonly CancellationTokenSource _stopping = new();
            public CancellationToken ApplicationStarted => CancellationToken.None;
            public CancellationToken ApplicationStopping => _stopping.Token;
            public CancellationToken ApplicationStopped => CancellationToken.None;
            public void StopApplication() { }
            public void Dispose() => _stopping.Dispose();
        }
    }
}
