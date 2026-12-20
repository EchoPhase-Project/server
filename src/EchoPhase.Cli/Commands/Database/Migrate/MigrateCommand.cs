// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

using EchoPhase.DAL.Postgres;
using EchoPhase.DAL.Scylla;
using Microsoft.EntityFrameworkCore;

namespace EchoPhase.Cli.Commands.Database.Migrate
{
    /// <remarks>
    /// Changes the databases directly, not through the services the API
    /// uses: it must run before the server, with no API to call.
    /// </remarks>
    public class MigrateCommand : AsyncCommand<MigrateSettings>
    {
        private readonly PostgresContext _pgContext;
        private readonly ScyllaContext _scyllaContext;

        public MigrateCommand(
            PostgresContext pgContext,
            ScyllaContext scyllaContext
        )
        {
            _pgContext = pgContext;
            _scyllaContext = scyllaContext;
        }

        public override async Task<int> ExecuteAsync(CommandContext context, MigrateSettings settings, CancellationToken cancellationToken)
        {
            var pgPendingMigrations = await _pgContext.Database.GetPendingMigrationsAsync(cancellationToken);
            var scyllaPendingMigrations = await _scyllaContext.Database.GetPendingMigrationsAsync(cancellationToken);

            if (settings.Status)
            {
                // Before an upgrade: what the next start (or 'migrate') would apply.
                var applied = await _pgContext.Database.GetAppliedMigrationsAsync(cancellationToken);
                var table = new Table().AddColumns("Database", "Applied", "Pending");
                table.AddRow("Postgres", applied.Count().ToString(), Markup.Escape(string.Join(", ", pgPendingMigrations)));
                table.AddRow("Scylla", "", Markup.Escape(string.Join(", ", scyllaPendingMigrations.Select(m => m.Id))));
                AnsiConsole.Write(table);
                return CliExit.Success;
            }

            if (pgPendingMigrations.Any())
            {
                await _pgContext.Database.MigrateAsync(cancellationToken);
                if (settings.Verbose)
                    AnsiConsole.MarkupLine("[green]Postgres migrations were applied[/]");
            }

            if (scyllaPendingMigrations.Any())
            {
                await _scyllaContext.Database.MigrateAsync(cancellationToken);
                if (settings.Verbose)
                    AnsiConsole.MarkupLine("[green]Scylla migrations were applied[/]");
            }

            return settings.Continue ? CliExit.StartServer : CliExit.Success;
        }
    }
}
