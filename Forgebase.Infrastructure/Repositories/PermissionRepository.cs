using Forgebase.Domain.Entities;
using Forgebase.Infrastructure.Persistence;
using Forgebase.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;

public class PermissionRepository : Repository<Permission>, IPermissionRepository
{
    private readonly ForgebaseDbContext _context;

    public PermissionRepository(ForgebaseDbContext context) : base(context)
    {
        _context = context;
    }

    public async Task<bool> AllExistAsync(IReadOnlyCollection<Guid> permissionIds) =>
        await _context.Permissions.CountAsync(p => permissionIds.Contains(p.Id) && !p.IsDeleted) == permissionIds.Count;

    public async Task<IReadOnlyList<Guid>> GetUserPermissionsAsync(Guid organizationId, Guid userId) =>
        await _context.UserPermissions.Where(x => x.OrganizationId == organizationId && x.UserId == userId && !x.Permission.IsDeleted)
            .OrderBy(x => x.PermissionId).Select(x => x.PermissionId).ToArrayAsync();

    public async Task AssignAsync(Guid organizationId, Guid userId, IReadOnlyCollection<Guid> permissionIds)
    {
        var existing = await _context.UserPermissions.Where(x => x.OrganizationId == organizationId && x.UserId == userId).ToListAsync();
        _context.UserPermissions.RemoveRange(existing.Where(x => !permissionIds.Contains(x.PermissionId)));
        var current = existing.Select(x => x.PermissionId).ToHashSet();
        _context.UserPermissions.AddRange(permissionIds.Where(id => !current.Contains(id)).Select(id => new UserPermission {
            OrganizationId = organizationId, UserId = userId, PermissionId = id }));
        await _context.SaveChangesAsync();
    }

    public Task<bool> HasPermissionAsync(Guid organizationId, Guid userId, string permission, CancellationToken cancellationToken = default) =>
        _context.UserPermissions.AnyAsync(x => x.OrganizationId == organizationId && x.UserId == userId
            && !x.Permission.IsDeleted && x.Permission.Name == permission, cancellationToken);
}
