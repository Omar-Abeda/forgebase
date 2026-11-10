using Forgebase.Application.Interfaces.Repositories;
using Forgebase.Domain.Entities;

public interface ISessionRepository : IRepository<Session>
{
    
    Task<Session?> GetByRefreshTokenHashAsync(
    string hash,
    CancellationToken cancellationToken = default);

    Task<bool> TryRotateRefreshTokenAsync(
    Guid sessionId,
    string oldHash,
    string newHash,
    DateTime now,
    CancellationToken cancellationToken = default);


    Task<List<Session>> GetActiveSessionsByUserIdAsync(
    Guid userId,
    CancellationToken cancellationToken = default);

    Task<int> RevokeActiveSessionsByUserIdAsync(
    Guid userId,
    CancellationToken cancellationToken = default);

    Task<bool> TryTouchActiveSessionAsync(
    Guid userId,
    Guid sessionId,
    DateTime now,
    DateTime inactivityCutoff,
    CancellationToken cancellationToken = default);
}
