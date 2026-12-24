using Forgebase.Application.Common.Errors;
using Forgebase.Application.Common.Exceptions;
using Forgebase.Application.Common.Queries;
using Forgebase.Domain.Entities;
using Forgebase.Infrastructure.Persistence;
using Forgebase.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;

public class TeamRepository : Repository<Team>, ITeamRepository
{
    private readonly ForgebaseDbContext _context;

    public TeamRepository(ForgebaseDbContext dbContext) : base(dbContext)
    {
        _context = dbContext;
    }

    public Task<Team?> GetInOrganizationAsync(Guid organizationId, Guid teamId) =>
        _context.Teams.SingleOrDefaultAsync(t => t.Id == teamId && t.OrganizationId == organizationId && !t.IsDeleted);

    public Task<bool> ActiveNameExistsAsync(Guid organizationId, string normalizedName) =>
        _context.Teams.AnyAsync(t => t.OrganizationId == organizationId && t.NormalizedName == normalizedName && !t.IsDeleted);

    public Task<PageResult<Team>> ListAsync(Guid organizationId, Guid? memberId, int page, int pageSize) =>
        PaginateDataAsync(new QueryParameters
        {
            Page = page,
            PageSize = pageSize,
            SortBy = nameof(Team.Name),
            SortDirection = SortDirection.Asc
        }, predicate: memberId is Guid member
            ? t => t.OrganizationId == organizationId
                && t.TeamMemberships.Any(m => m.MemberId == member && m.RemovedAtUtc == null)
            : t => t.OrganizationId == organizationId);

    public async Task CreateAsync(Team team, IEnumerable<TeamMembership> memberships, IEnumerable<TeamMembershipEvent> events)
    {
        _context.Teams.Add(team);
        _context.TeamMemberships.AddRange(memberships);
        _context.TeamMembershipEvents.AddRange(events);
        try
        {
            await _context.SaveChangesAsync();
        }
        catch (DbUpdateException exception) when (IsActiveNameViolation(exception))
        {
            // A concurrent request created the same name between the check and the insert.
            throw new ConflictException(TeamErrorCodes.NameTaken, "An active team with this name already exists.");
        }
    }

    // The transaction is aborted after a failed insert on PostgreSQL, so classify from the error itself.
    private static bool IsActiveNameViolation(DbUpdateException exception) => exception.InnerException switch
    {
        Npgsql.PostgresException postgres => postgres.SqlState == Npgsql.PostgresErrorCodes.UniqueViolation
            && postgres.ConstraintName == ActiveNameIndex,
        // SQLite (tests): "UNIQUE constraint failed: team.OrganizationId, team.NormalizedName".
        { } other => other.Message.Contains("UNIQUE constraint failed: team.OrganizationId, team.NormalizedName", StringComparison.Ordinal),
        null => false
    };

    private const string ActiveNameIndex = "IX_team_OrganizationId_NormalizedName";
}
