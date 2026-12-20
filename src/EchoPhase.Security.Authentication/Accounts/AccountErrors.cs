// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

using EchoPhase.Identity;
using EchoPhase.Types.Result;

namespace EchoPhase.Security.Authentication.Accounts
{
    /// <summary>Error codes of what an admin does to an account.</summary>
    public static class AccountErrors
    {
        /// <summary>Identity refused the change (a weak password, a failed save).</summary>
        public const string Invalid = ErrorCodes.Invalid;

        /// <summary>The user is the only admin: deleting them would leave none.</summary>
        public const string LastAdmin = RoleErrors.LastAdmin;
    }
}
