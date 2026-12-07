using Forgebase.Infrastructure.Persistence;
using Forgebase.Infrastructure.Repositories;

public class OrganizationInvitationRepository : Repository<OrganizationInvitation>, IOrganizationInvitationRepository
{

    private readonly ForgebaseDbContext _context;

    public OrganizationInvitationRepository(ForgebaseDbContext dbContext) : base(dbContext)
    {
        _context = dbContext;
    }
}