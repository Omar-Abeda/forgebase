using Forgebase.Application.Common.Exceptions;
using Forgebase.Application.Common.Queries;
using Forgebase.Domain.Entities;

public class RoleService : IRoleService
{
    private readonly IRoleRepository _roleRepository;
    private readonly IPermissionRepository _permissionRepository;
    private readonly IOrganizationMembershipRepository _membershipRepository;
    private readonly IAccessGuardService _accessGuardService;

    public RoleService(IRoleRepository roleRepository, IPermissionRepository permissionRepository,
        IOrganizationMembershipRepository membershipRepository, IAccessGuardService accessGuardService)
    {
        _roleRepository = roleRepository;
        _permissionRepository = permissionRepository;
        _membershipRepository = membershipRepository;
        _accessGuardService = accessGuardService;
    }

    public async Task<PageResult<OrganizationMemberDto>> ListMembersAsync(Guid userId, Guid sessionId, int page, int pageSize)
    {
        var organizationId = await _accessGuardService.RequireAccessAsync(userId, sessionId, "Admin", PermissionNames.MembersRead);
        var result = await _membershipRepository.PaginateDataAsync(new QueryParameters { Page = page, PageSize = pageSize },
            predicate: m => m.OrganizationId == organizationId && m.Status == OrganizationMembershipStatusEnum.Active && !m.OrgUser.IsDeleted,
            includes: m => m.OrgUser);
        return new PageResult<OrganizationMemberDto> {
            Page = result.Page, PageSize = result.PageSize, TotalCount = result.TotalCount,
            Data = result.Data.Select(m => new OrganizationMemberDto(m.OrgUserId, m.OrgUser.FirstName, m.OrgUser.LastName, m.OrgUser.Email, m.IsOwner)).ToArray()
        };
    }

    public async Task<PageResult<RoleDto>> ListAsync(Guid userId, Guid sessionId, int page, int pageSize)
    {
        var organizationId = await _accessGuardService.RequireAccessAsync(userId, sessionId, "Admin", PermissionNames.RolesRead);
        var result = await _roleRepository.PaginateDataAsync(new QueryParameters
        {
            Page = page,
            PageSize = pageSize,
            SortBy = nameof(Role.Name),
            SortDirection = SortDirection.Asc
        }, predicate: role => role.OrganizationId == organizationId || role.OrganizationId == null,
            includes: role => role.RolePermissions.Where(p => !p.Permission.IsDeleted));
        return new PageResult<RoleDto>
        {
            Page = result.Page,
            PageSize = result.PageSize,
            TotalCount = result.TotalCount,
            Data = result.Data.Select(Map).ToArray()
        };
    }

    public async Task<RoleDto> GetAsync(Guid userId, Guid sessionId, Guid roleId)
    {
        var organizationId = await _accessGuardService.RequireAccessAsync(userId, sessionId, "Admin", PermissionNames.RolesRead);
        return Map(await GetRoleAsync(organizationId, roleId));
    }

    public async Task<RoleDto> CreateAsync(Guid userId, Guid sessionId, SaveRoleDto request)
    {
        var organizationId = await _accessGuardService.RequireAccessAsync(userId, sessionId, "Admin", PermissionNames.RolesManage);
        var (name, permissionIds) = await ValidateAsync(organizationId, request);
        await _accessGuardService.EnsureCanDelegateAsync(organizationId, userId, permissionIds);
        var role = new Role {
            OrganizationId = organizationId, Name = name, NormalizedName = name.ToUpperInvariant(), Description = request.Description?.Trim(),
            RolePermissions = permissionIds.Select(id => new RolePermission { OrganizationId = organizationId, PermissionId = id }).ToList()
        };
        await _roleRepository.AddAsync(role);
        return Map(role);
    }

    public async Task<RoleDto> UpdateAsync(Guid userId, Guid sessionId, Guid roleId, SaveRoleDto request)
    {
        var organizationId = await _accessGuardService.RequireAccessAsync(userId, sessionId, "Admin", PermissionNames.RolesManage);
        var role = await GetRoleAsync(organizationId, roleId);
        EnsureEditable(role);
        var (name, permissionIds) = await ValidateAsync(organizationId, request, roleId);
        var previous = RolePermissionIds(role);
        await _accessGuardService.EnsureCanDelegateAsync(organizationId, userId,
            previous.Except(permissionIds).Concat(permissionIds.Except(previous)).ToArray());
        role.Name = name;
        role.NormalizedName = name.ToUpperInvariant();
        role.Description = request.Description?.Trim();
        role.UpdatedAt = DateTime.UtcNow;
        await _roleRepository.ReplacePermissionsAsync(role, permissionIds);
        return new RoleDto(role.Id, role.OrganizationId, role.Name, role.Description, permissionIds);
    }

