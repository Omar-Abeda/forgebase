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
}
