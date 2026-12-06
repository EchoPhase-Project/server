// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

using EchoPhase.Types.Changes;

namespace EchoPhase.Server.Tests
{
    /// <summary>Records the data change events a service sends, as "Kind change id -> users".</summary>
    public sealed class RecordingDataChanges : IDataChangeEvents
    {
        public List<(DataKind Kind, string Change, Guid Id, Guid? Stamp, Guid[] Audience)> Sent { get; } = [];

        public Task ChangedAsync(DataKind kind, Guid id, Guid? stamp, IReadOnlyCollection<Guid> audience,
            CancellationToken ct = default)
        {
            Sent.Add((kind, "changed", id, stamp, [.. audience.Order()]));
            return Task.CompletedTask;
        }

        public Task RemovedAsync(DataKind kind, Guid id, IReadOnlyCollection<Guid> audience, CancellationToken ct = default)
        {
            Sent.Add((kind, "removed", id, null, [.. audience.Order()]));
            return Task.CompletedTask;
        }

        /// <summary>The events of one kind, as (change, id, sorted users).</summary>
        public IEnumerable<(string Change, Guid Id, Guid[] Audience)> Of(DataKind kind)
            => Sent.Where(e => e.Kind == kind).Select(e => (e.Change, e.Id, e.Audience));
    }
}
