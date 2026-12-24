using Forgebase.Application.Common.Exceptions;
using Forgebase.Application.Common.Queries;

public class OrganizationMemberService : IOrganizationMemberService
{
    private readonly IAccessGuardService _access;
    private readonly IMembershipLifecycleRepository _lifecycle;
    private readonly IOrganizationMembershipRepository _members;
    private readonly IRoleRepository _roles;

    public OrganizationMemberService(IAccessGuardService access, IMembershipLifecycleRepository lifecycle,
        IOrganizationMembershipRepository members, IRoleRepository roles)
    {
        _access = access;
        _lifecycle = lifecycle;
        _members = members;
        _roles = roles;
    }

    private async Task AuthorizeAsync(Guid actor, Guid session, Guid organization, string permission)
    {
        if (await _access.RequireAccessAsync(actor, session, "Admin", permission) != organization)
            throw new ForbiddenException();
    }

    public async Task<PageResult<MemberDetailsDto>> ListAsync(Guid actor, Guid session, Guid organization, int page, int pageSize)
    {
        await AuthorizeAsync(actor, session, organization, PermissionNames.MembersRead);
        return await _lifecycle.ListAsync(organization, page, pageSize);
    }

    public async Task ChangeRoleAsync(Guid actor, Guid session, Guid organization, Guid user, AssignRolesDto request)
    {
        await AuthorizeAsync(actor, session, organization, PermissionNames.MembersRoleChange);
        var member = await _members.GetMembershipAsync(user, organization);
        if (member is null || member.IsDeleted || member.Status != OrganizationMembershipStatusEnum.Active)
            throw new BadRequestException("InactiveMember", "The target must be an active member.");
        var ids = request.RoleIds.Distinct().ToArray();
        if (!await _roles.AllExistAsync(organization, ids))
            throw new BadRequestException("InvalidRoles", "One or more roles are unavailable in this organization.");
        foreach (var id in ids)
            if ((await _roles.GetInOrganizationAsync(organization, id))?.NormalizedName == "ADMIN")
                throw new BadRequestException("ReservedRole", "Use the owner-only admin promotion endpoint.");
        await _access.EnsureCanChangeRolesAsync(organization, actor, user, ids);
        await _roles.AssignAsync(organization, user, ids);
    }

    public async Task ChangeStatusAsync(Guid actor, Guid session, Guid organization, Guid user, OrganizationMembershipStatusEnum status)
    {
        var permission = status switch {
            OrganizationMembershipStatusEnum.Active => PermissionNames.MembersReactivate,
            OrganizationMembershipStatusEnum.Suspended => PermissionNames.MembersDeactivate,
            OrganizationMembershipStatusEnum.Removed => PermissionNames.MembersRemove,
            _ => throw new BadRequestException("InvalidStatus", "Unsupported membership transition.")
        };
        await AuthorizeAsync(actor, session, organization, permission);
        await _lifecycle.ChangeStatusAsync(organization, user, actor, status);
    }
}
