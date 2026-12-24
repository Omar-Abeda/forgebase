using System.Security.Claims;
using Forgebase.API.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Forgebase.API.Controllers;

// Team leads act without an organization permission, so roster endpoints are authorized in
// TeamService (current session organization, active membership, Admin/permission or current lead).
[ApiController]
[Authorize]
[Route("api/organizations/{organizationId:guid}/teams")]
public class TeamController : ControllerBase
{
    private readonly ITeamService _teams;
    public TeamController(ITeamService teams) { _teams = teams; }

    [HttpPost]
    [Guard("Admin", PermissionNames.TeamsCreate)]
    public Task<IActionResult> Create(Guid organizationId, CreateTeamDto request) => ExecuteAsync(async (actor, session) =>
    {
        var team = await _teams.CreateAsync(actor, session, organizationId, request);
        return CreatedAtAction(nameof(Get), new { organizationId, teamId = team.Id }, team);
    });

    [HttpGet]
    public Task<IActionResult> List(Guid organizationId, int page = 1, int pageSize = 20) =>
        ExecuteAsync(async (actor, session) => Ok(await _teams.ListAsync(actor, session, organizationId, page, pageSize)));

    [HttpGet("{teamId:guid}")]
    public Task<IActionResult> Get(Guid organizationId, Guid teamId) =>
        ExecuteAsync(async (actor, session) => Ok(await _teams.GetAsync(actor, session, organizationId, teamId)));

    [HttpGet("candidates")]
    public Task<IActionResult> CreationCandidates(Guid organizationId, string? search = null, int page = 1, int pageSize = 20) =>
        ExecuteAsync(async (actor, session) => Ok(await _teams.ListCandidatesAsync(actor, session, organizationId, null, search, page, pageSize)));

    [HttpGet("{teamId:guid}/candidates")]
    public Task<IActionResult> Candidates(Guid organizationId, Guid teamId, string? search = null, int page = 1, int pageSize = 20) =>
        ExecuteAsync(async (actor, session) => Ok(await _teams.ListCandidatesAsync(actor, session, organizationId, teamId, search, page, pageSize)));

    [HttpPost("{teamId:guid}/members")]
    public Task<IActionResult> AddMembers(Guid organizationId, Guid teamId, AddTeamMembersDto request) =>
        ExecuteAsync(async (actor, session) => Ok(await _teams.AddMembersAsync(actor, session, organizationId, teamId, request)));

    // Removing the sole lead requires replacementLeadUserId in the same request.
    [HttpDelete("{teamId:guid}/members/{userId:guid}")]
    public Task<IActionResult> RemoveMember(Guid organizationId, Guid teamId, Guid userId, [FromQuery] Guid? replacementLeadUserId) =>
        ExecuteAsync(async (actor, session) =>
            Ok(await _teams.RemoveMemberAsync(actor, session, organizationId, teamId, userId, replacementLeadUserId)));

    [HttpPut("{teamId:guid}/members/{userId:guid}/lead")]
    public Task<IActionResult> SetLead(Guid organizationId, Guid teamId, Guid userId, SetTeamLeadDto request) =>
        ExecuteAsync(async (actor, session) => Ok(await _teams.SetLeadAsync(actor, session, organizationId, teamId, userId, request.IsLead)));

    private async Task<IActionResult> ExecuteAsync(Func<Guid, Guid, Task<IActionResult>> action)
    {
        Response.Headers["Cache-Control"] = "no-store";
        var userClaim = User.FindFirstValue("sub") ?? User.FindFirstValue(ClaimTypes.NameIdentifier);
        var sessionClaim = User.FindFirstValue("sid") ?? User.FindFirstValue(ClaimTypes.Sid);
        if (!Guid.TryParse(userClaim, out var userId) || !Guid.TryParse(sessionClaim, out var sessionId)) return Unauthorized();
        // Roster changes run Serializable so the sole-lead and active-member rules hold under concurrency;
        // a transaction that loses a race becomes a 409 ConcurrentUpdate in ApiExceptionHandler.
        return await action(userId, sessionId);
    }
}
