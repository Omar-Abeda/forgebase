using Forgebase.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Forgebase.Infrastructure.Persistence;

public class ForgebaseDbContext : DbContext
{
    public DbSet<Role> Roles { get; set; } = null!;
    public DbSet<Permission> Permissions { get; set; } = null!;
    public DbSet<UserRole> UserRoles { get; set; } = null!;
    public DbSet<UserPermission> UserPermissions { get; set; } = null!;
    public DbSet<RolePermission> RolePermissions { get; set; } = null!;
    public DbSet<Session> Sessions { get; set; } = null!;
    public DbSet<User> Users { get; set; } = null!;
    public DbSet<Invitation> Invitations { get; set; } = null!;
    public DbSet<Organization> Organizations { get; set; } = null!;
    public DbSet<OrganizationMembership> OrganizationMemberships { get; set; } = null!;
    public DbSet<Otp> Otps { get; set; } = null!;
    public DbSet<OrganizationInvitation> OrganizationInvitations = null!;
    public DbSet<Team> Teams { get; set; } = null!;
    public DbSet<TeamMembership> TeamMemberships { get; set; } = null!;
    public DbSet<TeamMembershipEvent> TeamMembershipEvents { get; set; } = null!;
    public DbSet<EmailOutboxMessage> EmailOutbox { get; set; } = null!;
    public DbSet<Project> Projects { get; set; } = null!;
    public DbSet<Issue> Issues { get; set; } = null!;


