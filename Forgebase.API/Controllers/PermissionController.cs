using System.Security.Claims;
using Forgebase.API.Authorization;
using Forgebase.Application.Common.Exceptions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Forgebase.API.Controllers;

[ApiController]
[Authorize]
[Route("api/permissions")]
public class PermissionController : ControllerBase
{
    private readonly IPermissionService _permissionService;

    public PermissionController(IPermissionService permissionService)
    {
        _permissionService = permissionService;
    }

    [HttpGet]
    [Guard("Owner", PermissionNames.PermissionsRead)]
    public Task<IActionResult> List([FromQuery] int page = 1, [FromQuery] int pageSize = 20) =>
        ExecuteAsync(async (userId, sessionId) => Ok(await _permissionService.ListAsync(userId, sessionId, page, pageSize)));

    [HttpGet("users/{targetUserId:guid}")]
    [Guard("Owner", PermissionNames.PermissionsRead)]
    public Task<IActionResult> GetUserPermissions(Guid targetUserId) =>
        ExecuteAsync(async (userId, sessionId) => Ok(await _permissionService.GetUserPermissionsAsync(userId, sessionId, targetUserId)));

    [HttpPut("users/{targetUserId:guid}")]
    [Guard("Owner", PermissionNames.PermissionsAssign)]
    public Task<IActionResult> Assign(Guid targetUserId, [FromBody] AssignPermissionsDto request) => ExecuteAsync(async (userId, sessionId) =>
    {
        await _permissionService.AssignAsync(userId, sessionId, targetUserId, request);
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