    public async Task DeleteAsync(Guid userId, Guid sessionId, Guid roleId)
    {
        var organizationId = await _accessGuardService.RequireAccessAsync(userId, sessionId, "Admin", PermissionNames.RolesManage);
        var role = await GetRoleAsync(organizationId, roleId);
        EnsureEditable(role);
        // Deleting a role revokes its permissions from every holder.
        await _accessGuardService.EnsureCanDelegateAsync(organizationId, userId, RolePermissionIds(role));
        role.IsDeleted = true;
        role.DeletedAt = role.UpdatedAt = DateTime.UtcNow;
        await _roleRepository.UpdateAsync(role);
    }

    public async Task<IReadOnlyList<Guid>> GetUserRolesAsync(Guid userId, Guid sessionId, Guid targetUserId)
    {
        var organizationId = await _accessGuardService.RequireAccessAsync(userId, sessionId, "Admin", PermissionNames.RolesRead);
        await EnsureMemberAsync(organizationId, targetUserId);
        return await _roleRepository.GetUserRolesAsync(organizationId, targetUserId);
    }

    public async Task AssignAsync(Guid userId, Guid sessionId, Guid targetUserId, AssignRolesDto request)
    {
        var organizationId = await _accessGuardService.RequireAccessAsync(userId, sessionId, "Admin", PermissionNames.RolesAssign);
        await EnsureMemberAsync(organizationId, targetUserId);
        var ids = request.RoleIds.Distinct().ToArray();
        if (!await _roleRepository.AllExistAsync(organizationId, ids))
            throw new BadRequestException("InvalidRoles", "One or more roles are unavailable in this organization.");
        foreach (var id in ids)
        {
            var role = await GetRoleAsync(organizationId, id);
            if (role.NormalizedName == "ADMIN") throw new BadRequestException("ReservedRole", "Use the admin promotion endpoint to assign the Admin role.");
        }
        await _accessGuardService.EnsureCanChangeRolesAsync(organizationId, userId, targetUserId, ids);
        await _roleRepository.AssignAsync(organizationId, targetUserId, ids);
    }

    public Task PromoteAdminAsync(Guid userId, Guid sessionId, Guid targetUserId) =>
        SetAdminAsync(userId, sessionId, targetUserId, true);

    public Task DemoteAdminAsync(Guid userId, Guid sessionId, Guid targetUserId) =>
        SetAdminAsync(userId, sessionId, targetUserId, false);

    private async Task SetAdminAsync(Guid userId, Guid sessionId, Guid targetUserId, bool isAdmin)
    {
        var organizationId = await _accessGuardService.RequireAccessAsync(userId, sessionId, "Admin", null);
        var membership = await _membershipRepository.GetMembershipAsync(userId, organizationId);
        if (membership?.IsOwner != true) throw new ForbiddenException();
        if (!isAdmin && userId == targetUserId)
            throw new BadRequestException("SelfDemotionNotAllowed", "You cannot remove your own admin access.");
        await EnsureMemberAsync(organizationId, targetUserId);
        await _roleRepository.SetAdminAsync(organizationId, targetUserId, isAdmin);
    }

    private async Task<(string Name, Guid[] PermissionIds)> ValidateAsync(Guid organizationId, SaveRoleDto request, Guid? exceptId = null)
    {
        var name = request.Name.Trim();
        if (string.IsNullOrWhiteSpace(name) || name.Length > 100 || name.Equals("Admin", StringComparison.OrdinalIgnoreCase))
            throw new BadRequestException("InvalidRoleName", "Choose a non-empty role name other than the reserved Admin role.");
        if (await _roleRepository.NameExistsAsync(organizationId, name.ToUpperInvariant(), exceptId))
            throw new BadRequestException("RoleNameExists", "This role name is already reserved or in use.");
        var ids = request.PermissionIds.Distinct().ToArray();
        if (!await _permissionRepository.AllExistAsync(ids))
            throw new BadRequestException("InvalidPermissions", "One or more permission IDs are invalid.");
        return (name, ids);
    }

    private async Task<Role> GetRoleAsync(Guid organizationId, Guid roleId) =>
        await _roleRepository.GetInOrganizationAsync(organizationId, roleId)
            ?? throw new NotFoundException("RoleNotFound", "Role not found.");

    private static void EnsureEditable(Role role)
    {
        if (role.OrganizationId is null)
            throw new BadRequestException("SystemRoleReadOnly", "System roles cannot be changed through the API.");
    }

    private async Task EnsureMemberAsync(Guid organizationId, Guid userId)
    {
        var member = await _membershipRepository.GetMembershipAsync(userId, organizationId);
        if (member is null || member.IsDeleted || member.Status != OrganizationMembershipStatusEnum.Active)
            throw new BadRequestException("MemberNotFound", "The target user must be an active member of this organization.");
    }

    private static Guid[] RolePermissionIds(Role role) =>
        role.RolePermissions.Where(p => p.OrganizationId == role.OrganizationId).Select(p => p.PermissionId).ToArray();

    private static RoleDto Map(Role role) => new(role.Id, role.OrganizationId, role.Name, role.Description,
        role.RolePermissions.Where(p => p.OrganizationId == role.OrganizationId).Select(p => p.PermissionId).ToArray());
}
