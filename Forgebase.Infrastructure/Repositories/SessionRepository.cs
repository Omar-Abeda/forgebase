using Forgebase.Domain.Entities;
using Forgebase.Infrastructure.Persistence;
using Forgebase.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;

public class SessionRepository : Repository<Session>, ISessionRepository
{

    private readonly ForgebaseDbContext _context;

    public SessionRepository(ForgebaseDbContext dbContext) : base(dbContext)
    {
        _context = dbContext;
    }


    public async Task<Session?> GetByRefreshTokenHashAsync(
     string hash,
     CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;

        return await _context.Sessions
            .AsNoTracking()
            .SingleOrDefaultAsync(
                s => s.RefreshTokenHash == hash
                    && s.RevokedAtUtc == null
                    && s.ExpiresAtUtc > now,
                cancellationToken);
    }


    public async Task<bool> TryRotateRefreshTokenAsync(
    Guid sessionId,
    string oldHash,
    string newHash,
    DateTime now,
    CancellationToken cancellationToken = default)
    {
        var inactivityCutoff = now.AddDays(-30);

        var affectedRows = await _context.Sessions
            .Where(s =>
                s.Id == sessionId &&
                s.RefreshTokenHash == oldHash &&
                s.RevokedAtUtc == null &&
                s.ExpiresAtUtc > now &&
                s.LastSeenAtUtc > inactivityCutoff &&
                _context.Users.Any(u =>
                    u.Id == s.UserId &&
                    !u.IsDeleted &&
                    u.IsVerified))
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(s => s.RefreshTokenHash, newHash)
                    .SetProperty(s => s.LastSeenAtUtc, now),
                cancellationToken);

        return affectedRows == 1;
    }



    public async Task<List<Session>> GetActiveSessionsByUserIdAsync(
    Guid userId,
    CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;

        return await _context.Sessions
            .Where(s => s.UserId == userId
                && s.RevokedAtUtc == null
                && s.ExpiresAtUtc > now)
            .ToListAsync(cancellationToken);
    }

    public async Task<int> RevokeActiveSessionsByUserIdAsync(
    Guid userId,
    CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;

        return await _context.Sessions
            .Where(s => s.UserId == userId
                && s.RevokedAtUtc == null
                && s.ExpiresAtUtc > now)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(s => s.RevokedAtUtc, now),
                cancellationToken);
    }


    public async Task<bool> TryTouchActiveSessionAsync(
    Guid userId,
    Guid sessionId,
    DateTime now,
    DateTime inactivityCutoff,
    CancellationToken cancellationToken = default)
    {
        var affectedRows = await _context.Sessions
            .Where(s =>
                s.Id == sessionId &&
                s.UserId == userId &&
                s.RevokedAtUtc == null &&
                s.ExpiresAtUtc > now &&
                s.LastSeenAtUtc > inactivityCutoff &&
                !s.User.IsDeleted &&
                s.User.IsVerified)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(
                    s => s.LastSeenAtUtc,
                    s => s.LastSeenAtUtc < now
                        ? now
                        : s.LastSeenAtUtc),
                cancellationToken);

        return affectedRows == 1;
    }


}
