// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

using Microsoft.AspNetCore.Mvc.Filters;

namespace EchoPhase.Server.Idempotency
{
    /// <summary>Where the key of an idempotent request comes from, and whom it belongs to.</summary>
    public enum IdempotencySource
    {
        /// <summary>The Idempotency-Key header, of the signed-in user.</summary>
        User,

        /// <summary>The webhook's delivery-id header (a parameter of its trigger), once its secret is right.</summary>
        Webhook,
    }

    /// <summary>
    /// The action runs once for a key: a repeat with the same key and body gets
    /// the first response, kept for a day; the same key with another body gets
    /// 422; a repeat while the first runs gets 409. Without a key, the request
    /// runs as usual. For actions that create or start something (server ADR 0001).
    /// </summary>
    [AttributeUsage(AttributeTargets.Method)]
    public sealed class IdempotentAttribute : Attribute, IFilterFactory
    {
        public IdempotentAttribute(IdempotencySource source = IdempotencySource.User)
        {
            Source = source;
        }

        public IdempotencySource Source { get; }

        public bool IsReusable => false;

        public IFilterMetadata CreateInstance(IServiceProvider services)
            => ActivatorUtilities.CreateInstance<IdempotencyFilter>(services, Source);
    }
}
