// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

using EchoPhase.DAL.Abstractions.Repository;
using EchoPhase.DAL.Postgres.Models;
using EchoPhase.Security.Authentication.Accounts;
using EchoPhase.Security.Authentication.Jwt.Providers;
using EchoPhase.Security.BitMasks.Constants;
using EchoPhase.Types.Result;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EchoPhase.Server.Tests
{
    /// <summary>
    /// What an administrator does to an account (the CLI's `user` commands):
    /// real Identity on an in-memory database; the sessions recorded.
    /// </summary>
    public sealed class AccountAdminServiceTests : IAsyncDisposable
    {
        private readonly RecordingSessions _sessions = new();
        private readonly IdentityTestHost _host;
        private readonly UserManager<User> _users;
        private readonly IAccountAdminService _admin;

        public AccountAdminServiceTests()
        {
            _host = new IdentityTestHost(services => services
                .AddSingleton<ISessionProvider>(_sessions)
                .AddScoped<IAccountAdminService, AccountAdminService>());
            _users = _host.Users;
            _admin = _host.Get<IAccountAdminService>();
        }

        public ValueTask DisposeAsync() => _host.DisposeAsync();

        private static CancellationToken Ct => TestContext.Current.CancellationToken;

        private Task<User> UserAsync(string name, string? role = null) => _host.UserAsync(name, role);

        [Fact]
        public async Task Lock_LocksUntilTheEnd_AndEndsTheSessionsAndTokens()
        {
            var user = await UserAsync("anna");
            string? stamp = user.SecurityStamp;
            var until = DateTimeOffset.UtcNow.AddDays(1);

            (await _admin.LockAsync(user, until, Ct)).Ok();

            Assert.True(await _users.IsLockedOutAsync(user));
            Assert.Equal(until, user.LockoutEnd);
            Assert.Equal([user.Id], _sessions.EndedFor);
            Assert.NotEqual(stamp, user.SecurityStamp);
        }

        [Fact]
        public async Task Unlock_LiftsTheLockout_AndForgetsTheFailures()
        {
            var user = await UserAsync("anna");
            await _admin.LockAsync(user, DateTimeOffset.MaxValue, Ct);
            await _users.AccessFailedAsync(user);

            (await _admin.UnlockAsync(user, Ct)).Ok();

            Assert.False(await _users.IsLockedOutAsync(user));
            Assert.Equal(0, user.AccessFailedCount);
        }

        [Fact]
        public async Task EndAllSessions_EndsThemAndTheTokens()
        {
            var user = await UserAsync("anna");
            string? stamp = user.SecurityStamp;

            (await _admin.EndAllSessionsAsync(user, Ct)).Ok();

            Assert.Equal([user.Id], _sessions.EndedFor);
            Assert.NotEqual(stamp, user.SecurityStamp);
        }

        [Fact]
        public async Task SetPassword_ReplacesIt_AndEndsTheSessionsAndTokens()
        {
            var user = await UserAsync("anna");
            string? stamp = user.SecurityStamp;

            (await _admin.SetPasswordAsync(user, "New-passw0rd!", Ct)).Ok();

            Assert.True(await _users.CheckPasswordAsync(user, "New-passw0rd!"));
            Assert.False(await _users.CheckPasswordAsync(user, IdentityTestHost.Password));
            Assert.Equal([user.Id], _sessions.EndedFor);
            Assert.NotEqual(stamp, user.SecurityStamp);
        }

        [Fact]
        public async Task SetPassword_Cancelled_LeavesTheOldPassword()
        {
            var user = await UserAsync("anna");

            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => _admin.SetPasswordAsync(user, "New-passw0rd!", new CancellationToken(canceled: true)));

            Assert.True(await _users.CheckPasswordAsync(user, IdentityTestHost.Password));
        }

        [Fact]
        public async Task SetPassword_ThatTheRulesRefuse_KeepsTheOldOne()
        {
            var user = await UserAsync("anna");

            var result = await _admin.SetPasswordAsync(user, "short", Ct);

            Assert.Equal(AccountErrors.Invalid, result.Error.Code);
            Assert.True(await _users.CheckPasswordAsync(user, IdentityTestHost.Password));
            Assert.Empty(_sessions.EndedFor);
        }

        [Fact]
        public async Task Delete_RefusesTheOnlyAdmin_AndEndsNoSession()
        {
            var root = await UserAsync("root", Roles.Admin);

            var refused = await _admin.DeleteAsync(root, Ct);

            Assert.Equal(AccountErrors.LastAdmin, refused.Error.Code);
            Assert.NotNull(await _users.FindByIdAsync(root.Id.ToString()));
            Assert.Empty(_sessions.EndedFor);
        }

        [Fact]
        public async Task Delete_EndsTheSessions_AndDeletesTheUser()
        {
            await UserAsync("root", Roles.Admin);
            var anna = await UserAsync("anna");

            (await _admin.DeleteAsync(anna, Ct)).Ok();

            Assert.Null(await _users.FindByIdAsync(anna.Id.ToString()));
            Assert.Equal([anna.Id], _sessions.EndedFor);
        }

        [Fact]
        public async Task Delete_TakesAnAdmin_WhenAnotherAdminStays()
        {
            var root = await UserAsync("root", Roles.Admin);
            await UserAsync("second", Roles.Admin);

            (await _admin.DeleteAsync(root, Ct)).Ok();

            Assert.Null(await _users.FindByIdAsync(root.Id.ToString()));
        }

        /// <summary>Records whose sessions were all ended; nothing else is used here.</summary>
        private sealed class RecordingSessions : ISessionProvider
        {
            public List<Guid> EndedFor { get; } = [];

            public Task RevokeAllAsync(Guid userId, CancellationToken ct = default)
            {
                EndedFor.Add(userId);
                return Task.CompletedTask;
            }

            public Task<TokenInitial> CreateAsync(User user, string deviceId, CancellationToken ct = default) => throw new NotSupportedException();
            public Task<IServiceResult<TokenPair>> RefreshAsync(string refreshToken, CancellationToken ct = default) => throw new NotSupportedException();
            public Task RevokeAsync(Guid userId, Guid sessionId, CancellationToken ct = default) => throw new NotSupportedException();
            public Task RevokeByTokenAsync(Guid userId, string refreshToken, CancellationToken ct = default) => throw new NotSupportedException();
            public Task RevokeOthersAsync(Guid userId, string? keepRefreshToken, CancellationToken ct = default) => throw new NotSupportedException();
            public Task<CursorPage<Session>> GetSessionsAsync(Guid userId, CursorOptions? cursor = null, CancellationToken ct = default) => throw new NotSupportedException();
        }
    }
}
