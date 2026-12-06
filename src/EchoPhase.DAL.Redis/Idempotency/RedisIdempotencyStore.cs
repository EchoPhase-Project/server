// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

using System.Text.Json;
using StackExchange.Redis;

namespace EchoPhase.DAL.Redis.Idempotency
{
    /// <summary>
    /// Idempotency keys in Valkey, shared by every instance: a claim is one SET
    /// NX (so two concurrent requests never both run), a response replaces it.
    /// </summary>
    public sealed class RedisIdempotencyStore : IIdempotencyStore
    {
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

        private readonly Func<IConnectionMultiplexer> _redis;

        /// <param name="redis">Resolved per call: the connection opens on first use, as elsewhere.</param>
        public RedisIdempotencyStore(Func<IConnectionMultiplexer> redis)
        {
            _redis = redis;
        }

        public async Task<IdempotencyState> BeginAsync(string key, string bodyHash, TimeSpan pending, CancellationToken ct = default)
        {
            var db = _redis().GetDatabase();
            if (await db.StringSetAsync(key, JsonSerializer.Serialize(new Entry(bodyHash, null), Json), pending, When.NotExists))
                return new IdempotencyState(IdempotencyBegin.Started);

            var value = await db.StringGetAsync(key);
            // Gone between the two calls (it expired, or was let go): claim it again.
            if (value.IsNullOrEmpty)
                return await BeginAsync(key, bodyHash, pending, ct);
            var entry = JsonSerializer.Deserialize<Entry>(value.ToString(), Json)
                ?? throw new RedisException($"Idempotency key {key} holds no entry.");
            if (entry.Hash != bodyHash)
                return new IdempotencyState(IdempotencyBegin.Mismatch);
            return entry.Response is null
                ? new IdempotencyState(IdempotencyBegin.InProgress)
                : new IdempotencyState(IdempotencyBegin.Completed, entry.Response);
        }

        public Task CompleteAsync(string key, string bodyHash, IdempotentResponse response, TimeSpan ttl, CancellationToken ct = default)
            => _redis().GetDatabase().StringSetAsync(key, JsonSerializer.Serialize(new Entry(bodyHash, response), Json), ttl);

        public Task AbandonAsync(string key, CancellationToken ct = default)
            => _redis().GetDatabase().KeyDeleteAsync(key);

        // The body's hash, and the response once there is one (null: running).
        private sealed record Entry(string Hash, IdempotentResponse? Response);
    }
}
