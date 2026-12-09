using Forgebase.Application.Interfaces.Repositories;
using Forgebase.Domain.Entities;

public interface IPermissionRepository : IRepository<Permission>
{
    Task<bool> AllExistAsync(IReadOnlyCollection<Guid> permissionIds);
    Task<IReadOnlyList<Guid>> GetUserPermissionsAsync(Guid organizationId, Guid userId);
    Task AssignAsync(Guid organizationId, Guid userId, IReadOnlyCollection<Guid> permissionIds);
    Task<bool> HasPermissionAsync(Guid organizationId, Guid userId, string permission, CancellationToken cancellationToken = default);
}
