// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

using System.Reflection;
using System.Text.Json.Nodes;
using EchoPhase.Server.Realtime;
using EchoPhase.WebSockets.Constants;
using EchoPhase.WebSockets.Processors.Payloads;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace EchoPhase.Server.OpenApi
{
    /// <summary>
    /// The gateway's events in the contract's components, though no endpoint
    /// returns them: one schema per record of <see cref="RealtimeEvents.All"/>,
    /// its <c>type</c> a literal (so clients get a literal type), an optional
    /// <c>id</c> (the event log's), and the union <c>RealtimeEvent</c> with a
    /// discriminator on <c>type</c>. Then openapi:check guards the events as it
    /// guards responses.
    /// </summary>
    public sealed class RealtimeEventsDocumentFilter : IDocumentFilter
    {
        public const string UnionName = "RealtimeEvent";

        public void Apply(OpenApiDocument document, DocumentFilterContext context)
        {
            var union = new OpenApiSchema
            {
                Description = "Any event the gateway sends; `type` tells which.",
                OneOf = [],
                Discriminator = new OpenApiDiscriminator { PropertyName = "type", Mapping = new Dictionary<string, OpenApiSchemaReference>() },
            };

            foreach (var type in RealtimeEvents.All)
            {
                var attribute = type.GetCustomAttribute<RealtimeEventAttribute>()
                    ?? throw new InvalidOperationException($"{type.Name} is listed as an event but has no [RealtimeEvent].");
                context.SchemaGenerator.GenerateSchema(type, context.SchemaRepository);
                if (!context.SchemaRepository.Schemas.TryGetValue(type.Name, out var generated) || generated is not OpenApiSchema schema)
                    throw new InvalidOperationException($"No schema was made for the event {type.Name}.");

                schema.Properties ??= new Dictionary<string, IOpenApiSchema>();
                schema.Properties["type"] = new OpenApiSchema
                {
                    Type = JsonSchemaType.String,
                    Enum = [JsonValue.Create(attribute.Type)],
                    Description = "The event's type.",
                };
                schema.Properties["id"] = new OpenApiSchema
                {
                    Type = JsonSchemaType.String,
                    Format = "uuid",
                    Description = "The event's id in the event log (UUIDv7), for a resume after a reconnect; "
                        + "absent on events that are not logged (block_run.progress).",
                };
                schema.Required ??= new HashSet<string>();
                schema.Required.Add("type");
                schema.Extensions ??= new Dictionary<string, IOpenApiExtension>();
                schema.Extensions["x-intent"] = new JsonNodeExtension(JsonValue.Create(attribute.Intent));

                var reference = new OpenApiSchemaReference(type.Name, document);
                union.OneOf.Add(reference);
                union.Discriminator.Mapping[attribute.Type] = reference;
            }

            context.SchemaRepository.Schemas[UnionName] = union;

            // The protocol's messages (the AsyncAPI document refers to them),
            // and a replay's events are events.
            foreach (var payload in ProtocolPayloads)
                context.SchemaGenerator.GenerateSchema(payload, context.SchemaRepository);
            context.SchemaGenerator.GenerateSchema(typeof(OpCodes), context.SchemaRepository);
            if (context.SchemaRepository.Schemas.TryGetValue(nameof(ReplayPayload), out var replay)
                && replay is OpenApiSchema { Properties: { } properties })
                properties["events"] = new OpenApiSchema
                {
                    Type = JsonSchemaType.Array,
                    Items = new OpenApiSchemaReference(UnionName, document),
                    Description = "The missed events, oldest first, each as it was sent (with its id).",
                };
        }

        /// <summary>The data of the gateway's protocol messages (the `d` of each op code that has one).</summary>
        public static readonly IReadOnlyList<Type> ProtocolPayloads =
        [
            typeof(HandshakePayload),
            typeof(HandshakeAckPayload),
            typeof(AdjustPayload),
            typeof(AdjustAckPayload),
            typeof(DisconnectPayload),
            typeof(DisconnectAckPayload),
            typeof(ErrorPayload),
            typeof(ReplayPayload),
        ];
    }
}
