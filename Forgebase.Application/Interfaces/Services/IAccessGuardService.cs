public interface IAccessGuardService
{
    Task<bool> HasAccessAsync(Guid userId, Guid sessionId, string? role, string? permission,
        CancellationToken cancellationToken = default);
    Task<Guid> RequireAccessAsync(Guid userId, Guid sessionId, string? role, string? permission,
        CancellationToken cancellationToken = default);
}
