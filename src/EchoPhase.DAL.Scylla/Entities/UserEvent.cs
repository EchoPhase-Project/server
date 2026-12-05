// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

namespace EchoPhase.DAL.Scylla.Entities
{
    /// <summary>
    /// A realtime event a user was sent, kept for a short while (TTL) so a
    /// client that reconnects gets the ones it missed: a partition per user,
    /// oldest first.
    /// </summary>
    public class UserEvent
    {
        public Guid UserId { get; set; }

        /// <summary>UUIDv7, made when the event was sent: byte order is sending order.</summary>
        public Guid Id { get; set; }

        /// <summary>The event's type, such as block_run.completed.</summary>
        public string Type { get; set; } = string.Empty;

        /// <summary>The event as it was sent (JSON, its id included).</summary>
        public string Payload { get; set; } = string.Empty;

        /// <summary>The intents a connection needs to get it (stored as JSON).</summary>
        public string[] Intents { get; set; } = [];

        public DateTimeOffset CreatedAt { get; set; }
    }
}
