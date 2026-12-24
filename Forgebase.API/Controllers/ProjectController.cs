using System.Security.Claims;
using Forgebase.API.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Forgebase.API.Controllers;

// Project access is a per-project grant, not an organization permission, so everything except
// creation is authorized in ProjectService (session organization, active membership, Admin or grant).
[ApiController]
[Authorize]
[Route("api/organizations/{organizationId:guid}/projects")]
public class ProjectController : ControllerBase
{
    private readonly IProjectService _projects;
    public ProjectController(IProjectService projects) { _projects = projects; }

    [HttpPost]
    [Guard("Admin", PermissionNames.ProjectsCreate)]
    public Task<IActionResult> Create(Guid organizationId, CreateProjectDto request) => ExecuteAsync(async (actor, session) =>
        StatusCode(StatusCodes.Status201Created, await _projects.CreateAsync(actor, session, organizationId, request)));

    [HttpGet("candidates")]
    [Guard("Admin", PermissionNames.ProjectsCreate)]
    public Task<IActionResult> Candidates(Guid organizationId, string? search = null, int page = 1, int pageSize = 20) =>
        ExecuteAsync(async (actor, session) => Ok(await _projects.ListCandidatesAsync(actor, session, organizationId, search, page, pageSize)));

    [HttpGet]
    public Task<IActionResult> List(Guid organizationId, int page = 1, int pageSize = 20) =>
        ExecuteAsync(async (actor, session) => Ok(await _projects.ListAsync(actor, session, organizationId, page, pageSize)));

    [HttpPost("{projectId:guid}/issues")]
    public Task<IActionResult> CreateIssue(Guid organizationId, Guid projectId, CreateIssueDto request) => ExecuteAsync(async (actor, session) =>
        StatusCode(StatusCodes.Status201Created, await _projects.CreateIssueAsync(actor, session, organizationId, projectId, request)));

    [HttpPut("{projectId:guid}/issues/{issueId:guid}/status")]
    public Task<IActionResult> ChangeIssueStatus(Guid organizationId, Guid projectId, Guid issueId, ChangeIssueStatusDto request) =>
        ExecuteAsync(async (actor, session) =>
            Ok(await _projects.ChangeIssueStatusAsync(actor, session, organizationId, projectId, issueId, request.Status!.Value)));

    [HttpGet("{projectId:guid}/issues")]
    public Task<IActionResult> ListIssues(Guid organizationId, Guid projectId, int page = 1, int pageSize = 20) =>
        ExecuteAsync(async (actor, session) => Ok(await _projects.ListIssuesAsync(actor, session, organizationId, projectId, page, pageSize)));

    private async Task<IActionResult> ExecuteAsync(Func<Guid, Guid, Task<IActionResult>> action)
    {
        Response.Headers["Cache-Control"] = "no-store";
        var userClaim = User.FindFirstValue("sub") ?? User.FindFirstValue(ClaimTypes.NameIdentifier);
        var sessionClaim = User.FindFirstValue("sid") ?? User.FindFirstValue(ClaimTypes.Sid);
        if (!Guid.TryParse(userClaim, out var userId) || !Guid.TryParse(sessionClaim, out var sessionId)) return Unauthorized();
        return await action(userId, sessionId);
    }
}
