// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

using EchoPhase.DAL.Postgres.Repositories;
using EchoPhase.Security.Authentication.Accounts;

namespace EchoPhase.Cli.Commands.User.Unlock
{
    public class UnlockSettings : UserSettings
    {
    }

    /// <summary>Lifts a lockout after failed sign-ins and resets the failure count.</summary>
    public class UnlockCommand : AsyncCommand<UnlockSettings>
    {
        private readonly UserRepository _users;
        private readonly IAccountAdminService _accounts;

        public UnlockCommand(UserRepository users, IAccountAdminService accounts)
        {
            _users = users;
            _accounts = accounts;
        }

        public override async Task<int> ExecuteAsync(CommandContext context, UnlockSettings settings, CancellationToken cancellationToken)
        {
            if (await UserLookup.FindAsync(_users, settings.Username, cancellationToken) is not { } user)
                return CliExit.Failure;

            var result = await _accounts.UnlockAsync(user, cancellationToken);
            if (!result.Successful)
            {
                AnsiConsole.MarkupLineInterpolated($"[red]{result.Error.Message}[/]");
                return CliExit.Failure;
            }

            if (settings.Verbose)
                AnsiConsole.MarkupLineInterpolated($"[green]'{settings.Username}' can sign in again.[/]");
            return settings.Continue ? CliExit.StartServer : CliExit.Success;
        }
    }
}
