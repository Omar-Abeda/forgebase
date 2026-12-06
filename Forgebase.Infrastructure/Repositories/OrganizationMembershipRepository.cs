using Forgebase.Domain.Entities;
using Forgebase.Infrastructure.Persistence;
using Forgebase.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;

public class OrganizationMembershipRepository : Repository<OrganizationMembership>, IOrganizationMembershipRepository
{

    private readonly ForgebaseDbContext _context;



    public OrganizationMembershipRepository(ForgebaseDbContext dbContext) : base(dbContext)
    {
        _context = dbContext;

    }


    public async Task<List<UserOrganizationDto>> GetActiveOrganizationsByUserIdAsync(
       Guid userId,
       CancellationToken cancellationToken = default)
    {
        return await _context.Set<OrganizationMembership>()
            .Where(m => m.OrgUserId == userId
                && m.Status == OrganizationMembershipStatusEnum.Active
                && !m.IsDeleted && !m.Organization.IsDeleted)
            .OrderBy(m => m.Organization.Name)
            .ThenBy(m => m.OrganizationId)
            .Select(m => new UserOrganizationDto(
                m.OrganizationId,
                m.Organization.Name,
                m.IsOwner))
            .ToListAsync(cancellationToken);
    }


    public async Task<OrganizationMembership?> GetMembershipAsync(
    Guid userId,
    Guid organizationId,
    CancellationToken cancellationToken = default)
    {
        return await _context.Set<OrganizationMembership>()
            .SingleOrDefaultAsync(
                m => m.OrgUserId == userId && m.OrganizationId == organizationId,
                cancellationToken);
    }
}
