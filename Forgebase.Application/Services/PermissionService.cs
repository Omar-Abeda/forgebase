using Forgebase.Domain.Entities;
using Forgebase.Application.Common.Exceptions;
using Forgebase.Application.Common.Queries;

public class PermissionService : IPermissionService
{
    private readonly IPermissionRepository _permissionRepository;
    private readonly IOrganizationMembershipRepository _membershipRepository;
    private readonly IAccessGuardService _accessGuardService;

    public PermissionService(IPermissionRepository permissionRepository,
        IOrganizationMembershipRepository membershipRepository, IAccessGuardService accessGuardService)
    {
        _permissionRepository = permissionRepository;
        _membershipRepository = membershipRepository;
        _accessGuardService = accessGuardService;
    }

    public async Task<PageResult<PermissionDto>> ListAsync(Guid userId, Guid sessionId, int page, int pageSize)
    {
        await _accessGuardService.RequireAccessAsync(userId, sessionId, "Admin", PermissionNames.PermissionsRead);
        var result = await _permissionRepository.PaginateDataAsync(new QueryParameters
        {
            Page = page,
            PageSize = pageSize,
            SortBy = nameof(Permission.Name),
            SortDirection = SortDirection.Asc
        });
        return new PageResult<PermissionDto>
        {
            Page = result.Page,
            PageSize = result.PageSize,
            TotalCount = result.TotalCount,
            Data = result.Data.Select(p => new PermissionDto(p.Id, p.Name, p.Description)).ToArray()
        };
    }

    public async Task<IReadOnlyList<Guid>> GetUserPermissionsAsync(Guid userId, Guid sessionId, Guid targetUserId)
    {
        var organizationId = await _accessGuardService.RequireAccessAsync(userId, sessionId, "Admin", PermissionNames.PermissionsRead);
        await EnsureMemberAsync(organizationId, targetUserId);
        return await _permissionRepository.GetUserPermissionsAsync(organizationId, targetUserId);
    }

    public async Task AssignAsync(Guid userId, Guid sessionId, Guid targetUserId, AssignPermissionsDto request)
    {
        var organizationId = await _accessGuardService.RequireAccessAsync(userId, sessionId, "Admin", PermissionNames.PermissionsAssign);
        await EnsureMemberAsync(organizationId, targetUserId);
        var ids = request.PermissionIds.Distinct().ToArray();
        if (!await _permissionRepository.AllExistAsync(ids))
            throw new BadRequestException("InvalidPermissions", "One or more permission IDs are invalid.");
        await _accessGuardService.EnsureCanChangePermissionsAsync(organizationId, userId, targetUserId, ids);
        await _permissionRepository.AssignAsync(organizationId, targetUserId, ids);
    }

    private async Task EnsureMemberAsync(Guid organizationId, Guid userId)
    {
        var member = await _membershipRepository.GetMembershipAsync(userId, organizationId);
        if (member is null || member.IsDeleted || member.Status != OrganizationMembershipStatusEnum.Active)
            throw new BadRequestException("MemberNotFound", "The target user must be an active member of this organization.");
    }
}
