// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

using System.Reflection;
using ByteBard.AsyncAPI;
using ByteBard.AsyncAPI.Models;
using EchoPhase.Cli.Commands.Contract;
using EchoPhase.Server.OpenApi;
using EchoPhase.Server.Services.Diagnostics;
using EchoPhase.WebSockets.Constants;
using EchoPhase.WebSockets.Processors.Payloads;

namespace EchoPhase.Server.Realtime
{
    /// <summary>
    /// The gateway's protocol as an AsyncAPI 3.0 document, made from the same
    /// lists as the OpenAPI components (<see cref="RealtimeEvents.All"/>,
    /// <see cref="RealtimeEventsDocumentFilter.ProtocolPayloads"/>): the server
    /// and its path, one channel, what a client sends (handshake, ping, adjust,
    /// disconnect) and what it gets (acks, pong, errors, the replay and every
    /// event). The payloads are not written twice: they refer to the schemas
    /// in openapi.json, which is published beside this document.
    /// </summary>
    public sealed class GatewayAsyncApi : IGatewayContract
    {
        public const string OpenApiFile = "./openapi.json";
        private const string OpenApiFormat = "application/vnd.oai.openapi+json;version=3.0.0";
        private const string Channel = "gateway";

        // What the client sends (the server receives), by op code and its payload (null: none).
        private static readonly (OpCodes Op, Type? Payload, string Summary)[] FromClient =
        [
            (OpCodes.Handshake, typeof(HandshakePayload), "Sets the intents, the shard pool, and (on a reconnect) the last event id to resume from."),
            (OpCodes.Ping, null, "Keeps the connection open: send one every half heartbeat interval."),
            (OpCodes.Adjust, typeof(AdjustPayload), "Changes the intents of an open connection."),
            (OpCodes.Disconnect, typeof(DisconnectPayload), "Closes the connection."),
        ];

        // What the server sends besides the events.
        private static readonly (OpCodes Op, Type? Payload, string Summary)[] FromServer =
        [
            (OpCodes.HandshakeAck, typeof(HandshakeAckPayload), "The intents granted and the heartbeat interval; resync when missed events cannot be replayed, and the cursor."),
            (OpCodes.Pong, null, "The answer to a ping."),
            (OpCodes.AdjustAck, typeof(AdjustAckPayload), "The intents after an adjust."),
            (OpCodes.DisconnectAck, typeof(DisconnectAckPayload), "The connection is closing."),
            (OpCodes.Error, typeof(ErrorPayload), "A message the server refused."),
            (OpCodes.Replay, typeof(ReplayPayload), "After the ack of a reconnect: the events missed since the last event id, oldest first, in batches; then live events."),
        ];

        public string AsyncApiJson() => Build().SerializeAsJson(AsyncApiVersion.AsyncApi3_0);

