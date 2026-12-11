using Forgebase.Domain.Entities;
using Forgebase.Infrastructure.Persistence;
using Forgebase.Infrastructure.Persistence.Seeding;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace Forgebase.Test.Seeding;

public class AccessControlSeederTests
{
    [Fact]
    public async Task Startup_SeedsDefinitionsAndAdminWithoutPermissionLinks_WithoutDuplicates()
    {
        await using var connection = await Database();
        await using (var db = Context(connection))
        {
            await db.RolePermissions.ExecuteDeleteAsync();
            await db.Permissions.ExecuteDeleteAsync();
        }
        for (var i = 0; i < 2; i++)
        {
            using var host = new HostBuilder().ConfigureServices(services =>
            {
                services.AddDbContext<ForgebaseDbContext>(options => options.UseSqlite(connection));
                services.AddScoped<AccessControlSeeder>();
                services.AddHostedService<AccessControlSeedJob>();
            }).Build();
            await host.StartAsync();
            await host.StopAsync();
        }
        await using var saved = Context(connection);
        Assert.Equal(11, await saved.Permissions.CountAsync());
        var owner = await saved.Roles.SingleAsync(r => r.NormalizedName == "ADMIN");
        Assert.Null(owner.OrganizationId);
        Assert.Equal(0, await saved.RolePermissions.CountAsync(p => p.RoleId == owner.Id && p.OrganizationId == null));
        Assert.Single(await saved.Set<SeedHistory>().ToListAsync());
    }

    [Fact]
    public async Task Backfill_LinksEachOwnerMembershipToItsOrganization_AndRunsOnce()
    {
        await using var connection = await Database();
        var user = new User("owner@example.test", "hash", true, "Owner", "User");
        var member = new User("member@example.test", "hash", true, "Member", "User");
        var a = new Organization { Name = "A" };
        var b = new Organization { Name = "B" };
        var c = new Organization { Name = "C" };
        await using (var db = Context(connection))
        {
            db.AddRange(user, member, a, b, c);
            await db.SaveChangesAsync();
            db.OrganizationMemberships.AddRange(
                new OrganizationMembership { OrganizationId = a.Id, OrgUserId = user.Id, IsOwner = true, Status = OrganizationMembershipStatusEnum.Active },
                new OrganizationMembership { OrganizationId = b.Id, OrgUserId = user.Id, IsOwner = true, Status = OrganizationMembershipStatusEnum.Suspended },
                new OrganizationMembership { OrganizationId = c.Id, OrgUserId = user.Id, IsOwner = true, IsDeleted = true },
                new OrganizationMembership { OrganizationId = a.Id, OrgUserId = member.Id, IsOwner = false, Status = OrganizationMembershipStatusEnum.Active });
            await db.SaveChangesAsync();
        }
        await Seed(connection);
        await using (var db = Context(connection))
        {
            var roles = await db.UserRoles.ToListAsync();
            Assert.Equal(2, roles.Count);
            Assert.All(roles, role => { Assert.Equal(user.Id, role.UserId); Assert.Equal(AccessControlSeeder.AdminRoleId, role.RoleId); });
            Assert.Contains(roles, role => role.OrganizationId == a.Id);
            Assert.Contains(roles, role => role.OrganizationId == b.Id);
            // Deliberately remove a link and add a later owner. Neither should retrigger the historical backfill.
            db.UserRoles.Remove(roles[0]);
            (await db.OrganizationMemberships.SingleAsync(m => m.OrgUserId == member.Id)).IsOwner = true;
            await db.SaveChangesAsync();
        }
        await Seed(connection);
        await using var saved = Context(connection);
        Assert.Single(await saved.UserRoles.ToListAsync());
        Assert.Single(await saved.Set<SeedHistory>().ToListAsync());
    }

