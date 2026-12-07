// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Concurrent;

namespace EchoPhase.WebSockets.EventLog
{
    /// <summary>
    /// When the event log last failed to keep an event of each user: a replay
    /// from before that time would miss it without a sign, so it answers
    /// resync instead. Kept in this process (the log's own outage is rare and
    /// a restart closes every socket anyway); entries older than the log's
    /// time to live are dropped as they are read.
    /// </summary>
    public sealed class GatewayLogGaps
    {
        private readonly ConcurrentDictionary<Guid, DateTimeOffset> _last = new();

        /// <summary>An event of these users, made at <paramref name="at"/>, is not in the log.</summary>
        public void Missed(IEnumerable<Guid> userIds, DateTimeOffset at)
        {
            foreach (var user in userIds)
                _last.AddOrUpdate(user, at, (_, before) => at > before ? at : before);
        }

        /// <summary>
        /// Whether the log missed an event of the user after <paramref name="since"/>;
        /// gaps older than <paramref name="horizon"/> are forgotten.
        /// </summary>
        public bool MissedSince(Guid userId, DateTimeOffset since, DateTimeOffset horizon)
        {
            if (!_last.TryGetValue(userId, out var at))
                return false;
            if (at < horizon)
            {
                _last.TryRemove(new KeyValuePair<Guid, DateTimeOffset>(userId, at));
                return false;
            }
            return at >= since;
        }
    }
}
