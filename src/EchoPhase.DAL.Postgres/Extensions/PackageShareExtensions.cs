// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

using Microsoft.EntityFrameworkCore;

namespace EchoPhase.DAL.Postgres.Extensions
{
    public static class PackageShareExtensions
    {
        /// <summary>The users a package is shared with (besides its owner).</summary>
        public static Task<List<Guid>> PackageSharedWithAsync(this PostgresContext db, Guid packageId,
            CancellationToken ct = default)
            => db.WorkflowPackageShares.AsNoTracking()
                .Where(s => s.PackageId == packageId)
                .Select(s => s.UserId)
                .ToListAsync(ct);
    }
}
