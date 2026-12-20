// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

using EchoPhase.DAL.Postgres.Models;
using EchoPhase.Types.Result;

namespace EchoPhase.Security.Authentication.Accounts
{
    /// <summary>
    /// What an administrator does to another user's account: the one path for
    /// the CLI today, and for an admin endpoint or an assistant later. It
    /// checks no permission; the caller (a controller, the CLI) does.
    /// </summary>
    public interface IAccountAdminService
    {
        /// <summary>Ends every session of the user and the access tokens issued for them.</summary>
        Task<IServiceResult> EndAllSessionsAsync(User user, CancellationToken ct = default);

        /// <summary>Locks the account until <paramref name="until"/> and ends its sessions.</summary>
        Task<IServiceResult> LockAsync(User user, DateTimeOffset until, CancellationToken ct = default);

        /// <summary>Lifts a lockout and resets the count of failed sign-ins.</summary>
        Task<IServiceResult> UnlockAsync(User user, CancellationToken ct = default);

        /// <summary>
        /// Sets a new password without the current one and ends every session.
        /// A password the rules refuse changes nothing.
        /// </summary>
        Task<IServiceResult> SetPasswordAsync(User user, string password, CancellationToken ct = default);

        /// <summary>
        /// Deletes the user and, by cascade, what they own; refused for the
        /// only admin. Their file bytes stay in object storage until `prune`
        /// removes the objects without a record.
        /// </summary>
        Task<IServiceResult> DeleteAsync(User user, CancellationToken ct = default);
    }
}
