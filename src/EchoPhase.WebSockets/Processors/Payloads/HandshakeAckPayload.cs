// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

using EchoPhase.Types.Validation;
using EchoPhase.WebSockets.Attributes;
using EchoPhase.WebSockets.Constants;

namespace EchoPhase.WebSockets.Processors.Payloads
{
    [OpCodePayload(OpCodes.HandshakeAck)]
    public class HandshakeAckPayload : IPayload
    {
        public double HeartbeatInterval
        {
            get; set;
        }
        public string[] Intents { get; set; } = Array.Empty<string>();

        /// <summary>The shard pool the connection is in; null: shared.</summary>
        public string? ShardPool
        {
            get; set;
        }

        /// <summary>
        /// The events since the client's last one cannot be replayed (too old,
        /// too many, or the log failed): the client refreshes what it holds,
        /// then goes on from <see cref="Cursor"/>.
        /// </summary>
        public bool Resync
        {
            get; set;
        }

        /// <summary>
        /// Where the client stands now, as an event id: its last event id until
        /// it handles one, when it has none (a first connect, a resync). Null:
        /// the server keeps no event log.
        /// </summary>
        public Guid? Cursor
        {
            get; set;
        }

        public HandshakeAckPayload()
        {
        }

        public IValidationResult Validate()
        {
            if (HeartbeatInterval <= 0)
                return ValidationResult.Failure(error =>
                    error.Set(nameof(HeartbeatInterval), "HeartbeatInterval must be positive."));

            if (Intents is { Length: 0 })
                return ValidationResult.Failure(error =>
                    error.Set(nameof(Intents), "Intents cannot be empty."));

            return ValidationResult.Success();
        }
    }
}
