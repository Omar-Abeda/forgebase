using Forgebase.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Forgebase.Infrastructure.Persistence.Seeding;

public class AccessControlSeeder
{
    // Keep the historical marker so startup never restores deliberately demoted admins.
    public const string OwnerBackfillName = "OrganizationOwnerRoleAssignments.v1";
    public static readonly Guid AdminRoleId = Guid.Parse("91000000-0000-0000-0000-000000000002");

    private readonly ForgebaseDbContext _context;

    public AccessControlSeeder(ForgebaseDbContext context)
    {
        _context = context;
    }

    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
        await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);
        // Serialize startup seeders across PostgreSQL app instances, within this transaction.
        if (_context.Database.IsNpgsql())
            await _context.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(7248163901)", cancellationToken);

        var definitions = new[]
        {
            (Guid.Parse("90000000-0000-0000-0000-000000000015"), PermissionNames.ProjectsCreate, "Create projects"),
            (Guid.Parse("90000000-0000-0000-0000-000000000012"), PermissionNames.TeamsRead, "View all teams and their rosters"),
            (Guid.Parse("90000000-0000-0000-0000-000000000013"), PermissionNames.TeamsCreate, "Create teams"),
            (Guid.Parse("90000000-0000-0000-0000-000000000014"), PermissionNames.TeamsMembersManage, "Add and remove team members and nominate or replace team leads"),
            (Guid.Parse("90000000-0000-0000-0000-000000000011"), PermissionNames.MembersRemove, "Remove organization members"),
            (Guid.Parse("90000000-0000-0000-0000-000000000010"), PermissionNames.MembersReactivate, "Reactivate organization members"),
            (Guid.Parse("90000000-0000-0000-0000-000000000009"), PermissionNames.MembersDeactivate, "Deactivate organization members"),
            (Guid.Parse("90000000-0000-0000-0000-000000000008"), PermissionNames.MembersRoleChange, "Change member roles"),
            (Guid.Parse("90000000-0000-0000-0000-000000000006"), PermissionNames.InvitationsManage, "Send, view, resend and cancel organization invitations"),
            (Guid.Parse("90000000-0000-0000-0000-000000000007"), PermissionNames.MembersRead, "View organization members for access management"),
            (Guid.Parse("90000000-0000-0000-0000-000000000001"), PermissionNames.RolesRead, "View organization roles and user role assignments"),
            (Guid.Parse("90000000-0000-0000-0000-000000000002"), PermissionNames.RolesManage, "Create, edit and delete organization roles"),
            (Guid.Parse("90000000-0000-0000-0000-000000000003"), PermissionNames.RolesAssign, "Assign and revoke organization user roles"),
            (Guid.Parse("90000000-0000-0000-0000-000000000004"), PermissionNames.PermissionsRead, "View the permission catalog and user permission assignments"),
            (Guid.Parse("90000000-0000-0000-0000-000000000005"), PermissionNames.PermissionsAssign, "Assign and revoke direct organization user permissions")
        };
        var permissions = await _context.Permissions.ToListAsync(cancellationToken);
        foreach (var (id, name, description) in definitions)
        {
            if (permissions.Any(p => p.Name == name)) continue;
            var permission = new Permission { Id = id, Name = name, Description = description };
            _context.Permissions.Add(permission);
            permissions.Add(permission);
        }

        var owner = await _context.Roles.SingleOrDefaultAsync(r => r.OrganizationId == null && r.NormalizedName == "ADMIN", cancellationToken)
            ?? await _context.Roles.SingleOrDefaultAsync(r => r.OrganizationId == null && r.NormalizedName == "OWNER", cancellationToken);
        if (owner is null)
        {
            owner = new Role { Id = AdminRoleId, OrganizationId = null, Name = "Admin", NormalizedName = "ADMIN", Description = "Organization administrator" };
            _context.Roles.Add(owner);
        }

        owner.Name = "Admin";
        owner.NormalizedName = "ADMIN";
        owner.Description = "Organization administrator";

        // Admin access does not require individual permission links.
        var ownerPermissions = await _context.RolePermissions.Where(p => p.RoleId == owner.Id).ToListAsync(cancellationToken);
        _context.RolePermissions.RemoveRange(ownerPermissions);

        // Persist definitions before querying for missing assignments, in the same transaction.
        await _context.SaveChangesAsync(cancellationToken);
        if (!await _context.Set<SeedHistory>().AnyAsync(s => s.Name == OwnerBackfillName, cancellationToken))
        {
            var owners = await _context.OrganizationMemberships
                .Where(m => m.IsOwner && !m.IsDeleted && !m.OrgUser.IsDeleted && !m.Organization.IsDeleted
                    && !_context.UserRoles.Any(r => r.OrganizationId == m.OrganizationId && r.UserId == m.OrgUserId && r.RoleId == owner.Id))
                .Select(m => new { m.OrganizationId, UserId = m.OrgUserId }).ToListAsync(cancellationToken);
            foreach (var membership in owners)
                _context.UserRoles.Add(new UserRole { RoleId = owner.Id, OrganizationId = membership.OrganizationId, UserId = membership.UserId });
            _context.Set<SeedHistory>().Add(new SeedHistory { Name = OwnerBackfillName, CompletedAtUtc = DateTime.UtcNow });
            await _context.SaveChangesAsync(cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
    }
}
