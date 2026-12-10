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


    public Task<bool> IsAdminAsync(Guid userId, Guid organizationId) =>
        _context.UserRoles.AnyAsync(r => r.UserId == userId && r.OrganizationId == organizationId
            && !r.Role.IsDeleted && r.Role.OrganizationId == null && r.Role.NormalizedName == "ADMIN");

    public async Task<IReadOnlyList<string>> GetEffectivePermissionsAsync(Guid userId, Guid organizationId)
    {
        var membership = await _context.OrganizationMemberships.AsNoTracking()
            .SingleOrDefaultAsync(m => m.OrgUserId == userId && m.OrganizationId == organizationId
                && !m.IsDeleted && m.Status == OrganizationMembershipStatusEnum.Active
                && !m.Organization.IsDeleted && !m.OrgUser.IsDeleted);
        if (membership is null) return Array.Empty<string>();
        var direct = _context.UserPermissions.Where(p => p.UserId == userId && p.OrganizationId == organizationId && !p.Permission.IsDeleted)
            .Select(p => p.Permission.Name);
        var inherited = _context.UserRoles.Where(r => r.UserId == userId && r.OrganizationId == organizationId
                && !r.Role.IsDeleted && !(r.Role.OrganizationId == null && (r.Role.NormalizedName == "OWNER" || r.Role.NormalizedName == "ADMIN"))
                && (r.Role.OrganizationId == organizationId || r.Role.OrganizationId == null))
            .SelectMany(r => r.Role.RolePermissions.Where(p => p.OrganizationId == r.Role.OrganizationId && !p.Permission.IsDeleted)
                .Select(p => p.Permission.Name));
        return await direct.Union(inherited).OrderBy(name => name).ToArrayAsync();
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
