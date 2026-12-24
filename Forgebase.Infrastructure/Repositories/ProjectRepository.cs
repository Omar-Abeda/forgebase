using Forgebase.Application.Common.Errors;
using Forgebase.Application.Common.Exceptions;
using Forgebase.Application.Common.Queries;
using Forgebase.Domain.Entities;
using Forgebase.Infrastructure.Persistence;
using Forgebase.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;

public class ProjectRepository : Repository<Project>, IProjectRepository
{
    private const string ActiveNameIndex = "IX_project_OrganizationId_NormalizedName";
    private const string ActiveKeyIndex = "IX_project_OrganizationId_Key";

    private readonly ForgebaseDbContext _context;

    public ProjectRepository(ForgebaseDbContext dbContext) : base(dbContext)
    {
        _context = dbContext;
    }

    public Task<Project?> GetInOrganizationAsync(Guid organizationId, Guid projectId) =>
        _context.Projects.SingleOrDefaultAsync(p => p.Id == projectId && p.OrganizationId == organizationId && !p.IsDeleted);

    public Task<PageResult<Project>> ListAsync(Guid organizationId, Guid? memberId, int page, int pageSize) =>
        PaginateDataAsync(new QueryParameters
        {
            Page = page,
            PageSize = pageSize,
            SortBy = nameof(Project.Name),
            SortDirection = SortDirection.Asc
        }, predicate: memberId is Guid member
            ? p => p.OrganizationId == organizationId && _context.Set<MembershipScopedGrant>().Any(g =>
                g.Scope == MembershipGrantScope.Project && g.ResourceId == p.Id && g.UserId == member && g.RevokedAtUtc == null)
            : p => p.OrganizationId == organizationId);

    public async Task<IReadOnlyDictionary<Guid, int>> CountMembersAsync(IReadOnlyCollection<Guid> projectIds) =>
        await _context.Set<MembershipScopedGrant>()
            .Where(g => g.Scope == MembershipGrantScope.Project && projectIds.Contains(g.ResourceId) && g.RevokedAtUtc == null)
            .GroupBy(g => g.ResourceId)
            .Select(group => new { group.Key, Count = group.Count() })
            .ToDictionaryAsync(row => row.Key, row => row.Count);

    public async Task CreateAsync(Project project, IEnumerable<MembershipScopedGrant> grants)
    {
        _context.Projects.Add(project);
        _context.Set<MembershipScopedGrant>().AddRange(grants);
        try
        {
            await _context.SaveChangesAsync();
        }
        catch (DbUpdateException exception) when (Violated(exception, ActiveNameIndex, "project.OrganizationId, project.NormalizedName"))
        {
            throw new ConflictException(ProjectErrorCodes.NameTaken, "An active project with this name already exists.");
        }
        catch (DbUpdateException exception) when (Violated(exception, ActiveKeyIndex, "project.OrganizationId, project.Key"))
        {
            throw new ConflictException(ProjectErrorCodes.KeyTaken, "An active project already uses this key.");
        }
    }

    public async Task<IReadOnlySet<Guid>> GetUsersWithAccessAsync(Guid organizationId, Guid projectId, IReadOnlyCollection<Guid> userIds) =>
        (await _context.Set<MembershipScopedGrant>()
            .Where(g => g.OrganizationId == organizationId && g.Scope == MembershipGrantScope.Project && g.ResourceId == projectId
                && userIds.Contains(g.UserId) && g.RevokedAtUtc == null)
            .Select(g => g.UserId)
            .ToListAsync()).ToHashSet();

    public async Task<int> ReserveIssueNumberAsync(Guid projectId)
    {
        // The update locks the row until the caller's transaction ends, so the read sees this claim only.
        await _context.Projects.Where(p => p.Id == projectId)
            .ExecuteUpdateAsync(set => set.SetProperty(p => p.NextIssueNumber, p => p.NextIssueNumber + 1));
        return await _context.Projects.Where(p => p.Id == projectId).Select(p => p.NextIssueNumber).SingleAsync() - 1;
    }

    // A failed insert aborts the PostgreSQL transaction, so classify from the error itself.
    private static bool Violated(DbUpdateException exception, string index, string sqliteColumns) => exception.InnerException switch
    {
        Npgsql.PostgresException postgres => postgres.SqlState == Npgsql.PostgresErrorCodes.UniqueViolation && postgres.ConstraintName == index,
        // SQLite (tests): "UNIQUE constraint failed: project.OrganizationId, project.Key".
        { } other => other.Message.Contains($"UNIQUE constraint failed: {sqliteColumns}", StringComparison.Ordinal),
        null => false
    };
}

public class IssueRepository : Repository<Issue>, IIssueRepository
{
    private readonly ForgebaseDbContext _context;

    public IssueRepository(ForgebaseDbContext dbContext) : base(dbContext)
    {
        _context = dbContext;
    }

    public Task<PageResult<Issue>> ListAsync(Guid projectId, int page, int pageSize) =>
        PaginateDataAsync(new QueryParameters
        {
            Page = page,
            PageSize = pageSize,
            SortBy = nameof(Issue.Number),
            SortDirection = SortDirection.Desc
        }, default, i => i.ProjectId == projectId, i => i.Reporter, i => i.Assignee!);

    public Task<Issue> GetWithPeopleAsync(Guid issueId) =>
        _context.Issues.Include(i => i.Reporter).Include(i => i.Assignee).SingleAsync(i => i.Id == issueId);

    public Task<Issue?> GetInProjectAsync(Guid projectId, Guid issueId) =>
        _context.Issues.SingleOrDefaultAsync(i => i.Id == issueId && i.ProjectId == projectId && !i.IsDeleted);
}
