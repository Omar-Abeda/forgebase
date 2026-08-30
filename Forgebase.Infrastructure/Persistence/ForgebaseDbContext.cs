using Forgebase.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Forgebase.Infrastructure.Persistence;

public class ForgebaseDbContext : DbContext
{
    public DbSet<User> Users { get; set; } = null!;


    public ForgebaseDbContext(DbContextOptions<ForgebaseDbContext> options) : base(options)
    {
    }


    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.Entity<User>(entity =>
            {
                entity.ToTable("user");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Username).IsRequired();
                entity.HasIndex(e => e.Username).IsUnique();
            }
        );
    }
}


