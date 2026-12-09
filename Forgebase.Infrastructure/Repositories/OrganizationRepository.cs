using Forgebase.Domain.Entities;
using Forgebase.Infrastructure.Persistence;
using Forgebase.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;

public class OrganizationRepository : Repository<Organization>, IOrganizationRepository
{
    private readonly ForgebaseDbContext _context;

    public OrganizationRepository(ForgebaseDbContext dbContext) : base(dbContext)
    {
        _context = dbContext;
    }


    public async Task<string?> GetOrgNameByIdAsync(
   Guid orgId,
   CancellationToken cancellationToken = default)
    {
        return await _context.Set<Organization>()
            .Where(o => o.Id == orgId)
            .Select(o => o.Name)
            .FirstOrDefaultAsync(cancellationToken);
    }
}
