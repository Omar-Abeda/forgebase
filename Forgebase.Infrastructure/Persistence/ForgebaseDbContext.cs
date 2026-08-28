using Microsoft.EntityFrameworkCore;

namespace Forgebase.Infrastructure.Persistence;

public class ForgebaseDbContext: DbContext
{
    public ForgebaseDbContext(DbContextOptions<ForgebaseDbContext> options): base(options){}
}