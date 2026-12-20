// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

using EchoPhase.DAL.Postgres.Models;
using EchoPhase.DAL.Postgres.Repositories;
using EchoPhase.Identity;
using EchoPhase.Security.Antiforgery.Attributes;
using EchoPhase.Security.Authentication.Extensions;
using EchoPhase.Security.Authorization.Attributes;
using EchoPhase.Security.BitMasks;
using EchoPhase.Security.BitMasks.Constants;
using EchoPhase.Server.Controllers.Api.v1.Common;
using EchoPhase.Server.Controllers.Api.v1.Users;
using EchoPhase.Types.Result;
using Microsoft.AspNetCore.Mvc;

namespace EchoPhase.Server.Controllers.Api.v1.Roles
{
    [Route("api/v1/roles")]
    public class RolesController : ApiControllerBase
    {
        private readonly IRoleService _roleService;
        private readonly UserRepository _userRepository;

        public RolesController(
            IRoleService roleService,
            UserRepository userRepository)
        {
            _roleService = roleService;
            _userRepository = userRepository;
        }

        // Identity's role API takes the entity, so only the actions that need
        // it load the user; authentication has already checked it exists.
        private Task<User?> FindUserAsync(Guid id, CancellationToken ct)
            => _userRepository.Query().WithIds(id).FirstOrDefaultAsync(ct);

        private Task<User?> FindUserAsync(string username, CancellationToken ct)
            => _userRepository.Query().WithUserNames(username).FirstOrDefaultAsync(ct);

        /// <summary>
        /// Returns all roles assigned to the currently authenticated user.
        /// </summary>
        [HttpGet("me")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        public async Task<ActionResult<IReadOnlyList<string>>> GetMyRoles(CancellationToken ct = default)
        {
            var user = await FindUserAsync(User.GetUserId(), ct);
            if (user is null)
                return Unauthorized();

            return (await _roleService.GetRolesAsync(user)).ToList();
        }

        /// <summary>
        /// The fixed set of roles and the permissions each adds on top of the
        /// ones every user has.
        /// </summary>
        [HttpGet]
        [ProducesResponseType<RolePermissionsResponse>(StatusCodes.Status200OK)]
        public IActionResult GetRoles()
            => Ok(new RolePermissionsResponse(RolePermissions.Everyone, RolePermissions.ByRole));

        /// <summary>
        /// Returns all roles assigned to the specified user. Requires roles:read.
        /// </summary>
        [HttpGet("users/{username}")]
        [RequirePermission(Resources.Roles, Permissions.Read)]
        [ProducesResponseType<UserRolesResponse>(StatusCodes.Status200OK)]
        [ProducesResponseType<ErrorBody>(StatusCodes.Status404NotFound)]
        public async Task<IActionResult> GetUserRoles([FromRoute] string username, CancellationToken ct = default)
        {
            var targetUser = await FindUserAsync(username, ct);
            if (targetUser is null)
                return Error(ErrorCodes.NotFound, $"User '{username}' not found.", StatusCodes.Status404NotFound);

            var roles = await _roleService.GetRolesAsync(targetUser);
            return Ok(new UserRolesResponse(username, roles.ToList()));
        }

        /// <summary>
        /// Returns all users belonging to the specified role. Requires roles:read.
        /// </summary>
        [HttpGet("{roleName}/users")]
        [RequirePermission(Resources.Roles, Permissions.Read)]
        [ProducesResponseType<UserSummaryResponse[]>(StatusCodes.Status200OK)]
        public async Task<IActionResult> GetUsersInRole([FromRoute] string roleName)
        {
            var users = await _roleService.GetUsersInRoleAsync(roleName);
            return Ok(users.Select(UserSummaryResponse.From).ToList());
        }

        /// <summary>Gives the user one role; already having it is not an error.</summary>
        [HttpPut("{roleName}/users/{username}")]
        [ValidateAntiForgery]
        [RequirePermission(Resources.Roles, Permissions.Assign)]
        [ProducesResponseType(StatusCodes.Status204NoContent)]
        [ProducesResponseType<ErrorBody>(StatusCodes.Status404NotFound)]
        [ProducesResponseType<ErrorBody>(StatusCodes.Status400BadRequest)]
        public async Task<IActionResult> AssignRole(
            [FromRoute] string roleName,
            [FromRoute] string username,
            CancellationToken ct = default)
        {
            var targetUser = await FindUserAsync(username, ct);
            if (targetUser is null)
                return Error(ErrorCodes.NotFound, $"User '{username}' not found.", StatusCodes.Status404NotFound);

            var result = await _roleService.AddToRolesAsync(targetUser, roleName);
            return result.Successful ? NoContent() : Failure(result.Error);
        }

        /// <summary>Takes one role away from the user.</summary>
        [HttpDelete("{roleName}/users/{username}")]
        [ValidateAntiForgery]
        [RequirePermission(Resources.Roles, Permissions.Assign)]
        [ProducesResponseType(StatusCodes.Status204NoContent)]
        [ProducesResponseType<ErrorBody>(StatusCodes.Status404NotFound)]
        [ProducesResponseType<ErrorBody>(StatusCodes.Status409Conflict)]
        [ProducesResponseType<ErrorBody>(StatusCodes.Status400BadRequest)]
        public async Task<IActionResult> RevokeRole(
            [FromRoute] string roleName,
            [FromRoute] string username,
            CancellationToken ct = default)
        {
            var targetUser = await FindUserAsync(username, ct);
            if (targetUser is null)
                return Error(ErrorCodes.NotFound, $"User '{username}' not found.", StatusCodes.Status404NotFound);

            var result = await _roleService.RemoveFromRolesAsync(targetUser, new[] { roleName });
            return result.Successful ? NoContent() : Failure(result.Error);
        }
    }

    /// <summary>What each role grants, and what everyone has.</summary>
    /// <param name="Everyone">The permissions of every signed-in user, by resource.</param>
    /// <param name="Roles">Each role's permissions, by resource.</param>
    public sealed record RolePermissionsResponse(
        IReadOnlyDictionary<string, string[]> Everyone,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, string[]>> Roles);

    /// <summary>The roles of one user.</summary>
    /// <param name="Username">The user name that was asked for.</param>
    /// <param name="Roles">The user's roles.</param>
    public sealed record UserRolesResponse(string Username, IReadOnlyList<string> Roles);
}
