// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

namespace EchoPhase.Server.Idempotency
{
    public static class IdempotencyErrors
    {
        /// <summary>The idempotency key came before with another request body (422).</summary>
        public const string KeyReused = "IdempotencyKeyReused";

        /// <summary>A request with this idempotency key is still running (409).</summary>
        public const string InProgress = "IdempotencyKeyInProgress";

        /// <summary>The idempotency key is empty or too long (400).</summary>
        public const string InvalidKey = "IdempotencyKeyInvalid";
    }
}
