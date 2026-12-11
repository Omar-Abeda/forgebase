using System.Security.Claims;
using Forgebase.API.Authorization;
using Forgebase.Application.Common.Exceptions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Forgebase.API.Controllers;

[ApiController]
[Authorize]
[Route("api/organizations/{organizationId:guid}/members")]
public class OrganizationMemberController : ControllerBase
{
    private readonly IOrganizationMemberService _members;
    public OrganizationMemberController(IOrganizationMemberService members) { _members = members; }

    [HttpGet]
    [Guard("Admin", PermissionNames.MembersRead)]
    public Task<IActionResult> List(Guid organizationId, int page = 1, int pageSize = 20) =>
        ExecuteAsync(async (actor, session) => Ok(await _members.ListAsync(actor, session, organizationId, page, pageSize)));

    [HttpPatch("{userId:guid}/role")]
    [Guard("Admin", PermissionNames.MembersRoleChange)]
    public Task<IActionResult> Role(Guid organizationId, Guid userId, AssignRolesDto request) => ExecuteAsync(async (actor, session) => {
        await _members.ChangeRoleAsync(actor, session, organizationId, userId, request);
        return NoContent();
    });

    [HttpPost("{userId:guid}/deactivate")]
    [Guard("Admin", PermissionNames.MembersDeactivate)]
    public Task<IActionResult> Deactivate(Guid organizationId, Guid userId) => Change(organizationId, userId, OrganizationMembershipStatusEnum.Suspended);

    [HttpPost("{userId:guid}/reactivate")]
    [Guard("Admin", PermissionNames.MembersReactivate)]
    public Task<IActionResult> Reactivate(Guid organizationId, Guid userId) => Change(organizationId, userId, OrganizationMembershipStatusEnum.Active);

    [HttpDelete("{userId:guid}")]
    [Guard("Admin", PermissionNames.MembersRemove)]
    public Task<IActionResult> Remove(Guid organizationId, Guid userId) => Change(organizationId, userId, OrganizationMembershipStatusEnum.Removed);

    private Task<IActionResult> Change(Guid organization, Guid user, OrganizationMembershipStatusEnum status) => ExecuteAsync(async (actor, session) => {
        await _members.ChangeStatusAsync(actor, session, organization, user, status);
        return NoContent();
    });

    private async Task<IActionResult> ExecuteAsync(Func<Guid, Guid, Task<IActionResult>> action)
    {
        Response.Headers["Cache-Control"] = "no-store";
        var userClaim = User.FindFirstValue("sub") ?? User.FindFirstValue(ClaimTypes.NameIdentifier);
        var sessionClaim = User.FindFirstValue("sid") ?? User.FindFirstValue(ClaimTypes.Sid);
        if (!Guid.TryParse(userClaim, out var userId) || !Guid.TryParse(sessionClaim, out var sessionId)) return Unauthorized();
        try { return await action(userId, sessionId); }
        catch (ForbiddenException) { return Forbid(); }
        catch (NotFoundException exception) { return NotFound(new { exception.Code, exception.Message }); }
        catch (BadRequestException exception) { return BadRequest(new { exception.Code, exception.Message }); }
    }
}
