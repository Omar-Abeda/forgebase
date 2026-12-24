using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Forgebase.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Forgebase.Test.Integration;

public class TeamTests
{
    // AC1
    [Fact]
    public async Task Admin_CreatesUniquelyNamedTeam_WithActiveLeadIncludedAsMember()
    {
        await using var f = new AuthApiFixture();
        await f.Initialize();
        var lead = await AddMember(f, f.A, "lead");
        var member = await AddMember(f, f.A, "member");
        // An active team with the same name in another organization does not block this one.
        await f.Db(async db => {
            db.Teams.Add(new Team { OrganizationId = f.B.Id, Name = "Platform", NormalizedName = "PLATFORM" });
            await db.SaveChangesAsync();
        });
        var admin = await f.Authenticate(f.A.Id);

        var created = await Create(f, admin, f.A.Id, " Platform ", lead.Id, member.Id);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var team = await created.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Platform", team.GetProperty("name").GetString());
        Assert.True(team.GetProperty("canManageLeads").GetBoolean());
        var roster = Members(team);
        Assert.Equal(2, roster.Count);
        Assert.True(roster[lead.Id]);
        Assert.False(roster[member.Id]);

        var duplicate = await Create(f, admin, f.A.Id, "platform", lead.Id);
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Equal("TeamNameTaken", await Code(duplicate));

        await f.Db(async db => {
            Assert.Single(await db.Teams.Where(t => t.OrganizationId == f.A.Id).ToListAsync());
            var events = await db.TeamMembershipEvents.Where(e => e.TeamId == team.GetProperty("id").GetGuid()).ToListAsync();
            Assert.Equal(2, events.Count(e => e.Type == TeamMembershipEventType.MemberAdded));
            Assert.Equal(lead.Id, Assert.Single(events, e => e.Type == TeamMembershipEventType.LeadAssigned).UserId);
            Assert.All(events, e => Assert.Equal(f.Main.Id, e.ActorId));
        });
        Assert.Equal(HttpStatusCode.OK, (await f.Get($"/api/organizations/{f.A.Id}/teams/{team.GetProperty("id").GetGuid()}", admin)).StatusCode);
    }

