// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

using EchoPhase.Server.Extensions;
using Microsoft.Extensions.Logging.Console;

namespace EchoPhase.Server
{
    public class Program
    {
        public static async Task<int> Main(string[] args)
        {
            var hostBuilder = CreateHostBuilder(args);
            var host = hostBuilder.Build();

            int result = await host.CheckArgsAsync(args);

            if (result >= 0)
                return result;

            try
            {
                await host.RunAsync();
                return 0;
            }
            // The exit code of every failure, cancellation included.
            // ast-grep-ignore: catch-all-swallows-cancellation
            catch (Exception)
            {
                return 1;
            }
        }

        public static IHostBuilder CreateHostBuilder(string[] args) =>
            Host.CreateDefaultBuilder(args)
                .ConfigureAppConfiguration((hostingContext, config) =>
                {
                    config.SetBasePath(Directory.GetCurrentDirectory());
                    config.AddJsonFile("Configurations/appsettings.json", optional: false, reloadOnChange: true);
                    config.AddJsonFile($"Configurations/appsettings.{hostingContext.HostingEnvironment.EnvironmentName}.json", optional: true, reloadOnChange: true);
                    config.AddJsonFile("Configurations/secrets.json", optional: true, reloadOnChange: true);
                    config.AddEnvironmentVariables();
                })
                .ConfigureWebHostDefaults(webBuilder =>
                {
                    webBuilder.UseStartup<Startup>();
                    webBuilder.UseSentry(ErrorReporting.Configure);
                })
                .ConfigureServices(services =>
                {
                    // Any argument is a CLI command (see CheckArgsAsync), whose
                    // stdout is its output (tables, --json): console logs go to
                    // stderr, and only warnings and errors.
                    if (args.Length > 0)
                    {
                        services.Configure<ConsoleLoggerOptions>(o => o.LogToStandardErrorThreshold = LogLevel.Trace);
                        services.Configure<LoggerFilterOptions>(o => o.AddFilter<ConsoleLoggerProvider>(null, LogLevel.Warning));
                    }
                })
                .UseSystemd()
                .UseConsoleLifetime(options =>
                {
                    options.SuppressStatusMessages = false;
                })
                .UseDefaultServiceProvider(options =>
                {
                    options.ValidateScopes = true;
                    options.ValidateOnBuild = true;
                });
    }
}
