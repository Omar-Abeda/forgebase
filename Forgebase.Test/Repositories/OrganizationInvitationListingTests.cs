using Forgebase.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Forgebase.Test.Repositories;

public class OrganizationInvitationListingTests
{
    [Fact]
    public async Task List_IsScopedPagedStableAndDoesNotExposeSecrets()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:;Foreign Keys=False");
        await connection.OpenAsync();
        await using var db = new ForgebaseDbContext(new DbContextOptionsBuilder<ForgebaseDbContext>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        var organization = Guid.NewGuid();
        var now = DateTime.UtcNow;
        var rows = Enumerable.Range(0, 5).Select(index => new OrganizationInvitation
        {
            Id = Guid.NewGuid(), OrganizationId = organization, Email = $"person{index}@example.test",
            TokenHash = $"secret-hash-{index}", CreatedAt = now, LastSentAtUtc = now,
            ExpiresAtUtc = index == 0 ? now.AddMinutes(-1) : now.AddDays(1)
        }).ToArray();
        db.AddRange(rows);
        db.Add(new OrganizationInvitation { Id = Guid.NewGuid(), OrganizationId = Guid.NewGuid(), Email = "other@example.test", TokenHash = "private" });
        db.Add(new OrganizationInvitation { Id = Guid.NewGuid(), OrganizationId = organization, Email = "deleted@example.test", TokenHash = "private-deleted", IsDeleted = true });
        await db.SaveChangesAsync();
        var repository = new OrganizationInvitationRepository(db);
        var first = await repository.ListAsync(organization, 1, 2);
        var second = await repository.ListAsync(organization, 2, 2);
        var third = await repository.ListAsync(organization, 3, 2);
        Assert.Equal(5, first.TotalCount);
        Assert.Equal(3, first.TotalPages);
        Assert.Equal(2, second.Page);
        Assert.Equal(2, second.PageSize);
        Assert.Single(third.Data);
        var all = first.Data.Concat(second.Data).Concat(third.Data).ToArray();
        Assert.Equal(5, all.Select(i => i.Id).Distinct().Count());
        Assert.All(all, i => Assert.Equal(organization, i.OrganizationId));
        Assert.Equal("Expired", all.Single(i => i.Id == rows[0].Id).Status);
        Assert.Equal(first.Data.Select(i => i.Id), (await repository.ListAsync(organization, 1, 2)).Data.Select(i => i.Id));
        Assert.DoesNotContain("Token", System.Text.Json.JsonSerializer.Serialize(all));
        Assert.DoesNotContain("secret", System.Text.Json.JsonSerializer.Serialize(all));
        Assert.Empty((await repository.ListAsync(organization, 99, 2)).Data);
        var clamped = await repository.ListAsync(organization, -1, 1000);
        Assert.Equal(1, clamped.Page);
        Assert.Equal(100, clamped.PageSize);
        Assert.Equal(1, (await repository.ListAsync(organization, 1, 0)).PageSize);
        Assert.Empty((await repository.ListAsync(organization, int.MaxValue, 100)).Data);
    }
}
