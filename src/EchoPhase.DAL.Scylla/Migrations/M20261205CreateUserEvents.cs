// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

using EchoPhase.DAL.Scylla.Interfaces;
using ScyllaDatabase = EchoPhase.DAL.Scylla.Database.Database;

namespace EchoPhase.DAL.Scylla.Migrations
{
    /// <summary>Users' realtime events, oldest first, kept a day (by TTL) to replay after a reconnect.</summary>
    public class M20261205CreateUserEvents : IMigration
    {
        private const string Table = "user_events";

        public string Id => "20261205_create_user_events";

        public Task Up(ScyllaDatabase db, CancellationToken ct = default)
            => db.ApplyMigrationAsync(m =>
                // Every row has the same TTL: whole time windows expire at
                // once and go as SSTables, without a pile of tombstones.
                m.CreateTable(Table, t => t
                        .Uuid("user_id")
                        .Uuid("id")
                        .Text("type")
                        .Text("payload")
                        .Text("intents")
                        .Timestamp("created_at")
                        .PrimaryKey("user_id", "id")
                        .ClusterKey("id")
                        .WithCompaction("TimeWindowCompactionStrategy",
                            ("compaction_window_unit", "HOURS"), ("compaction_window_size", "1")),
                    ifNotExists: true), ct);

        public Task Down(ScyllaDatabase db, CancellationToken ct = default)
            => db.ApplyMigrationAsync(m => m.DropTable(Table, ifExists: true), ct);

        public async Task<bool> Validate(ScyllaDatabase db, CancellationToken ct = default)
        {
            var rows = await db.ExecuteQueryAsync(
                "SELECT table_name FROM system_schema.tables WHERE keyspace_name = ? AND table_name = ?",
                [db.Keyspace, Table],
                ct);
            return rows.Any();
        }
    }
}
