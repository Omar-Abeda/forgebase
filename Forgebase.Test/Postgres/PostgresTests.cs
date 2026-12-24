using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Forgebase.Domain.Entities;
using Forgebase.Infrastructure.Persistence.Seeding;
using Forgebase.Test.Integration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Xunit;

namespace Forgebase.Test.Postgres;

// What SQLite cannot show: the real migrations, PostgreSQL constraints and Serializable conflicts.
public class PostgresTests
{
    private const string MigrationBeforeTeams = "20261210133443_MembershipLifecycle";

    [PostgresFact]
    public async Task Migrations_BuildTheCurrentModel_RollBackCompletely_AndReapply()
    {
        await using var database = await PostgresDatabase.CreateAsync();
        await using var db = database.CreateContext();

        await db.Database.MigrateAsync();
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        Assert.False(db.Database.HasPendingModelChanges(), "The model has changes that no migration captures.");

        await db.GetService<IMigrator>().MigrateAsync(Migration.InitialDatabase);
        Assert.Empty(await db.Database.GetAppliedMigrationsAsync());

        await db.Database.MigrateAsync();
        Assert.Equal(db.Database.GetMigrations(), await db.Database.GetAppliedMigrationsAsync());
    }

    [PostgresFact]
    public async Task TeamPermissionsMigration_SucceedsAfterStartupSeedingCreatedTheSamePermissions()
    {
        await using var database = await PostgresDatabase.CreateAsync();
        await using (var db = database.CreateContext())
        {
            await db.GetService<IMigrator>().MigrateAsync(MigrationBeforeTeams);
            // The application started on the new code before the migration ran.
            await new AccessControlSeeder(db).SeedAsync();
            Assert.Equal(3, await db.Permissions.CountAsync(p => p.Name.StartsWith("teams.")));
        }

        await using (var db = database.CreateContext())
        {
            await db.Database.MigrateAsync();
            var names = await db.Permissions.Select(p => p.Name).ToListAsync();
            Assert.Equal(names.Count, names.Distinct().Count());
            Assert.Equal(3, names.Count(name => name.StartsWith("teams.")));
        }
    }

    [PostgresFact]
    public async Task ConcurrentStartupSeeding_CreatesEachPermissionAndOwnerAdminRoleOnce()
    {
        await using var database = await PostgresDatabase.CreateAsync();
        var owners = new List<User>();
        await using (var db = database.CreateContext())
        {
            await db.Database.MigrateAsync();
            // Make every seeder find work to do: missing permissions and owners without the Admin role.
            await db.Permissions.Where(p => p.Name.StartsWith("teams.")).ExecuteDeleteAsync();
            for (var i = 0; i < 3; i++)
            {
                var owner = new User($"owner{i}@example.test", "hash", true, "Owner", $"{i}");
                var organization = new Organization { Name = $"Org {i}" };
                db.AddRange(owner, organization); // assigns the IDs
                db.Add(new OrganizationMembership
                { OrganizationId = organization.Id, OrgUserId = owner.Id, IsOwner = true, Status = OrganizationMembershipStatusEnum.Active });
                owners.Add(owner);
            }
            await db.SaveChangesAsync();
        }

        await Task.WhenAll(Enumerable.Range(0, 6).Select(async _ =>
        {
            await using var db = database.CreateContext();
            await new AccessControlSeeder(db).SeedAsync();
        }));

        await using (var db = database.CreateContext())
        {
            var names = await db.Permissions.Select(p => p.Name).ToListAsync();
            Assert.Equal(names.Count, names.Distinct().Count());
            Assert.Equal(3, names.Count(name => name.StartsWith("teams.")));
            Assert.Single(await db.Roles.Where(r => r.OrganizationId == null && r.NormalizedName == "ADMIN").ToListAsync());
            Assert.Single(await db.Set<SeedHistory>().ToListAsync());
            foreach (var owner in owners)
                Assert.Single(await db.UserRoles.Where(r => r.UserId == owner.Id && r.RoleId == AccessControlSeeder.AdminRoleId).ToListAsync());
        }
    }

