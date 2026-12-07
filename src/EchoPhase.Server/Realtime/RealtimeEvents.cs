// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Concurrent;
using System.Reflection;
using EchoPhase.Connections.Models;
using EchoPhase.Security.Authentication.Impersonation;
using EchoPhase.Security.BitMasks.Constants;
using EchoPhase.Server.Controllers.Api.v1.Notifications;

namespace EchoPhase.Server.Realtime
{
    /// <summary>
    /// A record that is a gateway event: its <c>type</c> on the wire and the
    /// intent a connection needs to get it. The contract (OpenAPI, AsyncAPI)
    /// describes every record listed in <see cref="RealtimeEvents.All"/>.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, Inherited = false)]
    public sealed class RealtimeEventAttribute : Attribute
    {
        public RealtimeEventAttribute(string type, string intent)
        {
            Type = type;
            Intent = intent;
        }

        public string Type { get; }

        public string Intent { get; }
    }

    /// <summary>The gateway's events, in one list: the contract is made from it.</summary>
    public static class RealtimeEvents
    {
        private static readonly ConcurrentDictionary<Type, RealtimeEventAttribute> Attributes = new();

        /// <summary>The [RealtimeEvent] of an event record; throws for a type that is not one.</summary>
        public static RealtimeEventAttribute AttributeOf(Type type)
            => Attributes.GetOrAdd(type, t => t.GetCustomAttribute<RealtimeEventAttribute>()
                ?? throw new InvalidOperationException($"{t.Name} is not a gateway event: it has no [RealtimeEvent]."));

        /// <summary>
        /// The intents a connection needs to get this event, from its record:
        /// the one place, so the sender and the contract cannot differ.
        /// </summary>
        public static HashSet<string> IntentsOf(object message) => [AttributeOf(message.GetType()).Intent];

        /// <inheritdoc cref="IntentsOf(object)"/>
        public static HashSet<string> IntentsOf<TEvent>() => [AttributeOf(typeof(TEvent)).Intent];

        public static readonly IReadOnlyList<Type> All =
        [
            typeof(BlockRunStartedEvent),
            typeof(BlockRunCompletedEvent),
            typeof(BlockRunProgressEvent),
            typeof(BlockRunBlockFailedEvent),
            typeof(NotificationCreatedEvent),
            typeof(ConnectionReauthRequiredEvent),
            typeof(DiscordGatewayFailedEvent),
            typeof(ImpersonationStartedEvent),
            typeof(NoteChangedEvent),
            typeof(NoteRemovedEvent),
            typeof(PackageChangedEvent),
            typeof(PackageRemovedEvent),
            typeof(WorkflowChangedEvent),
            typeof(WorkflowRemovedEvent),
            typeof(FileChangedEvent),
            typeof(FileRemovedEvent),
            typeof(SessionChangedEvent),
            typeof(SessionRemovedEvent),
            typeof(ApiClientChangedEvent),
            typeof(ApiClientRemovedEvent),
            typeof(ConnectionChangedEvent),
            typeof(ConnectionRemovedEvent),
            typeof(NotificationChangedEvent),
            typeof(NotificationRemovedEvent),
            typeof(UserChangedEvent),
        ];
    }

    /// <summary>A run of the user's started.</summary>
    /// <param name="Run">The run's id and status.</param>
    [RealtimeEvent(TypeName, Intents.Blocks)]
    public sealed record BlockRunStartedEvent(BlockRunStartedData Run)
    {
        public const string TypeName = "block_run.started";

        /// <summary>The event's type.</summary>
        public string Type => TypeName;
    }

    /// <param name="RunId">The run.</param>
    /// <param name="Status">Its status: queued or running.</param>
    public sealed record BlockRunStartedData(Guid RunId, string Status);

    /// <summary>A run of the user's is done: the run lists patch its row from this.</summary>
    /// <param name="Run">The run's status and its counts.</param>
    [RealtimeEvent(TypeName, Intents.Blocks)]
    public sealed record BlockRunCompletedEvent(BlockRunCompletedData Run)
    {
        public const string TypeName = "block_run.completed";

        /// <summary>The event's type.</summary>
        public string Type => TypeName;
    }

