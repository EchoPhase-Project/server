// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

using EchoPhase.DAL.Postgres.Repositories;
using EchoPhase.Security.Authentication.Accounts;

namespace EchoPhase.Cli.Commands.User.Password
{
    public class PasswordSettings : UserSettings
    {
    }

    /// <summary>
    /// Sets a new password (from standard input, or asked for) and ends every session
    /// of the user: the way back in for an administrator who forgot theirs.
    /// </summary>
    public class PasswordCommand : AsyncCommand<PasswordSettings>
    {
        private readonly UserRepository _users;
        private readonly IAccountAdminService _accounts;

        public PasswordCommand(UserRepository users, IAccountAdminService accounts)
        {
            _users = users;
            _accounts = accounts;
        }

        public override async Task<int> ExecuteAsync(CommandContext context, PasswordSettings settings, CancellationToken cancellationToken)
        {
            if (await UserLookup.FindAsync(_users, settings.Username, cancellationToken) is not { } user)
                return CliExit.Failure;

            string password = UserLookup.ReadSecret("New password:");

            var result = await _accounts.SetPasswordAsync(user, password, cancellationToken);
            if (!result.Successful)
            {
                AnsiConsole.MarkupLineInterpolated($"[red]{result.Error.Message}[/]");
                return CliExit.Failure;
            }

            if (settings.Verbose)
                AnsiConsole.MarkupLineInterpolated($"[green]Password of '{settings.Username}' changed; their sessions are ended.[/]");
            return settings.Continue ? CliExit.StartServer : CliExit.Success;
        }
    }
}
