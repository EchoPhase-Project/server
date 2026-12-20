// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

using EchoPhase.DAL.Postgres.Models;
using EchoPhase.Identity;
using EchoPhase.Security.Authentication.Jwt.Providers;
using EchoPhase.Security.Hashers;
using EchoPhase.Types.Result;
using Microsoft.AspNetCore.Identity;

namespace EchoPhase.Security.Authentication.Accounts
{
    public class AccountAdminService : IAccountAdminService
    {
        private readonly UserManager<User> _userManager;
        private readonly ISessionProvider _sessions;
        private readonly PasswordHashingGate _hashing;
        private readonly IRoleService _roles;

        public AccountAdminService(
            UserManager<User> userManager, ISessionProvider sessions, PasswordHashingGate hashing, IRoleService roles)
        {
            _userManager = userManager;
            _sessions = sessions;
            _hashing = hashing;
            _roles = roles;
        }

        public async Task<IServiceResult> EndAllSessionsAsync(User user, CancellationToken ct = default)
        {
            // The stamp first: the access tokens still out fail their next
            // check even if the session store fails after it.
            var result = await _userManager.UpdateSecurityStampAsync(user);
            if (!result.Succeeded)
                return Refused(result);
            await _sessions.RevokeAllAsync(user.Id, ct);
            return ServiceResult.Success();
        }

        public async Task<IServiceResult> LockAsync(User user, DateTimeOffset until, CancellationToken ct = default)
        {
            // Identity ignores a lockout end while lockout is disabled for the user.
            var result = await _userManager.SetLockoutEnabledAsync(user, true);
            if (result.Succeeded)
                result = await _userManager.SetLockoutEndDateAsync(user, until);
            if (!result.Succeeded)
                return Refused(result);
            // Locked: the sessions must end too, whoever stops waiting.
            return await EndAllSessionsAsync(user, CancellationToken.None);
        }

        public async Task<IServiceResult> UnlockAsync(User user, CancellationToken ct = default)
        {
            var result = await _userManager.SetLockoutEndDateAsync(user, null);
            if (result.Succeeded)
                result = await _userManager.ResetAccessFailedCountAsync(user);
            return Result(result);
        }

        public async Task<IServiceResult> SetPasswordAsync(User user, string password, CancellationToken ct = default)
        {
            // One save that checks the password first: a refused or cancelled
            // change leaves the old password, never none.
            var result = await _hashing.RunAsync(async () => await _userManager.ResetPasswordAsync(
                user, await _userManager.GeneratePasswordResetTokenAsync(user), password), ct);
            if (!result.Succeeded)
                return Refused(result);

            // Changed: the old sessions end whatever comes next.
            var ended = await EndAllSessionsAsync(user, CancellationToken.None);
            // The failed sign-ins of the old password no longer count; a
            // failure here changes nothing above.
            await _userManager.ResetAccessFailedCountAsync(user);
            return ended;
        }

        public async Task<IServiceResult> DeleteAsync(User user, CancellationToken ct = default)
        {
            if (await _roles.IsOnlyAdminAsync(user))
                return ServiceResult.Failure(e => e.Set(AccountErrors.LastAdmin,
                    "This is the only admin; make someone else admin first."));

            await _sessions.RevokeAllAsync(user.Id, ct);
            return Result(await _userManager.DeleteAsync(user));
        }

        private static IServiceResult Result(IdentityResult result)
            => result.Succeeded ? ServiceResult.Success() : Refused(result);

        private static IServiceResult Refused(IdentityResult result)
            => ServiceResult.Failure(e => e.Set(AccountErrors.Invalid,
                string.Join(" ", result.Errors.Select(x => x.Description))));
    }
}
