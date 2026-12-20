// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

using EchoPhase.Configuration.Argon2;
using EchoPhase.DAL.Postgres;
using EchoPhase.DAL.Postgres.Models;
using EchoPhase.DAL.Postgres.Repositories;
using EchoPhase.Identity;
using EchoPhase.Security.Hashers;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace EchoPhase.Server.Tests
{
    /// <summary>
    /// Real Identity (users, roles, passwords, reset tokens) and the role
    /// service on an in-memory database, for the services built on them.
    /// </summary>
    public sealed class IdentityTestHost : IAsyncDisposable
    {
        public const string Password = "Old-passw0rd!";

        private readonly ServiceProvider _services;
        private readonly AsyncServiceScope _scope;

        public IdentityTestHost(Action<IServiceCollection>? configure = null)
        {
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddDbContext<PostgresContext>(o => o.UseInMemoryDatabase(Guid.NewGuid().ToString()));
            services.AddDataProtection();
            services.AddIdentityCore<User>()
                .AddRoles<UserRole>()
                .AddEntityFrameworkStores<PostgresContext>()
                .AddDefaultTokenProviders();
            services.AddSingleton(Options.Create(new Argon2Options()));
            services.AddSingleton<PasswordHashingGate>();
            services.AddScoped<UserRepository>();
            services.AddScoped<IRoleService, RoleService>();
            configure?.Invoke(services);
            _services = services.BuildServiceProvider();
            _scope = _services.CreateAsyncScope();
        }

        public UserManager<User> Users => Get<UserManager<User>>();

        public T Get<T>() where T : notnull => _scope.ServiceProvider.GetRequiredService<T>();

        /// <summary>A new user with <see cref="Password"/>, in the role when one is given.</summary>
        public async Task<User> UserAsync(string name, string? role = null)
        {
            var user = new User(name) { UserName = name };
            Assert.True((await Users.CreateAsync(user, Password)).Succeeded);
            if (role is not null)
            {
                var roles = Get<RoleManager<UserRole>>();
                if (!await roles.RoleExistsAsync(role))
                    await roles.CreateAsync(new UserRole { Name = role });
                await Users.AddToRoleAsync(user, role);
            }
            return user;
        }

        public async ValueTask DisposeAsync()
        {
            await _scope.DisposeAsync();
            await _services.DisposeAsync();
        }
    }
}