    public ForgebaseDbContext(DbContextOptions<ForgebaseDbContext> options) : base(options)
    {
    }


    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.Entity<SeedHistory>(entity =>
        {
            entity.ToTable("seedHistory");
            entity.HasKey(s => s.Name);
            entity.Property(s => s.Name).HasMaxLength(200);
            entity.Property(s => s.CompletedAtUtc).IsRequired();
        });
        builder.Entity<MembershipRevokedEvent>(e =>
        {
            e.ToTable("membershipRevokedOutbox");
            e.HasKey(x => x.Id);
            e.Property(x => x.LastError).HasMaxLength(200);
            e.HasIndex(x => new { x.DeliveredAtUtc, x.NextAttemptAtUtc });
        });
        builder.Entity<EmailOutboxMessage>(e =>
        {
            e.ToTable("emailOutbox");
            e.HasKey(x => x.Id);
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(40);
            e.Property(x => x.Recipient).HasMaxLength(320);
            e.Property(x => x.Subject).HasMaxLength(300);
            e.Property(x => x.LastError).HasMaxLength(200);
            e.HasIndex(x => new { x.DeliveredAtUtc, x.NextAttemptAtUtc });
            e.HasIndex(x => x.OrganizationInvitationId);
        });
        builder.Entity<MembershipScopedGrant>(e =>
        {
            e.ToTable("membershipScopedGrant");
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.OrganizationId, x.UserId, x.Scope, x.ResourceId }).IsUnique();
            e.HasOne<OrganizationMembership>().WithMany().HasForeignKey(x => new { x.OrganizationId, x.UserId })
                .HasPrincipalKey(x => new { x.OrganizationId, x.OrgUserId }).OnDelete(DeleteBehavior.Restrict);
        });
        ConfigureAccessControl(builder);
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


        builder.Entity<Team>(entity =>
        {
            entity.ToTable("team");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Name).IsRequired().HasMaxLength(100);
            entity.Property(e => e.NormalizedName).IsRequired().HasMaxLength(100);
            entity.Property(e => e.Description).IsRequired(false).HasMaxLength(500);
            // Names are unique among active teams only; a deleted team frees its name.
            entity.HasIndex(e => new { e.OrganizationId, e.NormalizedName }).IsUnique()
                .HasFilter("\"IsDeleted\" = FALSE");
            entity.HasOne(e => e.Organization)
                .WithMany(org => org.Teams)
                .HasForeignKey(e => e.OrganizationId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<Project>(entity =>
        {
            entity.ToTable("project");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Name).IsRequired().HasMaxLength(100);
            entity.Property(e => e.NormalizedName).IsRequired().HasMaxLength(100);
            entity.Property(e => e.Key).IsRequired().HasMaxLength(10);
            entity.Property(e => e.Description).HasMaxLength(500);
            // Names and keys are unique among active projects only.
            entity.HasIndex(e => new { e.OrganizationId, e.NormalizedName }).IsUnique().HasFilter("\"IsDeleted\" = FALSE");
            entity.HasIndex(e => new { e.OrganizationId, e.Key }).IsUnique().HasFilter("\"IsDeleted\" = FALSE");
            entity.HasOne(e => e.Organization).WithMany().HasForeignKey(e => e.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<Issue>(entity =>
        {
            entity.ToTable("issue");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Title).IsRequired().HasMaxLength(200);
            entity.Property(e => e.Description).HasMaxLength(5000);
            entity.Property(e => e.Status).HasConversion<string>().HasMaxLength(20);
            entity.HasIndex(e => new { e.ProjectId, e.Number }).IsUnique();
            entity.HasOne(e => e.Project).WithMany().HasForeignKey(e => e.ProjectId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(e => e.Reporter).WithMany().HasForeignKey(e => e.ReporterId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(e => e.Assignee).WithMany().HasForeignKey(e => e.AssigneeId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<TeamMembership>(entity =>
        {
            entity.ToTable("teamMembership");
            entity.HasKey(e => e.Id);
            // One current row per member; removed rows are kept as history.
            entity.HasIndex(e => new { e.TeamId, e.MemberId }).IsUnique().HasFilter("\"RemovedAtUtc\" IS NULL");
            entity.HasIndex(e => new { e.MemberId, e.RemovedAtUtc });
            entity.HasOne(e => e.Team)
                .WithMany(team => team.TeamMemberships)
                .HasForeignKey(e => e.TeamId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(e => e.Member)
                .WithMany(user => user.TeamMemberships)
                .HasForeignKey(e => e.MemberId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<TeamMembershipEvent>(entity =>
        {
            entity.ToTable("teamMembershipEvent");
            entity.HasKey(e => e.Id);
            entity.HasIndex(e => new { e.OrganizationId, e.OccurredAtUtc });
            entity.HasIndex(e => e.TeamId);
        });
    }
    private static void ConfigureAccessControl(ModelBuilder builder)
    {
        builder.Entity<OrganizationMembership>().HasAlternateKey(m => new { m.OrganizationId, m.OrgUserId });
        builder.Entity<Role>(entity =>
        {
            entity.ToTable("role");
            entity.HasKey(r => r.Id);
            entity.Property(r => r.Name).HasMaxLength(100).IsRequired();
            entity.Property(r => r.NormalizedName).HasMaxLength(100).IsRequired();
            entity.Property(r => r.Description).HasMaxLength(500);
            entity.HasIndex(r => new { r.OrganizationId, r.NormalizedName }).IsUnique();
            entity.HasIndex(r => r.NormalizedName).IsUnique().HasFilter("\"OrganizationId\" IS NULL");
            entity.HasOne(r => r.Organization).WithMany().HasForeignKey(r => r.OrganizationId).OnDelete(DeleteBehavior.Restrict);
            entity.HasData(new Role
            {
                Id = Guid.Parse("91000000-0000-0000-0000-000000000001"),
                OrganizationId = null,
                Name = "Viewer",
                NormalizedName = "VIEWER",
                Description = "Read-only access to roles and the permission catalog",
                CreatedAt = new DateTime(2026, 12, 9, 0, 0, 0, DateTimeKind.Utc)
            });
        });
        builder.Entity<Permission>(entity =>
        {
            entity.ToTable("permission");
            entity.HasKey(p => p.Id);
            entity.Property(p => p.Name).HasMaxLength(100).IsRequired();
            entity.Property(p => p.Description).HasMaxLength(500).IsRequired();
            entity.HasIndex(p => p.Name).IsUnique();
            var created = new DateTime(2026, 12, 9, 0, 0, 0, DateTimeKind.Utc);
            entity.HasData(
                new Permission { Id = Guid.Parse("90000000-0000-0000-0000-000000000001"), Name = PermissionNames.RolesRead, Description = "View organization roles and user role assignments", CreatedAt = created },
                new Permission { Id = Guid.Parse("90000000-0000-0000-0000-000000000002"), Name = PermissionNames.RolesManage, Description = "Create, edit and delete organization roles", CreatedAt = created },
                new Permission { Id = Guid.Parse("90000000-0000-0000-0000-000000000003"), Name = PermissionNames.RolesAssign, Description = "Assign and revoke organization user roles", CreatedAt = created },
                new Permission { Id = Guid.Parse("90000000-0000-0000-0000-000000000004"), Name = PermissionNames.PermissionsRead, Description = "View the permission catalog and user permission assignments", CreatedAt = created },
                new Permission { Id = Guid.Parse("90000000-0000-0000-0000-000000000005"), Name = PermissionNames.PermissionsAssign, Description = "Assign and revoke direct organization user permissions", CreatedAt = created },
                new Permission { Id = Guid.Parse("90000000-0000-0000-0000-000000000006"), Name = PermissionNames.InvitationsManage, Description = "Send, view, resend and cancel organization invitations", CreatedAt = created },
                new Permission { Id = Guid.Parse("90000000-0000-0000-0000-000000000007"), Name = PermissionNames.MembersRead, Description = "View organization members for access management", CreatedAt = created },
                new Permission { Id = Guid.Parse("90000000-0000-0000-0000-000000000008"), Name = PermissionNames.MembersRoleChange, Description = "Change member roles", CreatedAt = created },
                new Permission { Id = Guid.Parse("90000000-0000-0000-0000-000000000009"), Name = PermissionNames.MembersDeactivate, Description = "Deactivate organization members", CreatedAt = created },
                new Permission { Id = Guid.Parse("90000000-0000-0000-0000-000000000010"), Name = PermissionNames.MembersReactivate, Description = "Reactivate organization members", CreatedAt = created },
                new Permission { Id = Guid.Parse("90000000-0000-0000-0000-000000000011"), Name = PermissionNames.MembersRemove, Description = "Remove organization members", CreatedAt = created },
                new Permission { Id = Guid.Parse("90000000-0000-0000-0000-000000000012"), Name = PermissionNames.TeamsRead, Description = "View all teams and their rosters", CreatedAt = created },
                new Permission { Id = Guid.Parse("90000000-0000-0000-0000-000000000013"), Name = PermissionNames.TeamsCreate, Description = "Create teams", CreatedAt = created },
                new Permission { Id = Guid.Parse("90000000-0000-0000-0000-000000000014"), Name = PermissionNames.TeamsMembersManage, Description = "Add and remove team members and nominate or replace team leads", CreatedAt = created },
                new Permission { Id = Guid.Parse("90000000-0000-0000-0000-000000000015"), Name = PermissionNames.ProjectsCreate, Description = "Create projects", CreatedAt = created });

        });
        builder.Entity<UserRole>(entity =>
        {
            entity.ToTable("userRole");
            entity.HasKey(x => new { x.OrganizationId, x.UserId, x.RoleId });
            entity.HasOne(x => x.User).WithMany(x => x.UserRoles).HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<OrganizationMembership>().WithMany().HasForeignKey(x => new { x.OrganizationId, x.UserId })
                .HasPrincipalKey(x => new { x.OrganizationId, x.OrgUserId }).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.Role).WithMany(x => x.UserRoles).HasForeignKey(x => x.RoleId).OnDelete(DeleteBehavior.Restrict);
        });
        builder.Entity<UserPermission>(entity =>
        {
            entity.ToTable("userPermission");
            entity.HasKey(x => new { x.OrganizationId, x.UserId, x.PermissionId });
            entity.HasOne(x => x.User).WithMany(x => x.UserPermissions).HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<OrganizationMembership>().WithMany().HasForeignKey(x => new { x.OrganizationId, x.UserId })
                .HasPrincipalKey(x => new { x.OrganizationId, x.OrgUserId }).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.Permission).WithMany(x => x.UserPermissions).HasForeignKey(x => x.PermissionId).OnDelete(DeleteBehavior.Restrict);
        });
        builder.Entity<RolePermission>(entity =>
        {
            entity.ToTable("rolePermission");
            entity.HasKey(x => x.Id);
            entity.HasData(
                new RolePermission { Id = Guid.Parse("92000000-0000-0000-0000-000000000001"), RoleId = Guid.Parse("91000000-0000-0000-0000-000000000001"), PermissionId = Guid.Parse("90000000-0000-0000-0000-000000000001") },
                new RolePermission { Id = Guid.Parse("92000000-0000-0000-0000-000000000002"), RoleId = Guid.Parse("91000000-0000-0000-0000-000000000001"), PermissionId = Guid.Parse("90000000-0000-0000-0000-000000000004") });
            entity.HasIndex(x => new { x.RoleId, x.PermissionId }).IsUnique();
            entity.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.Role).WithMany(x => x.RolePermissions).HasForeignKey(x => x.RoleId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.Permission).WithMany(x => x.RolePermissions).HasForeignKey(x => x.PermissionId).OnDelete(DeleteBehavior.Restrict);
        });
    }

}