    [Fact]
    public async Task Create_WithInactiveOrForeignLead_FailsWithoutCreatingTeam_AndRequiresPermission()
    {
        await using var f = new AuthApiFixture();
        await f.Initialize();
        var suspended = await AddMember(f, f.A, "suspended", OrganizationMembershipStatusEnum.Suspended);
        var plain = await AddMember(f, f.A, "plain");
        var admin = await f.Authenticate(f.A.Id);
        var user = await f.Authenticate(f.A.Id, plain);

        Assert.Equal("InvalidTeamMembers", await Code(await Create(f, admin, f.A.Id, "Ops", suspended.Id)));
        Assert.Equal("InvalidTeamMembers", await Code(await Create(f, admin, f.A.Id, "Ops", f.Other.Id)));
        Assert.Equal(HttpStatusCode.Forbidden, (await Create(f, admin, f.B.Id, "Ops", plain.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Create(f, user, f.A.Id, "Ops", plain.Id)).StatusCode);
        await f.Db(async db => Assert.False(await db.Teams.AnyAsync()));

        await Grant(f, plain, PermissionNames.TeamsCreate);
        Assert.Equal(HttpStatusCode.Created, (await Create(f, user, f.A.Id, "Ops", plain.Id)).StatusCode);
    }

    // AC2
    [Fact]
    public async Task Lead_ManagesOrdinaryMembers_ButCannotReplaceLeadOrChangeRoles()
    {
        await using var f = new AuthApiFixture();
        await f.Initialize();
        var lead = await AddMember(f, f.A, "lead");
        var member = await AddMember(f, f.A, "member");
        var outsider = await AddMember(f, f.A, "outsider");
        var admin = await f.Authenticate(f.A.Id);
        var teamId = await CreateId(f, admin, "Mobile", lead.Id);
        var leadToken = await f.Authenticate(f.A.Id, lead);
        var outsiderToken = await f.Authenticate(f.A.Id, outsider);
        var path = $"/api/organizations/{f.A.Id}/teams/{teamId}";

        var added = await Send(f, leadToken, HttpMethod.Post, $"{path}/members", new AddTeamMembersDto { UserIds = [member.Id] });
        Assert.Equal(HttpStatusCode.OK, added.StatusCode);
        var roster = await added.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(roster.GetProperty("canManageMembers").GetBoolean());
        Assert.False(roster.GetProperty("canManageLeads").GetBoolean());
        Assert.False(Members(roster)[member.Id]);

        // Replacing or removing the lead, nominating leads and changing organization roles are refused.
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(f, leadToken, HttpMethod.Delete, $"{path}/members/{lead.Id}?replacementLeadUserId={member.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(f, leadToken, HttpMethod.Delete, $"{path}/members/{lead.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(f, leadToken, HttpMethod.Put, $"{path}/members/{member.Id}/lead", new SetTeamLeadDto { IsLead = true })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(f, leadToken, HttpMethod.Patch,
            $"/api/organizations/{f.A.Id}/members/{member.Id}/role", new AssignRolesDto())).StatusCode);

        // A non-lead cannot manage the roster or see a team they are not on.
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(f, outsiderToken, HttpMethod.Post, $"{path}/members", new AddTeamMembersDto { UserIds = [outsider.Id] })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await f.Get(path, outsiderToken)).StatusCode);
        var visible = await (await f.Get($"/api/organizations/{f.A.Id}/teams", outsiderToken)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(0, visible.GetProperty("totalCount").GetInt32());
        var mine = await (await f.Get($"/api/organizations/{f.A.Id}/teams", leadToken)).Content.ReadFromJsonAsync<JsonElement>();
        var summary = Assert.Single(mine.GetProperty("data").EnumerateArray());
        Assert.Equal(2, summary.GetProperty("memberCount").GetInt32());
        Assert.Equal(lead.Id, Assert.Single(summary.GetProperty("leads").EnumerateArray()).GetProperty("userId").GetGuid());

        var removed = await Send(f, leadToken, HttpMethod.Delete, $"{path}/members/{member.Id}");
        Assert.Equal(HttpStatusCode.OK, removed.StatusCode);
        Assert.False(Members(await removed.Content.ReadFromJsonAsync<JsonElement>()).ContainsKey(member.Id));
        await f.Db(async db => {
            // The removed row is retained as history.
            var history = await db.TeamMemberships.SingleAsync(m => m.TeamId == teamId && m.MemberId == member.Id);
            Assert.NotNull(history.RemovedAtUtc);
            Assert.Equal(lead.Id, history.RemovedById);
            Assert.True(await db.TeamMembershipEvents.AnyAsync(e => e.UserId == member.Id && e.Type == TeamMembershipEventType.MemberRemoved));
            Assert.False(await db.UserRoles.AnyAsync(r => r.UserId == lead.Id && r.OrganizationId == f.A.Id));
        });
        // A removed member can be added again.
        Assert.Equal(HttpStatusCode.OK, (await Send(f, leadToken, HttpMethod.Post, $"{path}/members", new AddTeamMembersDto { UserIds = [member.Id] })).StatusCode);
    }

