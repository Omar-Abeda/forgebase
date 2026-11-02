using Forgebase.Domain.Entities;
using Forgebase.Infrastructure.Persistence;
using Forgebase.Infrastructure.Repositories;

public class InvitationRepository : Repository<Invitation>, IInvitationRepository
{
    public InvitationRepository(ForgebaseDbContext dbContext) : base(dbContext)
    {
    }
}
