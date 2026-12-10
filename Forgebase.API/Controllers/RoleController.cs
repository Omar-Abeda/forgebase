using System.Security.Claims;
using Forgebase.API.Authorization;
using Forgebase.Application.Common.Exceptions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Forgebase.API.Controllers;

[ApiController]
[Authorize]
[Route("api/roles")]
public class RoleController : ControllerBase
{
    private readonly IRoleService _roleService;

    public RoleController(IRoleService roleService)
    {
        _roleService = roleService;
    }

    [HttpGet("members")]
    [Guard("Admin", PermissionNames.MembersRead)]
    public Task<IActionResult> Members([FromQuery] int page = 1, [FromQuery] int pageSize = 20) =>
        ExecuteAsync(async (userId, sessionId) => Ok(await _roleService.ListMembersAsync(userId, sessionId, page, pageSize)));

    [HttpGet]
    [Guard("Admin", PermissionNames.RolesRead)]
    public Task<IActionResult> List([FromQuery] int page = 1, [FromQuery] int pageSize = 20) =>
        ExecuteAsync(async (userId, sessionId) => Ok(await _roleService.ListAsync(userId, sessionId, page, pageSize)));

    [HttpGet("{roleId:guid}")]
    [Guard("Admin", PermissionNames.RolesRead)]
    public Task<IActionResult> Get(Guid roleId) =>
        ExecuteAsync(async (userId, sessionId) => Ok(await _roleService.GetAsync(userId, sessionId, roleId)));

    [HttpPost]
    [Guard("Admin", PermissionNames.RolesManage)]
    public Task<IActionResult> Create([FromBody] SaveRoleDto request) => ExecuteAsync(async (userId, sessionId) =>
    {
        var role = await _roleService.CreateAsync(userId, sessionId, request);
        return CreatedAtAction(nameof(Get), new { roleId = role.Id }, role);
    });

    [HttpPut("{roleId:guid}")]
    [Guard("Admin", PermissionNames.RolesManage)]
    public Task<IActionResult> Update(Guid roleId, [FromBody] SaveRoleDto request) =>
        ExecuteAsync(async (userId, sessionId) => Ok(await _roleService.UpdateAsync(userId, sessionId, roleId, request)));

    [HttpDelete("{roleId:guid}")]
    [Guard("Admin", PermissionNames.RolesManage)]
    public Task<IActionResult> Delete(Guid roleId) => ExecuteAsync(async (userId, sessionId) =>
    {
        await _roleService.DeleteAsync(userId, sessionId, roleId);
        return NoContent();
    });

    [HttpGet("users/{targetUserId:guid}")]
    [Guard("Admin", PermissionNames.RolesRead)]
    public Task<IActionResult> GetUserRoles(Guid targetUserId) =>
        ExecuteAsync(async (userId, sessionId) => Ok(await _roleService.GetUserRolesAsync(userId, sessionId, targetUserId)));

    [HttpPut("users/{targetUserId:guid}")]
    [Guard("Admin", PermissionNames.RolesAssign)]
    public Task<IActionResult> Assign(Guid targetUserId, [FromBody] AssignRolesDto request) => ExecuteAsync(async (userId, sessionId) =>
    {
        await _roleService.AssignAsync(userId, sessionId, targetUserId, request);
        return NoContent();
    });

    [HttpPost("users/{targetUserId:guid}/promote-admin")]
    [Guard("Admin")]
    public Task<IActionResult> PromoteAdmin(Guid targetUserId) => ExecuteAsync(async (userId, sessionId) =>
    {
        await _roleService.PromoteAdminAsync(userId, sessionId, targetUserId);
        return NoContent();
    });

    [HttpPost("users/{targetUserId:guid}/demote-admin")]
    [Guard("Admin")]
    public Task<IActionResult> DemoteAdmin(Guid targetUserId) => ExecuteAsync(async (userId, sessionId) =>
    {
        await _roleService.DemoteAdminAsync(userId, sessionId, targetUserId);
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
