using Forgebase.Domain.Entities;
using Forgebase.Infrastructure.BackgroundJobs;
using Forgebase.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Forgebase.Test.Persistence;

public class MembershipRevocationTests
{
    [Fact]
    public async Task EventInsertFailure_RollsBackMembershipAndEveryRevocation()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<ForgebaseDbContext>().UseSqlite(connection).Options;
        var organization = new Organization { Name = "Organization" };
        var user = new User("member@test.example", "hash", true, "Member", "User");
        await using (var db = new ForgebaseDbContext(options))
        {
            await db.Database.EnsureCreatedAsync();
            db.AddRange(organization, user);
            db.Add(new OrganizationMembership { OrganizationId = organization.Id, OrgUserId = user.Id });
            db.Add(new MembershipScopedGrant { OrganizationId = organization.Id, UserId = user.Id, ResourceId = Guid.NewGuid() });
            db.Add(new UserRole { OrganizationId = organization.Id, UserId = user.Id, RoleId = Guid.Parse("91000000-0000-0000-0000-000000000001") });
            db.Add(new UserPermission { OrganizationId = organization.Id, UserId = user.Id, PermissionId = Guid.Parse("90000000-0000-0000-0000-000000000007") });
            await db.SaveChangesAsync();
            await db.Database.ExecuteSqlRawAsync("CREATE TRIGGER fail_event BEFORE INSERT ON membershipRevokedOutbox BEGIN SELECT RAISE(ABORT, 'test failure'); END;");
            await Assert.ThrowsAsync<DbUpdateException>(() => new MembershipLifecycleRepository(db)
                .ChangeStatusAsync(organization.Id, user.Id, user.Id, OrganizationMembershipStatusEnum.Suspended));
        }
        await using var saved = new ForgebaseDbContext(options);
        Assert.Equal(OrganizationMembershipStatusEnum.Active, (await saved.OrganizationMemberships.SingleAsync()).Status);
        Assert.Null((await saved.Set<MembershipScopedGrant>().SingleAsync()).RevokedAtUtc);
        Assert.Single(await saved.UserRoles.ToListAsync());
        Assert.Single(await saved.UserPermissions.ToListAsync());
        Assert.Empty(await saved.Set<MembershipRevokedEvent>().ToListAsync());
    }

    [Fact]
    public async Task Worker_RetainsUnconsumedEvents_AndRetriesAfterRestartWithSameId()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var services = new ServiceCollection();
        services.AddDbContext<ForgebaseDbContext>(o => o.UseSqlite(connection));
        var consumer = new DisconnectConsumer();
        var notification = new MembershipRevokedEvent { OrganizationId = Guid.NewGuid(), UserId = Guid.NewGuid() };
        await using (var noConsumer = services.BuildServiceProvider())
        {
            await using (var scope = noConsumer.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ForgebaseDbContext>();
                await db.Database.EnsureCreatedAsync();
                db.Add(notification);
                await db.SaveChangesAsync();
            }
            await Worker(noConsumer).DispatchAsync(default);
        }
        services.AddSingleton<IMembershipRevokedConsumer>(consumer);
        await using var provider = services.BuildServiceProvider();
        await Worker(provider).DispatchAsync(default);
        await using (var scope = provider.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ForgebaseDbContext>();
            var saved = await db.Set<MembershipRevokedEvent>().SingleAsync();
            Assert.Null(saved.DeliveredAtUtc);
            Assert.Equal(1, saved.Attempts);
            Assert.Equal("Consumer delivery failed", saved.LastError);
            saved.NextAttemptAtUtc = DateTime.UtcNow.AddSeconds(-1);
            await db.SaveChangesAsync();
        }
        await Worker(provider).DispatchAsync(default); // New worker simulates restart after a side effect but before acknowledgement.
        await Worker(provider).DispatchAsync(default);
        Assert.Equal(1, consumer.Disconnections);
        Assert.Equal(2, consumer.Deliveries);
        await using var finalScope = provider.CreateAsyncScope();
        var delivered = await finalScope.ServiceProvider.GetRequiredService<ForgebaseDbContext>().Set<MembershipRevokedEvent>().SingleAsync();
        Assert.NotNull(delivered.DeliveredAtUtc);
        Assert.Null(delivered.LastError);
    }

    private static MembershipRevocationJob Worker(IServiceProvider provider) =>
        new(provider.GetRequiredService<IServiceScopeFactory>(), NullLogger<MembershipRevocationJob>.Instance);

    private class DisconnectConsumer : IMembershipRevokedConsumer
    {
        private readonly HashSet<Guid> processed = [];
        public int Disconnections { get; private set; }
        public int Deliveries { get; private set; }
        public Task ConsumeAsync(MembershipRevokedEvent notification, CancellationToken cancellationToken)
        {
            Deliveries++;
            if (processed.Add(notification.Id)) Disconnections++;
            if (Deliveries == 1) throw new InvalidOperationException("Sensitive details must not be persisted");
            return Task.CompletedTask;
        }
    }
}
