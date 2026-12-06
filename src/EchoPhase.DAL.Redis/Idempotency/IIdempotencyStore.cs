// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

namespace EchoPhase.DAL.Redis.Idempotency
{
    /// <summary>What a request with an idempotency key found.</summary>
    public enum IdempotencyBegin
    {
        /// <summary>The key is new: this request runs, and its response is kept.</summary>
        Started,

        /// <summary>A request with this key and body is still running.</summary>
        InProgress,

        /// <summary>A request with this key and body is done: its response is kept.</summary>
        Completed,

        /// <summary>The key came with another body before.</summary>
        Mismatch,
    }

    /// <summary>A kept response: its status, its headers and its body.</summary>
    /// <param name="Status">The HTTP status.</param>
    /// <param name="Headers">The response headers to send again (Content-Type among them).</param>
    /// <param name="Body">The body as it was sent.</param>
    public sealed record IdempotentResponse(int Status, IReadOnlyDictionary<string, string> Headers, byte[] Body);

    /// <summary>The result of <see cref="IIdempotencyStore.BeginAsync"/>: what was found, and the kept response when done.</summary>
    public sealed record IdempotencyState(IdempotencyBegin Begin, IdempotentResponse? Response = null);

    /// <summary>
    /// Idempotency keys and the responses they keep. A key is claimed by the
    /// first request (with the hash of its body), then holds that request's
    /// response until it expires.
    /// </summary>
    public interface IIdempotencyStore
    {
        /// <summary>Claims <paramref name="key"/> for a request with <paramref name="bodyHash"/>, for <paramref name="pending"/> at most; or tells what holds it.</summary>
        Task<IdempotencyState> BeginAsync(string key, string bodyHash, TimeSpan pending, CancellationToken ct = default);

        /// <summary>Keeps the response of the request that claimed the key, for <paramref name="ttl"/>.</summary>
        Task CompleteAsync(string key, string bodyHash, IdempotentResponse response, TimeSpan ttl, CancellationToken ct = default);

        /// <summary>Lets the key go (the request failed): a retry runs again.</summary>
        Task AbandonAsync(string key, CancellationToken ct = default);
    }
}
