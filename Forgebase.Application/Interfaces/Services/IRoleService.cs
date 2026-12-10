using Forgebase.Application.Common.Queries;

public interface IRoleService
{
    Task PromoteAdminAsync(Guid userId, Guid sessionId, Guid targetUserId);
    Task DemoteAdminAsync(Guid userId, Guid sessionId, Guid targetUserId);
    Task<PageResult<OrganizationMemberDto>> ListMembersAsync(Guid userId, Guid sessionId, int page, int pageSize);
    Task<PageResult<RoleDto>> ListAsync(Guid userId, Guid sessionId, int page, int pageSize);
    Task<RoleDto> GetAsync(Guid userId, Guid sessionId, Guid roleId);
    Task<RoleDto> CreateAsync(Guid userId, Guid sessionId, SaveRoleDto request);
    Task<RoleDto> UpdateAsync(Guid userId, Guid sessionId, Guid roleId, SaveRoleDto request);
    Task DeleteAsync(Guid userId, Guid sessionId, Guid roleId);
    Task<IReadOnlyList<Guid>> GetUserRolesAsync(Guid userId, Guid sessionId, Guid targetUserId);
    Task AssignAsync(Guid userId, Guid sessionId, Guid targetUserId, AssignRolesDto request);
}
