// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using EchoPhase.Server.OpenApi;
using EchoPhase.Server.Realtime;
using EchoPhase.WebSockets.Constants;

namespace EchoPhase.Server.Tests
{
    /// <summary>
    /// The gateway's AsyncAPI document: AsyncAPI 3, every event and every
    /// protocol message, and every schema it refers to in openapi.json is one
    /// the OpenAPI document filter puts there.
    /// </summary>
    public partial class GatewayAsyncApiTests
    {
        private static readonly JsonNode Document =
            JsonNode.Parse(new GatewayAsyncApi().AsyncApiJson()) ?? throw new InvalidOperationException("No document.");

        [Fact]
        public void IsAsyncApi3_WithEveryEventAndProtocolMessage()
        {
            Assert.StartsWith("3.", Document["asyncapi"]?.GetValue<string>());
            var messages = Document["components"]?["messages"]?.AsObject().Select(m => m.Key).ToHashSet() ?? [];

            Assert.All(RealtimeEvents.All, t => Assert.Contains(t.Name, messages));
            foreach (var op in new[] { OpCodes.Handshake, OpCodes.HandshakeAck, OpCodes.Ping, OpCodes.Pong, OpCodes.Replay, OpCodes.Error })
                Assert.Contains(op.ToString(), messages);
            Assert.Equal("send", Document["operations"]?["sendEvents"]?["action"]?.GetValue<string>());
            Assert.Equal(RealtimeEvents.All.Count, Document["operations"]?["sendEvents"]?["messages"]?.AsArray().Count);
        }

        [Fact]
        public void EverySchemaItRefersTo_IsInTheOpenApiComponents()
        {
            var named = RealtimeEvents.All.Concat(RealtimeEventsDocumentFilter.ProtocolPayloads).Select(t => t.Name).ToHashSet();
            var referred = ExternalRef().Matches(Document.ToJsonString()).Select(m => m.Groups[1].Value).ToHashSet();

            Assert.NotEmpty(referred);
            Assert.Subset(named, referred);
        }

        [GeneratedRegex(@"\./openapi\.json#/components/schemas/(\w+)")]
        private static partial Regex ExternalRef();
    }
}
