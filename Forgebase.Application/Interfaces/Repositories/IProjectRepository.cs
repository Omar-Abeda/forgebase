using Forgebase.Application.Common.Queries;
using Forgebase.Application.Interfaces.Repositories;
using Forgebase.Domain.Entities;

public interface IProjectRepository : IRepository<Project>
{
    Task<Project?> GetInOrganizationAsync(Guid organizationId, Guid projectId);

    // memberId limits the page to projects that user currently has a grant for.
    Task<PageResult<Project>> ListAsync(Guid organizationId, Guid? memberId, int page, int pageSize);

    Task<IReadOnlyDictionary<Guid, int>> CountMembersAsync(IReadOnlyCollection<Guid> projectIds);

    // Saves the project and its access grants. Throws ConflictException when an active project has the name or key.
    Task CreateAsync(Project project, IEnumerable<MembershipScopedGrant> grants);

    // Users among userIds with a current grant to the project.
    Task<IReadOnlySet<Guid>> GetUsersWithAccessAsync(Guid organizationId, Guid projectId, IReadOnlyCollection<Guid> userIds);

    // Atomically claims the next issue number. Call inside the transaction that inserts the issue.
    Task<int> ReserveIssueNumberAsync(Guid projectId);
}

public interface IIssueRepository : IRepository<Issue>
{
    Task<PageResult<Issue>> ListAsync(Guid projectId, int page, int pageSize);
    Task<Issue> GetWithPeopleAsync(Guid issueId);
    Task<Issue?> GetInProjectAsync(Guid projectId, Guid issueId);
}
