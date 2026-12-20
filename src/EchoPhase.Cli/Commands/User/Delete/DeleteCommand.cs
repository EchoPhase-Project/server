// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

using System.ComponentModel;
using EchoPhase.DAL.Postgres.Repositories;
using EchoPhase.Identity;
using EchoPhase.Security.Authentication.Accounts;

namespace EchoPhase.Cli.Commands.User.Delete
{
    public class DeleteSettings : UserSettings
    {
        [CommandOption("--confirm")]
        [Description("Delete without asking to type the user name (required when input is redirected)")]
        public bool Confirm { get; set; }
    }

    /// <summary>
    /// Deletes a user and everything they own (workflows, webhooks, connections,
    /// API clients, sessions...: the database cascades). Their sessions are
    /// ended first, so access tokens already issued stop working at once.
    /// </summary>
    public class DeleteCommand : AsyncCommand<DeleteSettings>
    {
        private readonly UserRepository _users;
        private readonly IAccountAdminService _accounts;
        private readonly IRoleService _roles;

        public DeleteCommand(UserRepository users, IAccountAdminService accounts, IRoleService roles)
        {
            _users = users;
            _accounts = accounts;
            _roles = roles;
        }

        public override async Task<int> ExecuteAsync(CommandContext context, DeleteSettings settings, CancellationToken cancellationToken)
        {
            if (await UserLookup.FindAsync(_users, settings.Username, cancellationToken) is not { } user)
                return CliExit.Failure;

            // Before the prompt: nobody types the name to learn it is refused.
            if (await _roles.IsOnlyAdminAsync(user))
            {
                AnsiConsole.MarkupLineInterpolated($"[red]'{settings.Username}' is the only admin; make someone else admin first.[/]");
                return CliExit.Failure;
            }

            if (!settings.Confirm)
            {
                if (Console.IsInputRedirected)
                {
                    AnsiConsole.MarkupLine("[red]Input is redirected: pass --confirm to delete without asking.[/]");
                    return CliExit.Failure;
                }

                string typed = AnsiConsole.Prompt(new TextPrompt<string>(
                    $"Delete '{Markup.Escape(user.UserName ?? settings.Username)}' and everything they own? Type the user name to confirm:")
                    .AllowEmpty());
                if (!UserDeletion.Confirms(typed, user.UserName ?? settings.Username))
                {
                    AnsiConsole.MarkupLine("[yellow]Not deleted.[/]");
                    return CliExit.Failure;
                }
            }

            var result = await _accounts.DeleteAsync(user, cancellationToken);
            if (!result.Successful)
            {
                AnsiConsole.MarkupLineInterpolated($"[red]{result.Error.Message}[/]");
                return CliExit.Failure;
            }

            if (settings.Verbose)
                AnsiConsole.MarkupLineInterpolated($"[green]'{settings.Username}' deleted.[/]");
            return settings.Continue ? CliExit.StartServer : CliExit.Success;
        }
    }

    public static class UserDeletion
    {
        /// <summary>The typed confirmation is the user name, exactly (surrounding spaces aside).</summary>
        public static bool Confirms(string? typed, string username)
            => string.Equals(typed?.Trim(), username, StringComparison.Ordinal);
    }
}
