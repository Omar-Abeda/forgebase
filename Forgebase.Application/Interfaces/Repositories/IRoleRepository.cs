using Forgebase.Application.Interfaces.Repositories;
using Forgebase.Domain.Entities;

public interface IRoleRepository : IRepository<Role>
{
    Task SetAdminAsync(Guid organizationId, Guid userId, bool isAdmin);
    Task<Role?> GetInOrganizationAsync(Guid organizationId, Guid roleId);
    Task<bool> NameExistsAsync(Guid organizationId, string normalizedName, Guid? exceptId = null);
    Task<bool> AllExistAsync(Guid organizationId, IReadOnlyCollection<Guid> roleIds);
    Task ReplacePermissionsAsync(Role role, IReadOnlyCollection<Guid> permissionIds);
    Task<IReadOnlyList<Guid>> GetUserRolesAsync(Guid organizationId, Guid userId);
    Task AssignAsync(Guid organizationId, Guid userId, IReadOnlyCollection<Guid> roleIds);
    Task<bool> HasRoleAsync(Guid organizationId, Guid userId, string normalizedRole, CancellationToken cancellationToken = default);
    Task<bool> HasPermissionAsync(Guid organizationId, Guid userId, string permission, CancellationToken cancellationToken = default);
    // The distinct permissions granted by any of the given roles in this organization.
    Task<IReadOnlyList<Guid>> GetPermissionIdsAsync(Guid organizationId, IReadOnlyCollection<Guid> roleIds, CancellationToken cancellationToken = default);
}
