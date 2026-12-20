// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

using EchoPhase.Identity;
using EchoPhase.Security.BitMasks.Constants;

namespace EchoPhase.Server.Tests
{
    /// <summary>The server always keeps an admin: the only one keeps the role.</summary>
    public sealed class RoleServiceTests : IAsyncDisposable
    {
        private readonly IdentityTestHost _host = new();

        public ValueTask DisposeAsync() => _host.DisposeAsync();

        [Fact]
        public async Task RemovingAdmin_FromTheOnlyAdmin_IsRefused()
        {
            var root = await _host.UserAsync("root", Roles.Admin);

            var refused = await _host.Get<IRoleService>().RemoveFromRoleAsync(root, Roles.Admin);

            Assert.Equal(RoleErrors.LastAdmin, refused.Error.Code);
            Assert.True(await _host.Users.IsInRoleAsync(root, Roles.Admin));
        }

        [Fact]
        public async Task RemovingAdmin_WhenAnotherAdminStays_IsAllowed()
        {
            var root = await _host.UserAsync("root", Roles.Admin);
            await _host.UserAsync("second", Roles.Admin);

            (await _host.Get<IRoleService>().RemoveFromRoleAsync(root, Roles.Admin)).Ok();

            Assert.False(await _host.Users.IsInRoleAsync(root, Roles.Admin));
        }
    }
}
