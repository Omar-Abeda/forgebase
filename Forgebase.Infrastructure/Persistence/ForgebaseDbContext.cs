using Forgebase.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Forgebase.Infrastructure.Persistence;

public class ForgebaseDbContext : DbContext
{
    public DbSet<Session> Sessions { get; set; } = null!;
    public DbSet<User> Users { get; set; } = null!;
    public DbSet<Invitation> Invitations { get; set; } = null!;
    public DbSet<Organization> Organizations { get; set; } = null!;
    public DbSet<OrganizationMembership> OrganizationMemberships { get; set; } = null!;
    public DbSet<Otp> Otps { get; set; } = null!;
    public DbSet<OrganizationInvitation> OrganizationInvitations = null!;


    public ForgebaseDbContext(DbContextOptions<ForgebaseDbContext> options) : base(options)
    {
    }


    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.Entity<Session>(entity =>
        {
            entity.ToTable("session");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.OrganizationId).IsRequired(false);
            entity.Property(e => e.RefreshTokenHash).IsRequired().HasMaxLength(64);
            entity.Property(e => e.ExpiresAtUtc).IsRequired();
            entity.HasIndex(e => e.RefreshTokenHash).IsUnique();
            entity.HasOne(e => e.User).WithMany().HasForeignKey(e => e.UserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<Invitation>(entity =>
        {
            entity.ToTable("invitation");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.ExpiresAt).IsRequired();
            entity.Property(e => e.IsUsed).HasDefaultValue(false);
            entity.HasOne(e => e.User)
                .WithMany()
                .HasForeignKey(e => e.UserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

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
            }
        );


        builder.Entity<OrganizationMembership>(entity =>
        {
            entity.ToTable("organizationMembership");
            entity.HasKey(e => e.Id);
            entity.HasIndex(e => new { e.OrganizationId, e.OrgUserId }).IsUnique();
            entity.HasOne(e => e.Organization)
                .WithMany(org => org.OrganizationMemberships)
                .HasForeignKey(e => e.OrganizationId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(e => e.OrgUser)
                .WithMany(user => user.OrganizationMemberships)
                .HasForeignKey(e => e.OrgUserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<Otp>(entity =>
        {
            entity.ToTable("otp");

            entity.HasKey(e => e.Id);

            entity.Property(e => e.OtpCode)
                .IsRequired();

            entity.Property(e => e.UserId)
                .IsRequired();

            entity.Property(e => e.IsUsed)
                .IsRequired()
                .HasDefaultValue(false);

            entity.Property(e => e.Attempts)
                .IsRequired()
                .HasDefaultValue(0);

            entity.HasIndex(e => e.UserId);
        });


        builder.Entity<OrganizationInvitation>(entity =>
        {
            entity.ToTable("organizationInvitation");

            entity.HasKey(e => e.Id);

            entity.Property(e => e.Email)
                .IsRequired()
                .HasMaxLength(254);

            // SHA-256 stored as a hexadecimal string.
            entity.Property(e => e.TokenHash)
                .IsRequired()
                .HasMaxLength(64);

            entity.Property(e => e.Status)
                .IsRequired()
                .HasConversion<string>()
                .HasMaxLength(20);

            entity.Property(e => e.ExpiresAtUtc)
                .IsRequired();

            entity.Property(e => e.LastSentAtUtc)
                .IsRequired();

            entity.Property(e => e.RespondedAtUtc)
                .IsRequired(false);

            entity.HasIndex(e => e.TokenHash)
                .IsUnique();

            entity.HasIndex(e => new
            {
                e.OrganizationId,
                e.Email
            });

            entity.HasOne<Organization>()
                .WithMany()
                .HasForeignKey(e => e.OrganizationId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne<User>()
                .WithMany()
                .HasForeignKey(e => e.InvitedByUserId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne<User>()
                .WithMany()
                .HasForeignKey(e => e.AcceptedByUserId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }
}


