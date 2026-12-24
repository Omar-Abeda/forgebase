using Forgebase.API.Authorization;
using System.Security.Claims;
using Forgebase.API.ErrorHandling;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Forgebase.API.Controllers;

[ApiController]
[Authorize]
[Route("api/organization-invitations")]
public class OrganizationInvitationController : ControllerBase
{
    private readonly IOrrganizationInvitationService _invitationService;

    public OrganizationInvitationController(IOrrganizationInvitationService invitationService)
    {
        _invitationService = invitationService;
    }

    [HttpGet("mine")]
    public async Task<IActionResult> Mine([FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        Response.Headers["Cache-Control"] = "no-store";
        var claim = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        if (!Guid.TryParse(claim, out var userId)) return Unauthorized();
        return Ok(await _invitationService.ListMineAsync(userId, page, pageSize, cancellationToken));
    }

    [HttpPost("mine/{invitationId:guid}/respond")]
    public async Task<IActionResult> Respond(Guid invitationId, [FromBody] RespondToInvitationDto request)
    {
        Response.Headers["Cache-Control"] = "no-store";
        var claim = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        if (!Guid.TryParse(claim, out var userId)) return Unauthorized();
        await _invitationService.RespondAsync(invitationId, userId, request.Decision);
        return NoContent();
    }

    [Guard("Admin", PermissionNames.InvitationsManage)]
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] Guid organizationId,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken cancellationToken = default)
    {
        Response.Headers["Cache-Control"] = "no-store";
        var claim = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        if (!Guid.TryParse(claim, out var userId)) return Unauthorized();
        if (organizationId == Guid.Empty) return BadRequest(ApiError.Create(HttpContext, "InvalidOrganization", "Choose a valid organization."));
        return Ok(await _invitationService.ListAsync(organizationId, userId, page, pageSize, cancellationToken));
    }

    [AllowAnonymous]
    [HttpPost("accept")]
    public async Task<IActionResult> Accept(
        [FromBody] AcceptOrganizationInvitationDto request)
    {
        Response.Headers["Cache-Control"] = "no-store";
        return Ok(await _invitationService.AcceptAsync(request));
    }

    [Guard("Admin", PermissionNames.InvitationsManage)]
    [HttpPost]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> CreateInvite([FromBody] InviteToOrgDto request)
    {
        var userIdClaim = User.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? User.FindFirstValue("sub");

        if (!Guid.TryParse(userIdClaim, out var userId))
        {
            return Unauthorized();
        }

        await _invitationService.CreateAndSendInvitationAsync(request, userId);
        return NoContent();
    }

    [Guard("Admin", PermissionNames.InvitationsManage)]
    [HttpPost("{invitationId:guid}/reinvite")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Reinvite(Guid invitationId)
    {
        var userIdClaim = User.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? User.FindFirstValue("sub");

        if (!Guid.TryParse(userIdClaim, out var userId))
            return Unauthorized();

        await _invitationService.ReinviteAsync(invitationId, userId);
        return NoContent();
    }
    [Guard("Admin", PermissionNames.InvitationsManage)]
    [HttpPost("{invitationId:guid}/cancel")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Cancel(Guid invitationId)
    {
        var userIdClaim = User.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? User.FindFirstValue("sub");

        if (!Guid.TryParse(userIdClaim, out var userId))
            return Unauthorized();

        await _invitationService.CancelAsync(invitationId, userId);
        return NoContent();
    }
}
