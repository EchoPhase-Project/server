// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using EchoPhase.Server.Realtime;
using EchoPhase.WebSockets;

namespace EchoPhase.Server.Tests
{
    /// <summary>
    /// The gateway's events: every record is listed (the contract is made from
    /// the list), its type matches its attribute, and the wire shape is the one
    /// the anonymous objects had before (clients read it).
    /// </summary>
    public class RealtimeEventsTests
    {
        private static readonly Guid Run = Guid.Parse("01a24635-fce2-71d5-9e8f-c28cf18c8ef9");

        [Fact]
        public void EveryEventRecord_IsListed_AndItsTypeIsItsAttributes()
        {
            var marked = typeof(RealtimeEvents).Assembly.GetTypes()
                .Where(t => t.GetCustomAttribute<RealtimeEventAttribute>() is not null)
                .ToHashSet();

            Assert.Equal(marked, RealtimeEvents.All.ToHashSet());
            Assert.All(RealtimeEvents.All, t =>
                Assert.Equal(t.GetCustomAttribute<RealtimeEventAttribute>()?.Type, t.GetField("TypeName")?.GetValue(null)));
            Assert.Equal(RealtimeEvents.All.Count,
                RealtimeEvents.All.Select(t => t.GetCustomAttribute<RealtimeEventAttribute>()?.Type).Distinct().Count());
        }

        public static TheoryData<object, object> SameShape() => new()
        {
            {
                new BlockRunStartedEvent(new BlockRunStartedData(Run, "queued")),
                new { type = "block_run.started", run = new { runId = Run, status = "queued" } }
            },
            {
                new BlockRunCompletedEvent(new BlockRunCompletedData(Run, "failed", 16, null)),
                new { type = "block_run.completed", run = new { runId = Run, status = "failed", durationMs = 16L, errorCount = (int?)null } }
            },
            {
                new BlockRunProgressEvent(new BlockRunProgressData(Run, 3, 2, "Print")),
                new { type = "block_run.progress", run = new { runId = Run, steps = 3, blockId = 2, blockType = "Print" } }
            },
            {
                new BlockRunBlockFailedEvent(new BlockRunBlockFailedData(Run, 2, "Boom", "failed")),
                new { type = "block_run.block_failed", run = new { runId = Run, blockId = 2, errorType = "Boom", message = "failed" } }
            },
            {
                new DiscordGatewayFailedEvent(new DiscordGatewayFailedData(Run, "bot", 4004, "Bad token")),
                new { type = "discord_gateway.failed", gateway = new { connectionId = Run, connection = "bot", closeCode = (int?)4004, message = "Bad token" } }
            },
        };

        [Theory]
        [MemberData(nameof(SameShape))]
        public void TheWireShape_IsTheOneClientsRead(object record, object before)
        {
            var now = JsonSerializer.SerializeToNode(record, record.GetType(), WebSocketService.JsonOptions);
            var then = JsonSerializer.SerializeToNode(before, before.GetType(), WebSocketService.JsonOptions);

            Assert.True(JsonNode.DeepEquals(now, then), $"{now?.ToJsonString()} is not {then?.ToJsonString()}");
        }
    }
}