    // AC3
    [Fact]
    public async Task RemovingSoleLead_RequiresReplacementInSameOperation()
    {
        await using var f = new AuthApiFixture();
        await f.Initialize();
        var lead = await AddMember(f, f.A, "lead");
        var member = await AddMember(f, f.A, "member");
        var suspended = await AddMember(f, f.A, "suspended", OrganizationMembershipStatusEnum.Suspended);
        var newcomer = await AddMember(f, f.A, "newcomer");
        var admin = await f.Authenticate(f.A.Id);
        var teamId = await CreateId(f, admin, "Data", lead.Id, member.Id);
        var path = $"/api/organizations/{f.A.Id}/teams/{teamId}";

        var missing = await Send(f, admin, HttpMethod.Delete, $"{path}/members/{lead.Id}");
        Assert.Equal("ReplacementLeadRequired", await Code(missing));
        Assert.Equal("TeamLeadRequired", await Code(await Send(f, admin, HttpMethod.Put, $"{path}/members/{lead.Id}/lead", new SetTeamLeadDto { IsLead = false })));
        Assert.Equal("InvalidTeamMembers", await Code(await Send(f, admin, HttpMethod.Delete, $"{path}/members/{lead.Id}?replacementLeadUserId={suspended.Id}")));
        Assert.Equal("InvalidTeamMembers", await Code(await Send(f, admin, HttpMethod.Delete, $"{path}/members/{lead.Id}?replacementLeadUserId={lead.Id}")));
        Assert.Equal("ReplacementNotApplicable", await Code(await Send(f, admin, HttpMethod.Delete, $"{path}/members/{member.Id}?replacementLeadUserId={newcomer.Id}")));
        var unchanged = Members(await (await f.Get(path, admin)).Content.ReadFromJsonAsync<JsonElement>());
        Assert.Equal(2, unchanged.Count);
        Assert.True(unchanged[lead.Id]);

        var replaced = await Send(f, admin, HttpMethod.Delete, $"{path}/members/{lead.Id}?replacementLeadUserId={member.Id}");
        Assert.Equal(HttpStatusCode.OK, replaced.StatusCode);
        var roster = Members(await replaced.Content.ReadFromJsonAsync<JsonElement>());
        Assert.Equal(member.Id, Assert.Single(roster).Key);
        Assert.True(roster[member.Id]);

        // A replacement who was not on the team joins as its lead.
        var joined = await Send(f, admin, HttpMethod.Delete, $"{path}/members/{member.Id}?replacementLeadUserId={newcomer.Id}");
        Assert.Equal(HttpStatusCode.OK, joined.StatusCode);
        roster = Members(await joined.Content.ReadFromJsonAsync<JsonElement>());
        Assert.True(Assert.Single(roster).Value);
        Assert.Equal(newcomer.Id, roster.Single().Key);
        await f.Db(async db => {
            Assert.Equal(3, await db.TeamMemberships.CountAsync(m => m.TeamId == teamId));
            Assert.Equal(2, await db.TeamMembershipEvents.CountAsync(e => e.TeamId == teamId && e.Type == TeamMembershipEventType.LeadRevoked));
        });

        // With a second lead, the first can be removed without a replacement.
        Assert.Equal(HttpStatusCode.OK, (await Send(f, admin, HttpMethod.Post, $"{path}/members", new AddTeamMembersDto { UserIds = [lead.Id] })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Send(f, admin, HttpMethod.Put, $"{path}/members/{lead.Id}/lead", new SetTeamLeadDto { IsLead = true })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Send(f, admin, HttpMethod.Delete, $"{path}/members/{newcomer.Id}")).StatusCode);
    }

