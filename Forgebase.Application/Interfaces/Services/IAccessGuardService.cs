public interface IAccessGuardService
{
    Task<bool> HasAccessAsync(Guid userId, Guid sessionId, string? role, string? permission,
        CancellationToken cancellationToken = default);
    Task<Guid> RequireAccessAsync(Guid userId, Guid sessionId, string? role, string? permission,
        CancellationToken cancellationToken = default);

    // Validates the session's current organization and the caller's active membership in it,
    // without requiring a role or permission. Returns the session organization.
    Task<Guid> RequireMembershipAsync(Guid userId, Guid sessionId, CancellationToken cancellationToken = default);

    // Admin, the given role (never OWNER) or the given permission, in the organization. Call only
    // after RequireMembershipAsync has validated current membership.
    Task<bool> HasRoleOrPermissionAsync(Guid organizationId, Guid userId, string? role, string? permission,
        CancellationToken cancellationToken = default);

    // Delegation: an admin may grant or revoke anything. Anyone else may only grant or revoke
    // permissions they currently hold themselves (directly or through roles), and may never change
    // their own roles or direct permissions. These close the self-escalation paths through
    // permissions.assign, roles.assign, members.role.change and roles.manage.
    Task EnsureCanChangePermissionsAsync(Guid organizationId, Guid actorId, Guid targetUserId,
        IReadOnlyCollection<Guid> permissionIds, CancellationToken cancellationToken = default);
    Task EnsureCanChangeRolesAsync(Guid organizationId, Guid actorId, Guid targetUserId,
        IReadOnlyCollection<Guid> roleIds, CancellationToken cancellationToken = default);
    Task EnsureCanDelegateAsync(Guid organizationId, Guid actorId, IReadOnlyCollection<Guid> changedPermissionIds,
        CancellationToken cancellationToken = default);
}
