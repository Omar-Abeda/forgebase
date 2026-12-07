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
}
