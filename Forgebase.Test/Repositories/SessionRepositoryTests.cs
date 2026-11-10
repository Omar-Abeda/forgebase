using Forgebase.Domain.Entities;
using Forgebase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Forgebase.Test.Repositories;

public class SessionRepositoryTests
{
    [Theory]
    [InlineData("active", true)]
    [InlineData("expired", false)]
    [InlineData("revoked", false)]
    [InlineData("unknown", false)]
    public async Task RefreshLookup_ReturnsOnlyMatchingUnexpiredUnrevokedSession(string state, bool expected)
    {
        await using var db = CreateDb();
        var session = CreateSession(Guid.NewGuid());
        if (state == "expired") session.ExpiresAtUtc = DateTime.UtcNow.AddMinutes(-1);
        if (state == "revoked") session.RevokedAtUtc = DateTime.UtcNow.AddMinutes(-1);
        db.Sessions.Add(session);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var result = await new SessionRepository(db).GetByRefreshTokenHashAsync(
            state == "unknown" ? "unknown" : session.RefreshTokenHash);

        Assert.Equal(expected, result is not null);
        if (expected) Assert.Equal(session.Id, result!.Id);
        Assert.Empty(db.ChangeTracker.Entries<Session>());
    }

    [Fact]
    public async Task ActiveSessions_ExcludesExpiredRevokedAndOtherUsersSessions()
    {
        await using var db = CreateDb();
        var userId = Guid.NewGuid();
        var active = CreateSession(userId);
        var expired = CreateSession(userId);
        expired.ExpiresAtUtc = DateTime.UtcNow.AddMinutes(-1);
        var revoked = CreateSession(userId);
        revoked.RevokedAtUtc = DateTime.UtcNow;
        db.Sessions.AddRange(active, expired, revoked, CreateSession(Guid.NewGuid()));
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var result = await new SessionRepository(db).GetActiveSessionsByUserIdAsync(userId);

        Assert.Equal(active.Id, Assert.Single(result).Id);
        Assert.Empty(await new SessionRepository(db).GetActiveSessionsByUserIdAsync(Guid.NewGuid()));
    }

    private static ForgebaseDbContext CreateDb() => new(new DbContextOptionsBuilder<ForgebaseDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static Session CreateSession(Guid userId) => new()
    {
        Id = Guid.NewGuid(), UserId = userId,
        RefreshTokenHash = Guid.NewGuid().ToString(), ExpiresAtUtc = DateTime.UtcNow.AddDays(1)
    };
}
