using Forgebase.Application.Common.Exceptions;

public class AccessGuardService : IAccessGuardService
{
    private readonly ISessionRepository _sessionRepository;
    private readonly IOrganizationMembershipRepository _membershipRepository;
    private readonly IOrganizationRepository _organizationRepository;
    private readonly IUserRepository _userRepository;
    private readonly IRoleRepository _roleRepository;
    private readonly IPermissionRepository _permissionRepository;

    public AccessGuardService(ISessionRepository sessionRepository, IOrganizationMembershipRepository membershipRepository,
        IOrganizationRepository organizationRepository, IUserRepository userRepository,
        IRoleRepository roleRepository, IPermissionRepository permissionRepository)
    {
        _sessionRepository = sessionRepository;
        _membershipRepository = membershipRepository;
        _organizationRepository = organizationRepository;
        _userRepository = userRepository;
        _roleRepository = roleRepository;
        _permissionRepository = permissionRepository;
    }

    public async Task<bool> HasAccessAsync(Guid userId, Guid sessionId, string? role, string? permission,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await RequireAccessAsync(userId, sessionId, role, permission, cancellationToken);
            return true;
        }
        catch (ForbiddenException) { return false; }
    }

    public async Task<Guid> RequireAccessAsync(Guid userId, Guid sessionId, string? role, string? permission,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(role) && string.IsNullOrWhiteSpace(permission)) throw new ForbiddenException();
        var organizationId = await RequireMembershipAsync(userId, sessionId, cancellationToken);
        if (await HasRoleOrPermissionAsync(organizationId, userId, role, permission, cancellationToken)) return organizationId;
        throw new ForbiddenException();
    }

    public async Task<Guid> RequireMembershipAsync(Guid userId, Guid sessionId, CancellationToken cancellationToken = default)
    {
        var session = await _sessionRepository.GetByIdAsync(sessionId);
        if (session is null || session.UserId != userId || session.IsDeleted || session.RevokedAtUtc != null
            || session.ExpiresAtUtc <= DateTime.UtcNow || session.OrganizationId is not Guid organizationId)
            throw new ForbiddenException();
        var user = await _userRepository.GetByIdAsync(userId);
        var organization = await _organizationRepository.GetByIdAsync(organizationId);
        var membership = await _membershipRepository.GetMembershipAsync(userId, organizationId, cancellationToken);
        if (user is null || user.IsDeleted || organization is null || organization.IsDeleted || membership is null
            || membership.IsDeleted || membership.Status != OrganizationMembershipStatusEnum.Active)
            throw new ForbiddenException();
        return organizationId;
    }

    public async Task<bool> HasRoleOrPermissionAsync(Guid organizationId, Guid userId, string? role, string? permission,
        CancellationToken cancellationToken = default)
    {
        // Admin access is scoped to the active organization.
        if (await _roleRepository.HasRoleAsync(organizationId, userId, "ADMIN", cancellationToken)) return true;

        if (!string.IsNullOrWhiteSpace(role))
        {
            var normalizedRole = role.Trim().ToUpperInvariant();
            if (normalizedRole != "OWNER" && await _roleRepository.HasRoleAsync(organizationId, userId, normalizedRole, cancellationToken))
                return true;
        }
        if (!string.IsNullOrWhiteSpace(permission))
        {
            var name = permission.Trim().ToLowerInvariant();
            if (await _permissionRepository.HasPermissionAsync(organizationId, userId, name, cancellationToken))
                return true;
            if (await _roleRepository.HasPermissionAsync(organizationId, userId, name, cancellationToken))
                return true;
        }
        return false;
    }

    public async Task EnsureCanChangePermissionsAsync(Guid organizationId, Guid actorId, Guid targetUserId,
        IReadOnlyCollection<Guid> permissionIds, CancellationToken cancellationToken = default)
    {
        if (await IsAdminAsync(organizationId, actorId, cancellationToken)) return;
        EnsureNotSelf(actorId, targetUserId);
        var current = await _permissionRepository.GetUserPermissionsAsync(organizationId, targetUserId);
        await EnsureHeldAsync(organizationId, actorId, SymmetricDifference(current, permissionIds), cancellationToken);
    }

    public async Task EnsureCanChangeRolesAsync(Guid organizationId, Guid actorId, Guid targetUserId,
        IReadOnlyCollection<Guid> roleIds, CancellationToken cancellationToken = default)
    {
        if (await IsAdminAsync(organizationId, actorId, cancellationToken)) return;
        EnsureNotSelf(actorId, targetUserId);
        var current = await _roleRepository.GetUserRolesAsync(organizationId, targetUserId);
        var changedRoles = SymmetricDifference(current, roleIds);
        if (changedRoles.Count == 0) return;
        var permissions = await _roleRepository.GetPermissionIdsAsync(organizationId, changedRoles, cancellationToken);
        await EnsureHeldAsync(organizationId, actorId, permissions, cancellationToken);
    }

    public async Task EnsureCanDelegateAsync(Guid organizationId, Guid actorId, IReadOnlyCollection<Guid> changedPermissionIds,
        CancellationToken cancellationToken = default)
    {
        if (await IsAdminAsync(organizationId, actorId, cancellationToken)) return;
        await EnsureHeldAsync(organizationId, actorId, changedPermissionIds, cancellationToken);
    }

    private Task<bool> IsAdminAsync(Guid organizationId, Guid userId, CancellationToken cancellationToken) =>
        _roleRepository.HasRoleAsync(organizationId, userId, "ADMIN", cancellationToken);

    private static void EnsureNotSelf(Guid actorId, Guid targetUserId)
    {
        if (actorId == targetUserId)
            throw new BadRequestException("SelfAccessChangeNotAllowed", "You can't change your own roles or permissions. Ask an admin.");
    }

    private async Task EnsureHeldAsync(Guid organizationId, Guid actorId, IReadOnlyCollection<Guid> permissionIds,
        CancellationToken cancellationToken)
    {
        if (permissionIds.Count == 0) return;
        var held = await _permissionRepository.GetEffectivePermissionIdsAsync(organizationId, actorId, cancellationToken);
        if (permissionIds.Any(id => !held.Contains(id)))
            throw new BadRequestException("PermissionDelegationNotAllowed",
                "You can only grant or remove permissions that you hold yourself.");
    }

    private static IReadOnlyList<Guid> SymmetricDifference(IEnumerable<Guid> before, IEnumerable<Guid> after)
    {
        var set = new HashSet<Guid>(before);
        set.SymmetricExceptWith(after);
        return set.ToArray();
    }
}
