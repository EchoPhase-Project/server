// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

using EchoPhase.DAL.Scylla.Interfaces;
using ScyllaDatabase = EchoPhase.DAL.Scylla.Database.Database;

namespace EchoPhase.DAL.Scylla.Migrations
{
    /// <summary>A queued run's start, so a restart queues it again instead of interrupting it.</summary>
    public class M20261224AddActiveBlockRunStart : IMigration
    {
        public string Id => "20261224_add_active_block_run_start";

        public async Task Up(ScyllaDatabase db, CancellationToken ct = default)
        {
            if (!await Validate(db, ct))
                await db.ApplyMigrationAsync(m => m.AlterTable("block_runs_active", t => t.AddColumn("run_start", "text")), ct);
        }

        // Survives a half-applied Up: only if the column is there.
        public async Task Down(ScyllaDatabase db, CancellationToken ct = default)
        {
            if (await Validate(db, ct))
                await db.ApplyMigrationAsync(m => m.AlterTable("block_runs_active", t => t.DropColumn("run_start")), ct);
        }

        public async Task<bool> Validate(ScyllaDatabase db, CancellationToken ct = default)
        {
            var rows = await db.ExecuteQueryAsync(
                "SELECT column_name FROM system_schema.columns WHERE keyspace_name = ? AND table_name = ?",
                [db.Keyspace, "block_runs_active"],
                ct);
            return rows.Any(r => r.GetValue<string>("column_name") == "run_start");
        }
    }
}
