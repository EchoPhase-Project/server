// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace EchoPhase.Configuration.Extensions
{
    public static class ServiceExtensions
    {
        public static IServiceCollection AddConfigurations(this IServiceCollection services)
        {
            services.Configure<Database.DatabaseOptions>(options =>
            {
                // Redis env override
                string? valkeyHost = Environment.GetEnvironmentVariable("VALKEY_HOST");
                string? valkeyPort = Environment.GetEnvironmentVariable("VALKEY_PORT");
                string? valkeyPw = Environment.GetEnvironmentVariable("VALKEY_PASSWORD");
                string? valkeySsl = Environment.GetEnvironmentVariable("VALKEY_SSL");
                string? valkeyTimeout = Environment.GetEnvironmentVariable("VALKEY_TIMEOUT");

                if (!string.IsNullOrEmpty(valkeyHost) && !string.IsNullOrEmpty(valkeyPort))
                {
                    var parts = new List<string> { $"{valkeyHost}:{valkeyPort}" };

                    if (!string.IsNullOrWhiteSpace(valkeyPw))
                        parts.Add($"password={valkeyPw}");
                    if (bool.TryParse(valkeySsl, out bool sslRes))
                        parts.Add($"ssl={sslRes}");
                    if (int.TryParse(valkeyTimeout, out int timeoutRes))
                        parts.Add($"connectTimeout={timeoutRes}");

                    options.Redis.ConnectionString = string.Join(", ", parts);
                }

                // Postgres env override
                string? postgres = Database.Postgres.PostgresEnvironment.ConnectionString(Environment.GetEnvironmentVariable);
                if (postgres is not null)
                    options.Postgres.ConnectionString = postgres;

                // Scylla env override
                string? scyllaContact = Environment.GetEnvironmentVariable("SCYLLA_CONTACT_POINT");
                string? scyllaKeyspace = Environment.GetEnvironmentVariable("SCYLLA_KEYSPACE");
                string? scyllaUser = Environment.GetEnvironmentVariable("SCYLLA_USERNAME");
                string? scyllaPw = Environment.GetEnvironmentVariable("SCYLLA_PASSWORD");
                string? scyllaLocalDc = Environment.GetEnvironmentVariable("SCYLLA_LOCAL_DC");
                string? scyllaAutoCreate = Environment.GetEnvironmentVariable("SCYLLA_AUTO_CREATE_KEYSPACE");

                if (!string.IsNullOrWhiteSpace(scyllaContact))
                    options.Scylla.ContactPoint = scyllaContact;
                if (!string.IsNullOrWhiteSpace(scyllaKeyspace))
                    options.Scylla.Keyspace = scyllaKeyspace;
                if (!string.IsNullOrWhiteSpace(scyllaUser))
                    options.Scylla.Username = scyllaUser;
                if (!string.IsNullOrWhiteSpace(scyllaPw))
                    options.Scylla.Password = scyllaPw;
                if (!string.IsNullOrWhiteSpace(scyllaLocalDc))
                    options.Scylla.LocalDatacenter = scyllaLocalDc;
                if (bool.TryParse(scyllaAutoCreate, out bool autoCreate))
                    options.Scylla.AutoCreateKeyspace = autoCreate;
            });

            services.AddOptions<Database.DatabaseOptions>()
                .BindConfiguration(Database.DatabaseOptions.SectionName)
                .ValidateDataAnnotations()
                .ValidateOnStart();

            services.AddSingleton<IValidateOptions<Database.DatabaseOptions>, Database.DatabaseValidator>();

            // Object storage: optional; S3_* variables win over the files
            // (PostConfigure runs after the configuration is bound).
            services.AddOptions<Storage.S3.S3Options>()
                .BindConfiguration(Storage.S3.S3Options.SectionName)
                .PostConfigure(options => Storage.S3.S3Environment.Apply(options, Environment.GetEnvironmentVariable))
                .ValidateOnStart();

            services.AddSingleton<IValidateOptions<Storage.S3.S3Options>, Storage.S3.S3Validator>();

            services.AddOptions<Storage.Files.FilesOptions>()
                .BindConfiguration(Storage.Files.FilesOptions.SectionName)
                .ValidateOnStart();

            services.AddSingleton<IValidateOptions<Storage.Files.FilesOptions>, Storage.Files.FilesValidator>();

            services.AddOptions<Notifications.NotificationsOptions>()
                .BindConfiguration(Notifications.NotificationsOptions.SectionName)
                .ValidateOnStart();

            services.AddSingleton<IValidateOptions<Notifications.NotificationsOptions>, Notifications.NotificationsValidator>();

            services.AddOptions<Notes.NotesOptions>()
                .BindConfiguration(Notes.NotesOptions.SectionName)
                .ValidateOnStart();

            services.AddSingleton<IValidateOptions<Notes.NotesOptions>, Notes.NotesValidator>();

            services.AddOptions<Configuration.Authentication.AuthenticationOptions>()
                .BindConfiguration(Configuration.Authentication.AuthenticationOptions.SectionName)
                .ValidateDataAnnotations()
                .ValidateOnStart();

            services.AddSingleton<IValidateOptions<Configuration.Authentication.AuthenticationOptions>, Configuration.Authentication.AuthenticationValidator>();

            services.AddOptions<Configuration.Network.ForwardedHeadersSettings>()
                .BindConfiguration(Configuration.Network.ForwardedHeadersSettings.SectionName)
                .ValidateDataAnnotations()
                .ValidateOnStart();

            services.AddSingleton<IValidateOptions<Configuration.Network.ForwardedHeadersSettings>, Configuration.Network.ForwardedHeadersValidator>();

            services.AddOptions<Configuration.RateLimiting.RateLimitingSettings>()
                .BindConfiguration(Configuration.RateLimiting.RateLimitingSettings.SectionName)
                .ValidateDataAnnotations()
                .ValidateOnStart();

            services.AddSingleton<IValidateOptions<Configuration.RateLimiting.RateLimitingSettings>, Configuration.RateLimiting.RateLimitingValidator>();

            services.AddOptions<Configuration.Clients.ClientsOptions>()
                .BindConfiguration(Configuration.Clients.ClientsOptions.SectionName)
                .ValidateDataAnnotations()
                .ValidateOnStart();

            services.AddSingleton<IValidateOptions<Configuration.Clients.ClientsOptions>, Configuration.Clients.ClientsValidator>();

            services.AddOptions<Configuration.WebSocket.WebSocketOptions>()
                .BindConfiguration(Configuration.WebSocket.WebSocketOptions.SectionName)
                .ValidateDataAnnotations()
                .ValidateOnStart();

            services.AddSingleton<IValidateOptions<Configuration.WebSocket.WebSocketOptions>, Configuration.WebSocket.WebSocketValidator>();

            services.AddOptions<Configuration.Cryptography.CryptographyOptions>()
                .BindConfiguration(Configuration.Cryptography.CryptographyOptions.SectionName)
                .ValidateDataAnnotations()
                .ValidateOnStart();

            services.AddSingleton<IValidateOptions<Configuration.Cryptography.CryptographyOptions>, Configuration.Cryptography.CryptographyValidator>();

            services.AddOptions<Configuration.Argon2.Argon2Options>()
                .BindConfiguration(Configuration.Argon2.Argon2Options.SectionName)
                .ValidateDataAnnotations()
                .ValidateOnStart();

            services.AddSingleton<IValidateOptions<Configuration.Argon2.Argon2Options>, Configuration.Argon2.Argon2Validator>();

            services.AddOptions<Configuration.Runner.RunnerOptions>()
                .BindConfiguration(Configuration.Runner.RunnerOptions.SectionName)
                .ValidateDataAnnotations()
                .ValidateOnStart();

            services.AddSingleton<IValidateOptions<Configuration.Runner.RunnerOptions>, Configuration.Runner.RunnerValidator>();

            return services;
        }
    }
}
