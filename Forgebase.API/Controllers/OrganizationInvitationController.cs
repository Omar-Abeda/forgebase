using Forgebase.API.Authorization;
using System.Security.Claims;
using Forgebase.Application.Common.Exceptions;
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
        try { return Ok(await _invitationService.ListMineAsync(userId, page, pageSize, cancellationToken)); }
        catch (BadRequestException exception) { return BadRequest(new { exception.Code, exception.Message }); }
    }

    [HttpPost("mine/{invitationId:guid}/respond")]
    public async Task<IActionResult> Respond(Guid invitationId, [FromBody] RespondToInvitationDto request)
    {
        Response.Headers["Cache-Control"] = "no-store";
        var claim = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        if (!Guid.TryParse(claim, out var userId)) return Unauthorized();
        try
        {
            await _invitationService.RespondAsync(invitationId, userId, request.Decision);
            return NoContent();
        }
        catch (BadRequestException exception) { return BadRequest(new { exception.Code, exception.Message }); }
    }

    [Guard("Owner", PermissionNames.InvitationsManage)]
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] Guid organizationId,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken cancellationToken = default)
    {
        Response.Headers["Cache-Control"] = "no-store";
        var claim = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        if (!Guid.TryParse(claim, out var userId)) return Unauthorized();
        if (organizationId == Guid.Empty) return BadRequest(new { message = "Choose a valid organization." });
        try
        {
            return Ok(await _invitationService.ListAsync(organizationId, userId, page, pageSize, cancellationToken));
        }
        catch (BadRequestException exception)
        {
            return BadRequest(new { exception.Code, exception.Message });
        }
    }

    [AllowAnonymous]
    [HttpPost("accept")]
    public async Task<IActionResult> Accept(
        [FromBody] AcceptOrganizationInvitationDto request)
    {
        Response.Headers["Cache-Control"] = "no-store";
        try
        {
            return Ok(await _invitationService.AcceptAsync(request));
        }
        catch (BadRequestException exception)
        {
            return BadRequest(new { exception.Code, exception.Message });
        }
    }

    [Guard("Owner", PermissionNames.InvitationsManage)]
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

        try
        {
            await _invitationService.CreateAndSendInvitationAsync(request, userId);
            return NoContent();
        }
        catch (BadRequestException exception)
        {
            return BadRequest(new { exception.Code, exception.Message });
        }
    }

    [Guard("Owner", PermissionNames.InvitationsManage)]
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

        try
        {
            await _invitationService.ReinviteAsync(invitationId, userId);
            return NoContent();
        }
        catch (BadRequestException exception)
        {
            return BadRequest(new { exception.Code, exception.Message });
        }
    }
    [Guard("Owner", PermissionNames.InvitationsManage)]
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

        try
        {
            await _invitationService.CancelAsync(invitationId, userId);
            return NoContent();
        }
        catch (BadRequestException exception)
        {
            return BadRequest(new { exception.Code, exception.Message });
        }
    }
}
