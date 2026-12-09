using Forgebase.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Forgebase.Test.Repositories;

public class OrganizationInvitationExpirationTests
{
    [Fact]
    public async Task Sweep_OnlyExpiresOverduePendingAndIsRepeatable()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:;Foreign Keys=False");
        await connection.OpenAsync();
        await using var db = new ForgebaseDbContext(new DbContextOptionsBuilder<ForgebaseDbContext>()
            .UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        var now = DateTime.UtcNow;
        var originalUpdate = now.AddDays(-2);
        var invitations = new[]
        {
            Invitation(InvitationStatusEnum.Pending, now.AddSeconds(-1)),
            Invitation(InvitationStatusEnum.Pending, now),
            Invitation(InvitationStatusEnum.Pending, now.AddMinutes(1)),
            Invitation(InvitationStatusEnum.Accepted, now.AddDays(-1)),
            Invitation(InvitationStatusEnum.Declined, now.AddDays(-1)),
            Invitation(InvitationStatusEnum.Revoked, now.AddDays(-1)),
            Invitation(InvitationStatusEnum.Expired, now.AddDays(-1)),
            Invitation(InvitationStatusEnum.Pending, now.AddDays(-1), true)
        };
        db.AddRange(invitations);
        await db.SaveChangesAsync();
        var repository = new OrganizationInvitationRepository(db);

        Assert.Equal(2, await repository.ExpirePendingAsync(now));
        Assert.Equal(0, await repository.ExpirePendingAsync(now));
        db.ChangeTracker.Clear();
        for (var index = 0; index < invitations.Length; index++)
        {
            var saved = await db.Set<OrganizationInvitation>().FindAsync(invitations[index].Id);
            Assert.NotNull(saved);
            Assert.Equal(index < 2 ? InvitationStatusEnum.Expired : invitations[index].Status, saved.Status);
            Assert.Equal(index < 2 ? now : originalUpdate, saved.UpdatedAt);
            Assert.Equal(invitations[index].ExpiresAtUtc, saved.ExpiresAtUtc);
            Assert.Null(saved.RespondedAtUtc);
        }

        OrganizationInvitation Invitation(InvitationStatusEnum status, DateTime expiry, bool deleted = false) => new()
        {
            Id = Guid.NewGuid(), OrganizationId = Guid.NewGuid(), InvitedByUserId = Guid.NewGuid(),
            Email = "invitee@example.com", TokenHash = Guid.NewGuid().ToString(), Status = status,
            ExpiresAtUtc = expiry, LastSentAtUtc = originalUpdate, UpdatedAt = originalUpdate, IsDeleted = deleted
        };
    }
}
