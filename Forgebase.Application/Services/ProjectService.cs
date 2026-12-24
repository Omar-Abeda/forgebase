using System.Data;
using System.Text.RegularExpressions;
using Forgebase.Application.Common.Errors;
using Forgebase.Application.Common.Exceptions;
using Forgebase.Application.Common.Interfaces;
using Forgebase.Application.Common.Queries;
using Forgebase.Domain.Entities;

// Admins see and work in every project. Everyone else needs a current project grant
// (MembershipScopedGrant, Scope = Project), which ends when their membership is deactivated or removed.
// Issues can only be assigned to active members with access; existing assignments are kept as history.
public class ProjectService : IProjectService
{
    private const int MaxBatch = 100;
    private static readonly Regex KeyPattern = new("^[A-Z][A-Z0-9]{1,9}$", RegexOptions.CultureInvariant);

    private readonly IAccessGuardService _access;
    private readonly IProjectRepository _projects;
    private readonly IIssueRepository _issues;
    private readonly IOrganizationMembershipRepository _members;
    private readonly IUnitOfWork _unitOfWork;

    public ProjectService(IAccessGuardService access, IProjectRepository projects, IIssueRepository issues,
        IOrganizationMembershipRepository members, IUnitOfWork unitOfWork)
    {
        _access = access;
        _projects = projects;
        _issues = issues;
        _members = members;
        _unitOfWork = unitOfWork;
    }

    public async Task<ProjectDto> CreateAsync(Guid actor, Guid session, Guid organization, CreateProjectDto request)
    {
        if (await _access.RequireAccessAsync(actor, session, "Admin", PermissionNames.ProjectsCreate) != organization)
            throw new ForbiddenException();
        var name = request.Name?.Trim() ?? string.Empty;
        if (name.Length is 0 or > 100)
            throw new BadRequestException(ProjectErrorCodes.InvalidName, "Project name must be between 1 and 100 characters.");
        var key = request.Key?.Trim().ToUpperInvariant() ?? string.Empty;
        if (!KeyPattern.IsMatch(key))
            throw new BadRequestException(ProjectErrorCodes.InvalidKey,
                "Project key must be 2 to 10 letters or digits and start with a letter.");
        var description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();
        // The creator always has access to the project they create.
        var userIds = (request.MemberUserIds ?? []).Append(actor).Distinct().ToArray();
        if (userIds.Length > MaxBatch)
            throw new BadRequestException(ProjectErrorCodes.InvalidMembers, $"At most {MaxBatch} members can be added at once.");

        var project = await InTransactionAsync(async () =>
        {
            var active = await _members.GetActiveMemberIdsAsync(organization, userIds);
            if (userIds.Any(id => !active.Contains(id)))
                throw new BadRequestException(ProjectErrorCodes.InvalidMembers,
                    "Every project member must be an active member of this organization.");

            var project = new Project
            {
                Id = Guid.NewGuid(), OrganizationId = organization, Name = name, NormalizedName = name.ToUpperInvariant(),
                Key = key, Description = description, CreatedById = actor
            };
            await _projects.CreateAsync(project, userIds.Select(id => new MembershipScopedGrant
            {
                OrganizationId = organization, UserId = id, ResourceId = project.Id, Scope = MembershipGrantScope.Project
            }));
            return project;
        });
        return ToDto(project, userIds.Length);
    }

    public async Task<PageResult<ProjectPersonDto>> ListCandidatesAsync(Guid actor, Guid session, Guid organization,
        string? search, int page, int pageSize)
    {
        if (await _access.RequireAccessAsync(actor, session, "Admin", PermissionNames.ProjectsCreate) != organization)
            throw new ForbiddenException();
        var result = await _members.ListActiveAsync(organization, null, search, page, pageSize);
        return new PageResult<ProjectPersonDto>
        {
            Page = result.Page, PageSize = result.PageSize, TotalCount = result.TotalCount,
            Data = result.Data.Select(m => Person(m.OrgUser)).ToArray()
        };
    }

    public async Task<PageResult<ProjectDto>> ListAsync(Guid actor, Guid session, Guid organization, int page, int pageSize)
    {
        await RequireOrganizationAsync(actor, session, organization);
        var isAdmin = await _access.HasRoleOrPermissionAsync(organization, actor, "Admin", null);
        var result = await _projects.ListAsync(organization, isAdmin ? null : actor, page, pageSize);
        var counts = await _projects.CountMembersAsync(result.Data.Select(p => p.Id).ToArray());
        return new PageResult<ProjectDto>
        {
            Page = result.Page, PageSize = result.PageSize, TotalCount = result.TotalCount,
            Data = result.Data.Select(p => ToDto(p, counts.GetValueOrDefault(p.Id))).ToArray()
        };
    }