    [Fact]
    public async Task Startup_RepairsMissingPermissionAndRemovesLegacyOwnerGrants()
    {
        await using var connection = await Database();
        await Seed(connection);
        await using (var db = Context(connection))
        {
            var permission = await db.Permissions.SingleAsync(p => p.Name == PermissionNames.RolesManage);
            await db.RolePermissions.Where(p => p.PermissionId == permission.Id).ExecuteDeleteAsync();
            db.Permissions.Remove(permission);
            await db.SaveChangesAsync();
            db.RolePermissions.Add(new RolePermission { RoleId = AccessControlSeeder.AdminRoleId,
                PermissionId = await db.Permissions.Where(p => p.Name == PermissionNames.RolesRead).Select(p => p.Id).SingleAsync() });
            await db.SaveChangesAsync();
        }
        await Seed(connection);
        await using var saved = Context(connection);
        Assert.Equal(11, await saved.Permissions.CountAsync());
        Assert.Equal(0, await saved.RolePermissions.CountAsync(p => p.RoleId == AccessControlSeeder.AdminRoleId));
        Assert.Single(await saved.Set<SeedHistory>().ToListAsync());
    }

    [Fact]
    public async Task Backfill_PreservesExistingAssignmentsAndRecognizesExistingOwnerRole()
    {
        await using var connection = await Database();
        var ownerId = Guid.NewGuid();
        await using (var db = Context(connection))
        {
            var user = new User("owner@example.test", "hash", true, "Owner", "User");
            var org = new Organization { Name = "A" };
            db.AddRange(user, org);
            db.Roles.Add(new Role { Id = ownerId, Name = "Owner", NormalizedName = "OWNER" });
            await db.SaveChangesAsync();
            db.OrganizationMemberships.Add(new OrganizationMembership { OrgUserId = user.Id, OrganizationId = org.Id, IsOwner = true });
            await db.SaveChangesAsync();
            db.UserRoles.Add(new UserRole { UserId = user.Id, OrganizationId = org.Id, RoleId = ownerId });
            await db.SaveChangesAsync();
        }
        await Seed(connection);
        await using var saved = Context(connection);
        Assert.Single(await saved.UserRoles.ToListAsync());
        Assert.Equal(ownerId, (await saved.Roles.SingleAsync(r => r.NormalizedName == "ADMIN")).Id);
        Assert.False(await saved.Roles.AnyAsync(r => r.NormalizedName == "OWNER"));
    }

    [Fact]
    public async Task FailedBackfill_RollsBackDefinitionsAndMarker_AndCanRetry()
    {
        await using var connection = await Database();
        var options = new DbContextOptionsBuilder<ForgebaseDbContext>().UseSqlite(connection)
            .AddInterceptors(new FailMarkerSave()).Options;
        await using (var db = new ForgebaseDbContext(options))
            await Assert.ThrowsAsync<InvalidOperationException>(() => new AccessControlSeeder(db).SeedAsync());
        await using (var db = Context(connection))
        {
            Assert.Empty(await db.Set<SeedHistory>().ToArrayAsync());
            Assert.False(await db.Roles.AnyAsync(r => r.NormalizedName == "ADMIN"));
        }
        await Seed(connection);
        await using var saved = Context(connection);
        Assert.Single(await saved.Set<SeedHistory>().ToArrayAsync());
        Assert.True(await saved.Roles.AnyAsync(r => r.NormalizedName == "ADMIN"));
    }

    private static async Task<SqliteConnection> Database()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = Context(connection);
        await db.Database.EnsureCreatedAsync();
        return connection;
    }

    private static ForgebaseDbContext Context(SqliteConnection connection) =>
        new(new DbContextOptionsBuilder<ForgebaseDbContext>().UseSqlite(connection).Options);

    private static async Task Seed(SqliteConnection connection)
    {
        await using var db = Context(connection);
        await new AccessControlSeeder(db).SeedAsync();
    }

    private class FailMarkerSave : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (eventData.Context!.ChangeTracker.Entries<SeedHistory>().Any())
                throw new InvalidOperationException("Simulated failure before backfill completion");
            return ValueTask.FromResult(result);
        }
    }
}
