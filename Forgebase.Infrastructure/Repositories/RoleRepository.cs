using Forgebase.Domain.Entities;
using Forgebase.Infrastructure.Persistence;
using Forgebase.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;

public class RoleRepository : Repository<Role>, IRoleRepository
{
    private readonly ForgebaseDbContext _context;

    public RoleRepository(ForgebaseDbContext context) : base(context)
    {
        _context = context;
    }

    public async Task SetAdminAsync(Guid organizationId, Guid userId, bool isAdmin)
    {
        var role = await _context.Roles.SingleAsync(r => r.OrganizationId == null && r.NormalizedName == "ADMIN" && !r.IsDeleted);
        var assignment = await _context.UserRoles.SingleOrDefaultAsync(r => r.OrganizationId == organizationId && r.UserId == userId && r.RoleId == role.Id);
        if (isAdmin && assignment is null)
            _context.UserRoles.Add(new UserRole { OrganizationId = organizationId, UserId = userId, RoleId = role.Id });
        else if (!isAdmin && assignment is not null)
            _context.UserRoles.Remove(assignment);
        await _context.SaveChangesAsync();
    }

    public Task<Role?> GetInOrganizationAsync(Guid organizationId, Guid roleId) =>
        _context.Roles.Include(r => r.RolePermissions).SingleOrDefaultAsync(r => r.Id == roleId && (r.OrganizationId == organizationId || r.OrganizationId == null) && !r.IsDeleted);

    public Task<bool> NameExistsAsync(Guid organizationId, string normalizedName, Guid? exceptId = null) =>
        _context.Roles.AnyAsync(r => (r.OrganizationId == organizationId || r.OrganizationId == null) && r.NormalizedName == normalizedName && r.Id != exceptId);

    public async Task<bool> AllExistAsync(Guid organizationId, IReadOnlyCollection<Guid> roleIds) =>
        await _context.Roles.CountAsync(r => roleIds.Contains(r.Id) && (r.OrganizationId == organizationId || r.OrganizationId == null) && !r.IsDeleted) == roleIds.Count;

    public async Task ReplacePermissionsAsync(Role role, IReadOnlyCollection<Guid> permissionIds)
    {
        var existing = await _context.RolePermissions.Where(x => x.OrganizationId == role.OrganizationId && x.RoleId == role.Id).ToListAsync();
        _context.RolePermissions.RemoveRange(existing.Where(x => !permissionIds.Contains(x.PermissionId)));
        var current = existing.Select(x => x.PermissionId).ToHashSet();
        _context.RolePermissions.AddRange(permissionIds.Where(id => !current.Contains(id)).Select(id => new RolePermission {
            OrganizationId = role.OrganizationId, RoleId = role.Id, PermissionId = id }));
        // Role scalar changes and permission links are saved atomically.
        await _context.SaveChangesAsync();
    }

    public async Task<IReadOnlyList<Guid>> GetUserRolesAsync(Guid organizationId, Guid userId) =>
        await _context.UserRoles.Where(x => x.OrganizationId == organizationId && x.UserId == userId && !x.Role.IsDeleted && (x.Role.OrganizationId == organizationId || x.Role.OrganizationId == null))
            .OrderBy(x => x.RoleId).Select(x => x.RoleId).ToArrayAsync();

    public async Task AssignAsync(Guid organizationId, Guid userId, IReadOnlyCollection<Guid> roleIds)
    {
        var existing = await _context.UserRoles.Where(x => x.OrganizationId == organizationId && x.UserId == userId).ToListAsync();
        var adminIds = await _context.Roles.Where(r => r.OrganizationId == null && r.NormalizedName == "ADMIN").Select(r => r.Id).ToListAsync();
        _context.UserRoles.RemoveRange(existing.Where(x => !roleIds.Contains(x.RoleId) && !adminIds.Contains(x.RoleId)));
        var current = existing.Select(x => x.RoleId).ToHashSet();
        _context.UserRoles.AddRange(roleIds.Where(id => !current.Contains(id)).Select(id => new UserRole {
            OrganizationId = organizationId, UserId = userId, RoleId = id }));
        await _context.SaveChangesAsync();
    }

    public Task<bool> HasRoleAsync(Guid organizationId, Guid userId, string normalizedRole, CancellationToken cancellationToken = default) =>
        _context.UserRoles.AnyAsync(x => x.OrganizationId == organizationId && x.UserId == userId && !x.Role.IsDeleted && (x.Role.OrganizationId == organizationId || x.Role.OrganizationId == null)
            && x.Role.NormalizedName == normalizedRole && (normalizedRole != "ADMIN" || x.Role.OrganizationId == null), cancellationToken);

    public Task<bool> HasPermissionAsync(Guid organizationId, Guid userId, string permission, CancellationToken cancellationToken = default) =>
        _context.UserRoles.AnyAsync(x => x.OrganizationId == organizationId && x.UserId == userId && !x.Role.IsDeleted && !(x.Role.OrganizationId == null && (x.Role.NormalizedName == "ADMIN" || x.Role.NormalizedName == "OWNER")) && (x.Role.OrganizationId == organizationId || x.Role.OrganizationId == null)
            && x.Role.RolePermissions.Any(p => p.OrganizationId == x.Role.OrganizationId && !p.Permission.IsDeleted && p.Permission.Name == permission), cancellationToken);

    public async Task<IReadOnlyList<Guid>> GetPermissionIdsAsync(Guid organizationId, IReadOnlyCollection<Guid> roleIds,
        CancellationToken cancellationToken = default) =>
        await _context.RolePermissions
            .Where(p => roleIds.Contains(p.RoleId) && !p.Role.IsDeleted && !p.Permission.IsDeleted
                && (p.Role.OrganizationId == organizationId || p.Role.OrganizationId == null)
                && p.OrganizationId == p.Role.OrganizationId)
            .Select(p => p.PermissionId).Distinct().ToListAsync(cancellationToken);
}