    /// <param name="RunId">The run.</param>
    /// <param name="Status">How it ended: succeeded, failed, cancelled, timedOut or interrupted.</param>
    /// <param name="DurationMs">How long it ran; null when it did not start.</param>
    /// <param name="ErrorCount">How many errors it had; null when unknown.</param>
    public sealed record BlockRunCompletedData(Guid RunId, string Status, long? DurationMs, int? ErrorCount);

    /// <summary>
    /// Where a running run is: steps so far and the block just finished. At
    /// most four a second; a preview, not kept in the event log (no id).
    /// </summary>
    /// <param name="Run">The run's progress.</param>
    [RealtimeEvent(TypeName, Intents.Blocks)]
    public sealed record BlockRunProgressEvent(BlockRunProgressData Run)
    {
        public const string TypeName = "block_run.progress";

        /// <summary>The event's type.</summary>
        public string Type => TypeName;
    }

    /// <param name="RunId">The run.</param>
    /// <param name="Steps">Blocks run so far.</param>
    /// <param name="BlockId">The block just finished.</param>
    /// <param name="BlockType">Its type.</param>
    public sealed record BlockRunProgressData(Guid RunId, int Steps, int BlockId, string BlockType);

    /// <summary>A block of a running run failed; the run may stop or go on (a skipped block).</summary>
    /// <param name="Run">The run and the failure.</param>
    [RealtimeEvent(TypeName, Intents.Blocks)]
    public sealed record BlockRunBlockFailedEvent(BlockRunBlockFailedData Run)
    {
        public const string TypeName = "block_run.block_failed";

        /// <summary>The event's type.</summary>
        public string Type => TypeName;
    }

    /// <param name="RunId">The run.</param>
    /// <param name="BlockId">The block that failed.</param>
    /// <param name="ErrorType">The kind of error.</param>
    /// <param name="Message">What went wrong, in English.</param>
    public sealed record BlockRunBlockFailedData(Guid RunId, int BlockId, string ErrorType, string Message);

    /// <summary>A new notification for the user, whole: the bell merges it in with no request.</summary>
    /// <param name="Notification">The notification, as the inbox lists it.</param>
    [RealtimeEvent(TypeName, Intents.Notifications)]
    public sealed record NotificationCreatedEvent(NotificationResponse Notification)
    {
        public const string TypeName = "notification.created";

        /// <summary>The event's type.</summary>
        public string Type => TypeName;
    }

    /// <summary>A connection of the user's needs to be signed in again (its token was refused).</summary>
    /// <param name="Connection">The connection, without token material.</param>
    [RealtimeEvent(TypeName, Intents.Connections)]
    public sealed record ConnectionReauthRequiredEvent(ConnectionSummary Connection)
    {
        public const string TypeName = "connection.reauth_required";

        /// <summary>The event's type.</summary>
        public string Type => TypeName;
    }

    /// <summary>The Discord gateway of a connection of the user's closed with an error.</summary>
    /// <param name="Gateway">Which connection, and how it closed.</param>
    [RealtimeEvent(TypeName, Intents.Connections)]
    public sealed record DiscordGatewayFailedEvent(DiscordGatewayFailedData Gateway)
    {
        public const string TypeName = "discord_gateway.failed";

        /// <summary>The event's type.</summary>
        public string Type => TypeName;
    }

    /// <param name="ConnectionId">The connection.</param>
    /// <param name="Connection">Its name.</param>
    /// <param name="CloseCode">Discord's close code; null when the socket dropped.</param>
    /// <param name="Message">What happened, in English.</param>
    public sealed record DiscordGatewayFailedData(Guid ConnectionId, string Connection, int? CloseCode, string Message);

    /// <summary>Someone started acting as the user.</summary>
    /// <param name="Impersonation">Who, why, and until when.</param>
    [RealtimeEvent(TypeName, Intents.Impersonation)]
    public sealed record ImpersonationStartedEvent(ImpersonationNotice Impersonation)
    {
        public const string TypeName = "impersonation.started";

        /// <summary>The event's type.</summary>
        public string Type => TypeName;
    }
}