    // AC4
    [Fact]
    public async Task AddingForeignOrInactiveMember_FailsWholeBatchWithoutChangingRoster()
    {
        await using var f = new AuthApiFixture();
        await f.Initialize();
        var lead = await AddMember(f, f.A, "lead");
        var valid = await AddMember(f, f.A, "valid");
        var suspended = await AddMember(f, f.A, "suspended", OrganizationMembershipStatusEnum.Suspended);
        var removed = await AddMember(f, f.A, "removed", OrganizationMembershipStatusEnum.Removed);
        var foreign = await AddMember(f, f.B, "foreign");
        var admin = await f.Authenticate(f.A.Id);
        var teamId = await CreateId(f, admin, "Web", lead.Id);
        var path = $"/api/organizations/{f.A.Id}/teams/{teamId}/members";

        foreach (var invalid in new[] { foreign.Id, suspended.Id, removed.Id, f.Other.Id, Guid.NewGuid() })
        {
            var response = await Send(f, admin, HttpMethod.Post, path, new AddTeamMembersDto { UserIds = [valid.Id, invalid] });
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("InvalidTeamMembers", await Code(response));
        }
        await f.Db(async db => {
            Assert.Equal(lead.Id, (await db.TeamMemberships.SingleAsync(m => m.TeamId == teamId)).MemberId);
            Assert.Equal(2, await db.TeamMembershipEvents.CountAsync(e => e.TeamId == teamId));
        });
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(f, admin, HttpMethod.Post, path, new AddTeamMembersDto())).StatusCode);

        // Re-adding a current member is idempotent.
        Assert.Equal(HttpStatusCode.OK, (await Send(f, admin, HttpMethod.Post, path, new AddTeamMembersDto { UserIds = [valid.Id, lead.Id] })).StatusCode);
        await f.Db(async db => Assert.Equal(2, await db.TeamMemberships.CountAsync(m => m.TeamId == teamId && m.RemovedAtUtc == null)));
    }

    [Fact]
    public async Task TeamFromAnotherOrganization_IsNotReachable_AndRouteMustMatchSession()
    {
        await using var f = new AuthApiFixture();
        await f.Initialize();
        var lead = await AddMember(f, f.A, "lead");
        Guid foreignTeam = Guid.NewGuid();
        await f.Db(async db => {
            db.Teams.Add(new Team { Id = foreignTeam, OrganizationId = f.B.Id, Name = "Hidden", NormalizedName = "HIDDEN" });
            await db.SaveChangesAsync();
        });
        var admin = await f.Authenticate(f.A.Id);
        Assert.Equal(HttpStatusCode.NotFound, (await f.Get($"/api/organizations/{f.A.Id}/teams/{foreignTeam}", admin)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await f.Get($"/api/organizations/{f.B.Id}/teams/{foreignTeam}", admin)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await f.Get($"/api/organizations/{f.B.Id}/teams", admin)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(f, admin, HttpMethod.Post, $"/api/organizations/{f.A.Id}/teams/{foreignTeam}/members",
            new AddTeamMembersDto { UserIds = [lead.Id] })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await f.Get($"/api/organizations/{f.A.Id}/teams", null)).StatusCode);
    }

    [Fact]
    public async Task Deactivation_EndsTeamMembershipInSameTransaction_AndReactivationDoesNotRestoreIt()
    {
        await using var f = new AuthApiFixture();
        await f.Initialize();
        var lead = await AddMember(f, f.A, "lead");
        var admin = await f.Authenticate(f.A.Id);
        var leadToken = await f.Authenticate(f.A.Id, lead);
        var teamId = await CreateId(f, admin, "Infra", lead.Id);
        var path = $"/api/organizations/{f.A.Id}/teams/{teamId}";
        Assert.Equal(HttpStatusCode.OK, (await f.Get(path, leadToken)).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await Send(f, admin, HttpMethod.Post, $"/api/organizations/{f.A.Id}/members/{lead.Id}/deactivate")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await f.Get(path, leadToken)).StatusCode);
        Assert.Empty(Members(await (await f.Get(path, admin)).Content.ReadFromJsonAsync<JsonElement>()));
        Assert.Equal(HttpStatusCode.NoContent, (await Send(f, admin, HttpMethod.Post, $"/api/organizations/{f.A.Id}/members/{lead.Id}/reactivate")).StatusCode);
        Assert.Empty(Members(await (await f.Get(path, admin)).Content.ReadFromJsonAsync<JsonElement>()));
        Assert.Equal(HttpStatusCode.NotFound, (await f.Get(path, leadToken)).StatusCode);
        await f.Db(async db => {
            var row = await db.TeamMemberships.SingleAsync(m => m.TeamId == teamId);
            Assert.NotNull(row.RemovedAtUtc);
            Assert.True(row.IsLeader);
            var types = await db.TeamMembershipEvents.Where(e => e.TeamId == teamId && e.ActorId == f.Main.Id)
                .Select(e => e.Type).ToListAsync();
            Assert.Contains(TeamMembershipEventType.LeadRevoked, types);
            Assert.Contains(TeamMembershipEventType.MemberRemoved, types);
        });
        // An admin can nominate a new lead for the now leaderless team.
        Assert.Equal(HttpStatusCode.OK, (await Send(f, admin, HttpMethod.Post, $"{path}/members", new AddTeamMembersDto { UserIds = [lead.Id] })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Send(f, admin, HttpMethod.Put, $"{path}/members/{lead.Id}/lead", new SetTeamLeadDto { IsLead = true })).StatusCode);
    }

    [Fact]
    public async Task Candidates_AreActiveMembersNotOnTeam_AndOnlyForTeamManagers()
    {
        await using var f = new AuthApiFixture();
        await f.Initialize();
        var lead = await AddMember(f, f.A, "lead");
        var free = await AddMember(f, f.A, "Freya");
        await AddMember(f, f.A, "suspended", OrganizationMembershipStatusEnum.Suspended);
        await AddMember(f, f.B, "foreign");
        var plain = await AddMember(f, f.A, "plain");
        var admin = await f.Authenticate(f.A.Id);
        var teamId = await CreateId(f, admin, "Search", lead.Id);
        var leadToken = await f.Authenticate(f.A.Id, lead);
        var plainToken = await f.Authenticate(f.A.Id, plain);

        var all = await (await f.Get($"/api/organizations/{f.A.Id}/teams/candidates", admin)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(4, all.GetProperty("totalCount").GetInt32()); // main, lead, Freya, plain
        var forTeam = await (await f.Get($"/api/organizations/{f.A.Id}/teams/{teamId}/candidates?search=FREY", leadToken)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(free.Id, Assert.Single(forTeam.GetProperty("data").EnumerateArray()).GetProperty("userId").GetGuid());
        var notOnTeam = await (await f.Get($"/api/organizations/{f.A.Id}/teams/{teamId}/candidates", admin)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.DoesNotContain(notOnTeam.GetProperty("data").EnumerateArray(), m => m.GetProperty("userId").GetGuid() == lead.Id);
        Assert.Equal(HttpStatusCode.Forbidden, (await f.Get($"/api/organizations/{f.A.Id}/teams/candidates", leadToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await f.Get($"/api/organizations/{f.A.Id}/teams/{teamId}/candidates", plainToken)).StatusCode);
    }

    private static async Task<User> AddMember(AuthApiFixture f, Organization organization, string name,
        OrganizationMembershipStatusEnum status = OrganizationMembershipStatusEnum.Active)
    {
        var user = new User($"{name}-{Guid.NewGuid():N}@example.test", BCrypt.Net.BCrypt.HashPassword(AuthApiFixture.Password), true, name, "User");
        await f.Db(async db => {
            db.Users.Add(user);
            db.OrganizationMemberships.Add(new OrganizationMembership { OrganizationId = organization.Id, OrgUserId = user.Id, Status = status });
            await db.SaveChangesAsync();
        });
        return user;
    }

    private static Task Grant(AuthApiFixture f, User user, string permission) => f.Db(async db => {
        db.UserPermissions.Add(new UserPermission { OrganizationId = f.A.Id, UserId = user.Id,
            PermissionId = (await db.Permissions.SingleAsync(p => p.Name == permission)).Id });
        await db.SaveChangesAsync();
    });

    private static Task<HttpResponseMessage> Create(AuthApiFixture f, string token, Guid organization, string name, Guid lead, params Guid[] members) =>
        Send(f, token, HttpMethod.Post, $"/api/organizations/{organization}/teams",
            new CreateTeamDto { Name = name, LeadUserId = lead, MemberUserIds = members.ToList() });

    private static async Task<Guid> CreateId(AuthApiFixture f, string token, string name, Guid lead, params Guid[] members)
    {
        var response = await Create(f, token, f.A.Id, name, lead, members);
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

    private static Dictionary<Guid, bool> Members(JsonElement team) =>
        team.GetProperty("members").EnumerateArray().ToDictionary(m => m.GetProperty("userId").GetGuid(), m => m.GetProperty("isLead").GetBoolean());
}
