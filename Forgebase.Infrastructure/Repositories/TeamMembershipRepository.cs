using Forgebase.Domain.Entities;
using Forgebase.Infrastructure.Persistence;
using Forgebase.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;

public class TeamMembershipRepository : Repository<TeamMembership>, ITeamMembershipRepository
{
    private readonly ForgebaseDbContext _context;

    public TeamMembershipRepository(ForgebaseDbContext dbContext) : base(dbContext)
    {
        _context = dbContext;
    }

    public async Task<IReadOnlyList<TeamMembership>> GetCurrentAsync(Guid teamId) =>
        await Current().Where(m => m.TeamId == teamId).ToListAsync();

    public Task<TeamMembership?> GetCurrentAsync(Guid teamId, Guid userId) =>
        Current().SingleOrDefaultAsync(m => m.TeamId == teamId && m.MemberId == userId);

    public async Task<IReadOnlyList<TeamMembership>> GetCurrentForTeamsAsync(IReadOnlyCollection<Guid> teamIds) =>
        await Current().Where(m => teamIds.Contains(m.TeamId)).ToListAsync();

    public void Add(TeamMembership membership) => _context.TeamMemberships.Add(membership);

    public void Record(TeamMembershipEvent membershipEvent) => _context.TeamMembershipEvents.Add(membershipEvent);

    private IQueryable<TeamMembership> Current() =>
        _context.TeamMemberships.Include(m => m.Member).Where(m => m.RemovedAtUtc == null && !m.IsDeleted);
}