    public async Task<IssueDto> CreateIssueAsync(Guid actor, Guid session, Guid organization, Guid projectId, CreateIssueDto request)
    {
        await RequireOrganizationAsync(actor, session, organization);
        var title = request.Title?.Trim() ?? string.Empty;
        if (title.Length is 0 or > 200)
            throw new BadRequestException(ProjectErrorCodes.InvalidTitle, "Issue title must be between 1 and 200 characters.");
        var description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();

        var project = await RequireProjectAsync(organization, projectId, actor);
        // Claimed in a short transaction of its own: concurrent issues in one project queue on the counter
        // instead of failing each other's serializable transaction. A failed create leaves a gap.
        var number = await InTransactionAsync(() => _projects.ReserveIssueNumberAsync(project.Id), IsolationLevel.ReadCommitted);

        var issue = await InTransactionAsync(async () =>
        {
            await RequireProjectAsync(organization, projectId, actor);
            if (request.AssigneeUserId is Guid assignee && !await CanBeAssignedAsync(organization, project.Id, assignee))
                // Same response for other-organization, inactive, removed and unknown users.
                throw new BadRequestException(ProjectErrorCodes.InvalidAssignee,
                    "Issues can only be assigned to active members with access to this project.");

            var issue = new Issue
            {
                Id = Guid.NewGuid(), OrganizationId = organization, ProjectId = project.Id, Number = number,
                Title = title, Description = description, ReporterId = actor, AssigneeId = request.AssigneeUserId
            };
            await _issues.AddAsync(issue);
            return issue;
        });
        return ToDto(await _issues.GetWithPeopleAsync(issue.Id), project);
    }

    public async Task<IssueDto> ChangeIssueStatusAsync(Guid actor, Guid session, Guid organization, Guid projectId, Guid issueId,
        IssueStatus status)
    {
        await RequireOrganizationAsync(actor, session, organization);
        if (!Enum.IsDefined(status))
            throw new BadRequestException(ProjectErrorCodes.InvalidStatus, "Status must be Open, InProgress or Done.");
        var project = await RequireProjectAsync(organization, projectId, actor);

        var issue = await InTransactionAsync(async () =>
        {
            // Re-checked with the write, as for new issues, so a concurrent deactivation wins.
            await RequireProjectAsync(organization, projectId, actor);
            var issue = await _issues.GetInProjectAsync(project.Id, issueId)
                ?? throw new NotFoundException(ProjectErrorCodes.IssueNotFound, "Issue not found.");
            if (issue.Status != status)
            {
                issue.Status = status;
                issue.UpdatedAt = DateTime.UtcNow;
                await _issues.UpdateAsync(issue);
            }
            return issue;
        });
        return ToDto(await _issues.GetWithPeopleAsync(issue.Id), project);
    }

    public async Task<PageResult<IssueDto>> ListIssuesAsync(Guid actor, Guid session, Guid organization, Guid projectId, int page, int pageSize)
    {
        await RequireOrganizationAsync(actor, session, organization);
        var project = await RequireProjectAsync(organization, projectId, actor);
        var result = await _issues.ListAsync(project.Id, page, pageSize);
        return new PageResult<IssueDto>
        {
            Page = result.Page, PageSize = result.PageSize, TotalCount = result.TotalCount,
            Data = result.Data.Select(issue => ToDto(issue, project)).ToArray()
        };
    }

    private async Task RequireOrganizationAsync(Guid actor, Guid session, Guid organization)
    {
        // Validates the session, the current active membership and that the route matches the session organization.
        if (await _access.RequireMembershipAsync(actor, session) != organization) throw new ForbiddenException();
    }

    private async Task<Project> RequireProjectAsync(Guid organization, Guid projectId, Guid actor)
    {
        var project = await _projects.GetInOrganizationAsync(organization, projectId);
        if (project is null || !await HasProjectAccessAsync(organization, project.Id, actor))
            // Do not disclose projects the caller cannot see.
            throw new NotFoundException(ProjectErrorCodes.ProjectNotFound, "Project not found.");
        return project;
    }

    private async Task<bool> HasProjectAccessAsync(Guid organization, Guid projectId, Guid user) =>
        await _access.HasRoleOrPermissionAsync(organization, user, "Admin", null)
        || (await _projects.GetUsersWithAccessAsync(organization, projectId, [user])).Contains(user);

    private async Task<bool> CanBeAssignedAsync(Guid organization, Guid projectId, Guid user) =>
        (await _members.GetActiveMemberIdsAsync(organization, [user])).Contains(user)
        && await HasProjectAccessAsync(organization, projectId, user);

    // Serializable by default: it keeps the active-membership and grant checks consistent with the
    // write, including against a concurrent deactivation, which revokes grants in its own transaction.
    private async Task<T> InTransactionAsync<T>(Func<Task<T>> work, IsolationLevel isolation = IsolationLevel.Serializable)
    {
        await _unitOfWork.BeginTransactionAsync(isolation);
        try
        {
            var result = await work();
            await _unitOfWork.CommitAsync();
            return result;
        }
        catch
        {
            await _unitOfWork.RollbackAsync();
            throw;
        }
    }

    private static ProjectDto ToDto(Project project, int memberCount) =>
        new(project.Id, project.Name, project.Key, project.Description, project.CreatedAt, memberCount);

    private static IssueDto ToDto(Issue issue, Project project) =>
        new(issue.Id, issue.Number, $"{project.Key}-{issue.Number}", issue.Title, issue.Description, issue.Status,
            Person(issue.Reporter), issue.Assignee is null ? null : Person(issue.Assignee), issue.CreatedAt);

    private static ProjectPersonDto Person(User user) => new(user.Id, user.FirstName, user.LastName, user.Email);
}
