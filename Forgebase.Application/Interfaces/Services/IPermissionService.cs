using Forgebase.Application.Common.Queries;

public interface IPermissionService
{
    Task<PageResult<PermissionDto>> ListAsync(Guid userId, Guid sessionId, int page, int pageSize);
    Task<IReadOnlyList<Guid>> GetUserPermissionsAsync(Guid userId, Guid sessionId, Guid targetUserId);
    Task AssignAsync(Guid userId, Guid sessionId, Guid targetUserId, AssignPermissionsDto request);
}
