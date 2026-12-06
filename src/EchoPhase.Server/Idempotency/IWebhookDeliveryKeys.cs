// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

namespace EchoPhase.Server.Idempotency
{
    /// <summary>The delivery id of an incoming webhook request.</summary>
    public interface IWebhookDeliveryKeys
    {
        /// <summary>
        /// The delivery id the sender put in the trigger's header, once the
        /// webhook's secret is right; null when there is none, or the secret
        /// is wrong (a request without the secret never claims a key).
        /// </summary>
        Task<string?> DeliveryIdAsync(HttpContext context, CancellationToken ct = default);
    }
}