    [PostgresFact]
    public async Task ConcurrentTeamCreatesWithOneName_CreateExactlyOneTeam()
    {
        await using var database = await PostgresDatabase.CreateAsync();
        await using var f = new AuthApiFixture(database.ConnectionString);
        await f.Initialize();
        var lead = await AddMember(f, "lead");
        var admin = await f.Authenticate(f.A.Id);

        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(i =>
            Send(f, admin, HttpMethod.Post, $"/api/organizations/{f.A.Id}/teams",
                new CreateTeamDto { Name = i % 2 == 0 ? "Platform" : "platform ", LeadUserId = lead.Id })));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
        foreach (var response in responses.Where(r => r.StatusCode != HttpStatusCode.Created))
        {
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Contains(await Code(response), new[] { "TeamNameTaken", "ConcurrentUpdate" });
        }
        Assert.Equal(1, await f.Db(db => db.Teams.CountAsync(t => t.OrganizationId == f.A.Id)));
    }

    [PostgresFact]
    public async Task RemovingBothLeadsAtOnce_AlwaysLeavesTheTeamALead()
    {
        await using var database = await PostgresDatabase.CreateAsync();
        await using var f = new AuthApiFixture(database.ConnectionString);
        await f.Initialize();
        var admin = await f.Authenticate(f.A.Id);
        for (var round = 0; round < 5; round++)
        {
            var first = await AddMember(f, "first");
            var second = await AddMember(f, "second");
            var team = await CreateTeam(f, admin, $"Pair {round}", first.Id, second.Id);
            Assert.Equal(HttpStatusCode.OK, (await Send(f, admin, HttpMethod.Put,
                $"/api/organizations/{f.A.Id}/teams/{team}/members/{second.Id}/lead", new SetTeamLeadDto { IsLead = true })).StatusCode);

            // Each removal is allowed on its own because another lead remains; together they are not.
            var responses = await Task.WhenAll(new[] { first, second }.Select(lead =>
                Send(f, admin, HttpMethod.Delete, $"/api/organizations/{f.A.Id}/teams/{team}/members/{lead.Id}")));

            Assert.Contains(responses, r => r.StatusCode == HttpStatusCode.OK);
            foreach (var response in responses.Where(r => r.StatusCode != HttpStatusCode.OK))
                Assert.Contains(await Code(response), new[] { "ConcurrentUpdate", "ReplacementLeadRequired" });
            Assert.Equal(1, await f.Db(db => db.TeamMemberships.CountAsync(m => m.TeamId == team && m.IsLeader && m.RemovedAtUtc == null)));
        }
    }

    [PostgresFact]
    public async Task DeactivatingAMemberWhileAddingThemToATeam_NeverLeavesAnInactiveMemberOnTheRoster()
    {
        await using var database = await PostgresDatabase.CreateAsync();
        await using var f = new AuthApiFixture(database.ConnectionString);
        await f.Initialize();
        var admin = await f.Authenticate(f.A.Id);
        var lead = await AddMember(f, "lead");
        var team = await CreateTeam(f, admin, "Platform", lead.Id);
        for (var round = 0; round < 5; round++)
        {
            var member = await AddMember(f, $"member{round}");
            var responses = await Task.WhenAll(
                Send(f, admin, HttpMethod.Post, $"/api/organizations/{f.A.Id}/members/{member.Id}/deactivate"),
                Send(f, admin, HttpMethod.Post, $"/api/organizations/{f.A.Id}/teams/{team}/members",
                    new AddTeamMembersDto { UserIds = [member.Id] }));
            foreach (var response in responses.Where(r => !r.IsSuccessStatusCode))
                Assert.Contains(await Code(response), new[] { "ConcurrentUpdate", "InvalidTeamMembers" });

            var status = await f.Db(db => db.OrganizationMemberships
                .Where(m => m.OrganizationId == f.A.Id && m.OrgUserId == member.Id).Select(m => m.Status).SingleAsync());
            var onRoster = await f.Db(db => db.TeamMemberships.AnyAsync(m => m.TeamId == team && m.MemberId == member.Id && m.RemovedAtUtc == null));
            Assert.False(status != OrganizationMembershipStatusEnum.Active && onRoster,
                $"Round {round}: a {status} member is still on the team roster.");
        }
    }

    [PostgresFact]
    public async Task EmailOutbox_ConcurrentWorkersClaimAndSendEachEmailOnce()
    {
        await using var database = await PostgresDatabase.CreateAsync();
        await using var f = new AuthApiFixture(database.ConnectionString);
        await f.Initialize();
        await f.Db(async db =>
        {
            for (var i = 0; i < 40; i++)
                db.EmailOutbox.Add(new EmailOutboxMessage { Recipient = $"r{i}@example.test", Subject = "Hello", Body = $"Body {i}" });
            await db.SaveChangesAsync();
        });

        var sent = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => f.DeliverEmails()));

        Assert.Equal(40, sent.Sum());
        var rows = await f.Db(db => db.EmailOutbox.AsNoTracking().ToListAsync());
        Assert.All(rows, row =>
        {
            Assert.NotNull(row.DeliveredAtUtc);
            Assert.Equal(1, row.Attempts); // Claimed by exactly one worker.
            Assert.Null(row.Body);
        });
    }

    [PostgresFact]
    public async Task InvitationAndWelcomeEmails_FlowThroughTheOutbox()
    {
        await using var database = await PostgresDatabase.CreateAsync();
        await using var f = new AuthApiFixture(database.ConnectionString);
        await f.Initialize();
        var admin = await f.Authenticate(f.A.Id);

        Assert.Equal(HttpStatusCode.NoContent, (await Send(f, admin, HttpMethod.Post, "/api/organization-invitations",
            new InviteToOrgDto { OrganizationId = f.A.Id, Email = f.Other.Email })).StatusCode);
        var invitation = (await f.EmailBody(f.Other.Email))!;
        var token = Uri.UnescapeDataString(System.Text.RegularExpressions.Regex.Match(invitation, @"[?&]token=([^&\s]+)").Groups[1].Value);

        var accepted = await f.Client.PostAsJsonAsync("/api/organization-invitations/accept",
            new AcceptOrganizationInvitationDto { Email = f.Other.Email, Token = token });
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        Assert.Contains($"Welcome to {f.A.Name}", await f.EmailBody(f.Other.Email));
        Assert.True(await f.Db(db => db.OrganizationMemberships.AnyAsync(m =>
            m.OrganizationId == f.A.Id && m.OrgUserId == f.Other.Id && m.Status == OrganizationMembershipStatusEnum.Active)));
        Assert.False(await f.Db(db => db.EmailOutbox.AnyAsync(m => m.DeliveredAtUtc == null)));
    }

    [PostgresFact]
    public async Task ConcurrentIssuesInOneProject_AllSucceedWithDistinctNumbers()
    {
        await using var database = await PostgresDatabase.CreateAsync();
        await using var f = new AuthApiFixture(database.ConnectionString);
        await f.Initialize();
        var admin = await f.Authenticate(f.A.Id);
        var project = (await (await ProjectTests.CreateProject(f, admin, "Platform", "PLAT")).Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetGuid();

        var responses = await Task.WhenAll(Enumerable.Range(1, 10).Select(i => ProjectTests.CreateIssue(f, admin, project, $"Issue {i}")));

        // Numbering queues on the counter row instead of failing serializable transactions.
        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));
        var numbers = await f.Db(db => db.Issues.Where(i => i.ProjectId == project).Select(i => i.Number).ToListAsync());
        Assert.Equal(Enumerable.Range(1, 10), numbers.Order());
    }

    private static async Task<User> AddMember(AuthApiFixture f, string name)
    {
        var user = new User($"{name}-{Guid.NewGuid():N}@example.test", BCrypt.Net.BCrypt.HashPassword(AuthApiFixture.Password), true, name, "User");
        await f.Db(async db =>
        {
            db.Users.Add(user);
            db.OrganizationMemberships.Add(new OrganizationMembership { OrganizationId = f.A.Id, OrgUserId = user.Id });
            await db.SaveChangesAsync();
        });
        return user;
    }

    private static async Task<Guid> CreateTeam(AuthApiFixture f, string token, string name, Guid lead, params Guid[] members)
    {
        var response = await Send(f, token, HttpMethod.Post, $"/api/organizations/{f.A.Id}/teams",
            new CreateTeamDto { Name = name, LeadUserId = lead, MemberUserIds = members.ToList() });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    private static Task<HttpResponseMessage> Send(AuthApiFixture f, string token, HttpMethod method, string path, object? body = null)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null) request.Content = JsonContent.Create(body, body.GetType());
        return f.Client.SendAsync(request);
    }

    private static async Task<string?> Code(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString();
}
