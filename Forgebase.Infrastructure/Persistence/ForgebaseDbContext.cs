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
                entity.Property(e => e.Email).IsRequired();
                entity.Property(e => e.IsVerified).IsRequired().HasDefaultValue(false);
                entity.Property(e => e.PasswordHash).IsRequired();
                entity.Property(e => e.FirstName).IsRequired();
                entity.Property(e => e.LastName).IsRequired();
                entity.HasIndex(e => e.Email).IsUnique();
            }
        );
        
        builder.Entity<Organization>(entity =>
            {
                entity.ToTable("organization");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Name).IsRequired();
                entity.Property(e => e.Description).IsRequired(false);
                entity.Property(e => e.Slug).IsRequired();
                entity.HasMany(org => org.Users)
                    .WithOne(user => user.Organization)
                    .HasForeignKey(user => user.OrganizationId)
                    .OnDelete(DeleteBehavior.Restrict);
                entity.HasOne(org => org.Owner)
                    .WithOne(user => user.OwnedOrganization)
                    .HasForeignKey<Organization>(org => org.OwnerId)
                    .OnDelete(DeleteBehavior.Restrict);
            }
        );
    }
}