        public static AsyncApiDocument Build()
        {
            var messages = new Dictionary<string, AsyncApiMessage>(StringComparer.Ordinal);

            foreach (var (op, payload, summary) in FromClient.Concat(FromServer))
                messages[op.ToString()] = Protocol(op, payload, summary);
            foreach (var type in RealtimeEvents.All)
            {
                var attribute = type.GetCustomAttribute<RealtimeEventAttribute>()
                    ?? throw new InvalidOperationException($"{type.Name} is listed as an event but has no [RealtimeEvent].");
                messages[type.Name] = new AsyncApiMessage
                {
                    Name = attribute.Type,
                    Title = attribute.Type,
                    Summary = $"An event; a connection needs the intent \"{attribute.Intent}\".",
                    ContentType = "application/json",
                    Payload = new AsyncApiMultiFormatSchema
                    {
                        SchemaFormat = OpenApiFormat,
                        Schema = Schema(type.Name),
                    },
                    Extensions = new Dictionary<string, ByteBard.AsyncAPI.Models.Interfaces.IAsyncApiExtension>
                    {
                        ["x-intent"] = new AsyncApiAny(attribute.Intent),
                    },
                };
            }

            var channelMessages = messages.Keys.ToDictionary(
                name => name, name => (AsyncApiMessage)new AsyncApiMessageReference($"#/components/messages/{name}"));
            static AsyncApiMessageReference In(string name) => new($"#/channels/{Channel}/messages/{name}");

            return new AsyncApiDocument
            {
                Info = new AsyncApiInfo
                {
                    Title = "EchoPhase gateway",
                    // The release the document comes with (the image tag), as the
                    // artifact it is published in: 0.0.0-local outside a build.
                    Version = ServerVersion.Current,
                    Description = "The realtime gateway of the EchoPhase API: one WebSocket per client, events by intent, "
                        + "resume after a reconnect. Text messages, JSON. Authentication: the access token of the "
                        + "REST API (its cookie, or Authorization: Bearer) when the socket opens.",
                },
                DefaultContentType = "application/json",
                Servers = new Dictionary<string, AsyncApiServer>
                {
                    ["gateway"] = new AsyncApiServer
                    {
                        Host = "{host}",
                        PathName = "/api/v1/gateway",
                        Protocol = "wss",
                        Description = "The API's own host.",
                        Variables = new Dictionary<string, AsyncApiServerVariable>
                        {
                            ["host"] = new AsyncApiServerVariable { Default = "localhost:8080", Description = "The API host." },
                        },
                    },
                },
                Channels = new Dictionary<string, AsyncApiChannel>
                {
                    [Channel] = new AsyncApiChannel
                    {
                        Address = "/api/v1/gateway",
                        Description = "The client's connection: protocol messages ({ op, d }) both ways, and events ({ type, … }) from the server.",
                        Messages = channelMessages,
                    },
                },
                Operations = new Dictionary<string, AsyncApiOperation>
                {
                    ["receiveFromClient"] = new AsyncApiOperation
                    {
                        Action = AsyncApiAction.Receive,
                        Channel = new AsyncApiChannelReference($"#/channels/{Channel}"),
                        Summary = "What a client sends.",
                        Messages = [.. FromClient.Select(m => In(m.Op.ToString()))],
                    },
                    ["sendProtocol"] = new AsyncApiOperation
                    {
                        Action = AsyncApiAction.Send,
                        Channel = new AsyncApiChannelReference($"#/channels/{Channel}"),
                        Summary = "The server's protocol messages.",
                        Messages = [.. FromServer.Select(m => In(m.Op.ToString()))],
                    },
                    ["sendEvents"] = new AsyncApiOperation
                    {
                        Action = AsyncApiAction.Send,
                        Channel = new AsyncApiChannelReference($"#/channels/{Channel}"),
                        Summary = "Events, to the connections whose intents allow them. A logged event has an id: "
                            + "send the last one handled as lastEventId in the handshake of a reconnect.",
                        Messages = [.. RealtimeEvents.All.Select(t => In(t.Name))],
                    },
                },
                Components = new AsyncApiComponents { Messages = messages },
            };
        }

        // A protocol message: { op: <its code>, d: <its payload> }. In the
        // OpenAPI schema format as the events are: d refers to OpenAPI schemas
        // (a discriminator object among them), which the AsyncAPI schema
        // dialect does not allow. So no const (not in OpenAPI 3.0): an enum of one.
        private static AsyncApiMessage Protocol(OpCodes op, Type? payload, string summary)
        {
            var envelope = new AsyncApiJsonSchema
            {
                Type = SchemaType.Object,
                Required = new HashSet<string> { "op" },
                Properties = new Dictionary<string, AsyncApiJsonSchema>
                {
                    ["op"] = new AsyncApiJsonSchema { Type = SchemaType.Integer, Enum = [new AsyncApiAny((int)op)] },
                },
            };
            if (payload is not null)
            {
                envelope.Properties["d"] = new AsyncApiJsonSchemaReference($"{OpenApiFile}#/components/schemas/{payload.Name}");
                envelope.Required.Add("d");
            }
            return new AsyncApiMessage
            {
                Name = op.ToString(),
                Title = $"{op} (op {(int)op})",
                Summary = summary,
                ContentType = "application/json",
                Payload = new AsyncApiMultiFormatSchema { SchemaFormat = OpenApiFormat, Schema = envelope },
            };
        }

        private static AsyncApiJsonSchemaReference Schema(string name)
            => new($"{OpenApiFile}#/components/schemas/{name}");
    }
}
