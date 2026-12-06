// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

namespace EchoPhase.Types.Changes
{
    /// <summary>What kind of item changed, for <see cref="IDataChangeEvents"/>.</summary>
    public enum DataKind
    {
        Note,
        Package,
        Workflow,
        File,
        Session,
        ApiClient,
        Connection,
        User,
        Notification,
    }

    /// <summary>
    /// Hook for telling the users who see an item that it changed, so their
    /// other tabs and devices load it again; the host sends gateway events.
    /// Called after the save, only when it succeeded. It must not throw: the
    /// change is made already. Events carry the id (and the stamp), never
    /// the item: each receiver reads it with its own access.
    /// </summary>
    public interface IDataChangeEvents
    {
        /// <summary>The item was created or changed (its settings, its shares, its content).</summary>
        /// <param name="kind">What it is.</param>
        /// <param name="id">Its id.</param>
        /// <param name="stamp">Its concurrency stamp after the change; null when it has none.</param>
        /// <param name="audience">The users who may read it now.</param>
        /// <param name="ct">Cancels the sending.</param>
        Task ChangedAsync(DataKind kind, Guid id, Guid? stamp, IReadOnlyCollection<Guid> audience,
            CancellationToken ct = default);

        /// <summary>The item is gone for these users: deleted, or no longer shared with them.</summary>
        /// <param name="kind">What it is.</param>
        /// <param name="id">Its id.</param>
        /// <param name="audience">The users who could read it before.</param>
        /// <param name="ct">Cancels the sending.</param>
        Task RemovedAsync(DataKind kind, Guid id, IReadOnlyCollection<Guid> audience, CancellationToken ct = default);
    }

    /// <summary>No events: for hosts and tests without a gateway.</summary>
    public sealed class NullDataChangeEvents : IDataChangeEvents
    {
        public static readonly NullDataChangeEvents Instance = new();

        public Task ChangedAsync(DataKind kind, Guid id, Guid? stamp, IReadOnlyCollection<Guid> audience,
            CancellationToken ct = default) => Task.CompletedTask;

        public Task RemovedAsync(DataKind kind, Guid id, IReadOnlyCollection<Guid> audience,
            CancellationToken ct = default) => Task.CompletedTask;
    }
}
