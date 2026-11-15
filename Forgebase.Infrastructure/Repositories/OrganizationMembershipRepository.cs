using Forgebase.Infrastructure.Persistence;
using Forgebase.Infrastructure.Repositories;

public class OrganizationMembershipRepository : Repository<OrganizationMembership>, IOrganizationMembershipRepository
{
    public OrganizationMembershipRepository(ForgebaseDbContext dbContext) : base(dbContext)
    {
    }
}
