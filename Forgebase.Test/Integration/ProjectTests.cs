using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Forgebase.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Forgebase.Test.Integration;

public class ProjectTests
{
    [Fact]
    public async Task Admin_CreatesProject_AndMembersFileIssuesWithSequentialReferences()
    {
        await using var f = new AuthApiFixture();
        await f.Initialize();
        var member = await AddMember(f, "member");
        var outsider = await AddMember(f, "outsider");
        var admin = await f.Authenticate(f.A.Id);

        var created = await CreateProject(f, admin, " Platform ", "plat", member.Id);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var project = await created.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Platform", project.GetProperty("name").GetString());
        Assert.Equal("PLAT", project.GetProperty("key").GetString());
        Assert.Equal(2, project.GetProperty("memberCount").GetInt32()); // The creator and the member.
        var projectId = project.GetProperty("id").GetGuid();

        Assert.Equal("ProjectNameTaken", await Code(await CreateProject(f, admin, "platform", "OTHER")));
        Assert.Equal("ProjectKeyTaken", await Code(await CreateProject(f, admin, "Another", "Plat")));
        Assert.Equal("InvalidProjectKey", await Code(await CreateProject(f, admin, "Bad key", "1X")));

        var memberToken = await f.Authenticate(f.A.Id, member);
        var first = await CreateIssue(f, memberToken, projectId, "Set up CI", member.Id);
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var issue = await first.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("PLAT-1", issue.GetProperty("reference").GetString());
        Assert.Equal("Open", issue.GetProperty("status").GetString());
        Assert.Equal(member.Id, issue.GetProperty("reporter").GetProperty("userId").GetGuid());
        Assert.Equal(member.Id, issue.GetProperty("assignee").GetProperty("userId").GetGuid());
        Assert.Equal("PLAT-2", (await (await CreateIssue(f, admin, projectId, "Write docs")).Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("reference").GetString());

        var issues = await (await f.Get($"/api/organizations/{f.A.Id}/projects/{projectId}/issues", memberToken)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(["PLAT-2", "PLAT-1"], issues.GetProperty("data").EnumerateArray().Select(i => i.GetProperty("reference").GetString()));
        Assert.Equal(JsonValueKind.Null, issues.GetProperty("data")[0].GetProperty("assignee").ValueKind);

        // Members without a grant neither see the project nor learn that it exists.
        var outsiderToken = await f.Authenticate(f.A.Id, outsider);
        Assert.Empty(await ProjectNames(f, outsiderToken));
        Assert.Equal(["Platform"], await ProjectNames(f, memberToken));
        Assert.Equal("ProjectNotFound", await Code(await f.Get($"/api/organizations/{f.A.Id}/projects/{projectId}/issues", outsiderToken)));
        Assert.Equal("ProjectNotFound", await Code(await CreateIssue(f, outsiderToken, projectId, "Sneaky")));

        // The route organization must be the session organization.
        Assert.Equal(HttpStatusCode.Forbidden, (await f.Get($"/api/organizations/{f.B.Id}/projects", admin)).StatusCode);
    }

    [Fact]
    public async Task CreatingAProject_RequiresThePermission_AndOnlyActiveMembers()
    {
        await using var f = new AuthApiFixture();
        await f.Initialize();
        var creator = await AddMember(f, "creator");
        var suspended = await AddMember(f, "suspended", OrganizationMembershipStatusEnum.Suspended);
        var plainToken = await f.Authenticate(f.A.Id, await AddMember(f, "plain"));
        Assert.Equal(HttpStatusCode.Forbidden, (await CreateProject(f, plainToken, "Platform", "PLAT")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await f.Get($"/api/organizations/{f.A.Id}/projects/candidates", plainToken)).StatusCode);

        await f.Db(async db =>
        {
            var permission = await db.Permissions.SingleAsync(p => p.Name == PermissionNames.ProjectsCreate);
            db.UserPermissions.Add(new UserPermission { OrganizationId = f.A.Id, UserId = creator.Id, PermissionId = permission.Id });
            await db.SaveChangesAsync();
        });
        var token = await f.Authenticate(f.A.Id, creator);
        // Candidates are active members only.
        Assert.Equal([creator.Id], await CandidateIds(f, token, "creator"));
        Assert.Empty(await CandidateIds(f, token, "suspended"));
        Assert.Equal("InvalidProjectMembers", await Code(await CreateProject(f, token, "Platform", "PLAT", suspended.Id)));
        Assert.Equal(0, await f.Db(db => db.Projects.CountAsync()));

        Assert.Equal(HttpStatusCode.Created, (await CreateProject(f, token, "Platform", "PLAT")).StatusCode);
        // The creator has access to the project they created.
        Assert.Equal(["Platform"], await ProjectNames(f, token));
    }

    [Fact]
    public async Task Issues_AreOnlyAssignedToActiveMembersWithAccess_AndPastAssignmentsGrantNothing()
    {
        await using var f = new AuthApiFixture();
        await f.Initialize();
        var member = await AddMember(f, "member");
        var outsider = await AddMember(f, "outsider");
        var admin = await f.Authenticate(f.A.Id);
        var projectId = (await (await CreateProject(f, admin, "Platform", "PLAT", member.Id)).Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.Created, (await CreateIssue(f, admin, projectId, "Assigned before", member.Id)).StatusCode);

        Assert.Equal("InvalidIssueAssignee", await Code(await CreateIssue(f, admin, projectId, "No access", outsider.Id)));
        Assert.Equal("InvalidIssueAssignee", await Code(await CreateIssue(f, admin, projectId, "Other org", f.Other.Id)));

        // Deactivation revokes the project grant but keeps the existing assignment as history.
        Assert.Equal(HttpStatusCode.NoContent, (await Send(f, admin, HttpMethod.Post, $"/api/organizations/{f.A.Id}/members/{member.Id}/deactivate")).StatusCode);
        Assert.Equal("InvalidIssueAssignee", await Code(await CreateIssue(f, admin, projectId, "After deactivation", member.Id)));
        var issues = await (await f.Get($"/api/organizations/{f.A.Id}/projects/{projectId}/issues", admin)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(member.Id, issues.GetProperty("data")[0].GetProperty("assignee").GetProperty("userId").GetGuid());

        // Reactivation restores the membership only, never the old project grant.
        Assert.Equal(HttpStatusCode.NoContent, (await Send(f, admin, HttpMethod.Post, $"/api/organizations/{f.A.Id}/members/{member.Id}/reactivate")).StatusCode);
        Assert.Equal("InvalidIssueAssignee", await Code(await CreateIssue(f, admin, projectId, "After reactivation", member.Id)));
        var memberToken = await f.Authenticate(f.A.Id, member);
        Assert.Empty(await ProjectNames(f, memberToken));
        Assert.Equal("ProjectNotFound", await Code(await f.Get($"/api/organizations/{f.A.Id}/projects/{projectId}/issues", memberToken)));
    }

    [Fact]
    public async Task IssueStatus_MovesBetweenOpenInProgressAndDone_ForPeopleWithAccess()
    {
        await using var f = new AuthApiFixture();
        await f.Initialize();
        var member = await AddMember(f, "member");
        var outsider = await AddMember(f, "outsider");
        var admin = await f.Authenticate(f.A.Id);
        var projectId = (await (await CreateProject(f, admin, "Platform", "PLAT", member.Id)).Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetGuid();
        var memberToken = await f.Authenticate(f.A.Id, member);
        var issueId = (await (await CreateIssue(f, memberToken, projectId, "Set up CI")).Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetGuid();
        var path = $"/api/organizations/{f.A.Id}/projects/{projectId}/issues/{issueId}/status";

        var moved = await Send(f, memberToken, HttpMethod.Put, path, new { status = "InProgress" });
        Assert.Equal(HttpStatusCode.OK, moved.StatusCode);
        Assert.Equal("InProgress", (await moved.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.OK, (await Send(f, admin, HttpMethod.Put, path, new { status = "Done" })).StatusCode);
        var issues = await (await f.Get($"/api/organizations/{f.A.Id}/projects/{projectId}/issues", memberToken)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Done", issues.GetProperty("data")[0].GetProperty("status").GetString());

        Assert.Equal("ValidationFailed", await Code(await Send(f, memberToken, HttpMethod.Put, path, new { status = "Closed" })));
        Assert.Equal("ValidationFailed", await Code(await Send(f, memberToken, HttpMethod.Put, path, new { })));
        Assert.Equal("InvalidIssueStatus", await Code(await Send(f, memberToken, HttpMethod.Put, path, new { status = 7 })));
        Assert.Equal("IssueNotFound", await Code(await Send(f, memberToken, HttpMethod.Put,
            $"/api/organizations/{f.A.Id}/projects/{projectId}/issues/{Guid.NewGuid()}/status", new { status = "Open" })));
        // People without access to the project can't move its issues or learn that it exists.
        var outsiderToken = await f.Authenticate(f.A.Id, outsider);
        Assert.Equal("ProjectNotFound", await Code(await Send(f, outsiderToken, HttpMethod.Put, path, new { status = "Open" })));
        issues = await (await f.Get($"/api/organizations/{f.A.Id}/projects/{projectId}/issues", admin)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Done", issues.GetProperty("data")[0].GetProperty("status").GetString());
    }

    internal static async Task<User> AddMember(AuthApiFixture f, string name,
        OrganizationMembershipStatusEnum status = OrganizationMembershipStatusEnum.Active)
    {
        var user = new User($"{name}-{Guid.NewGuid():N}@example.test", BCrypt.Net.BCrypt.HashPassword(AuthApiFixture.Password), true, name, "User");
        await f.Db(async db =>
        {
            db.Users.Add(user);
            db.OrganizationMemberships.Add(new OrganizationMembership { OrganizationId = f.A.Id, OrgUserId = user.Id, Status = status });
            await db.SaveChangesAsync();
        });
        return user;
    }

    internal static Task<HttpResponseMessage> CreateProject(AuthApiFixture f, string token, string name, string key, params Guid[] members) =>
        Send(f, token, HttpMethod.Post, $"/api/organizations/{f.A.Id}/projects",
            new CreateProjectDto { Name = name, Key = key, MemberUserIds = members.ToList() });

    internal static Task<HttpResponseMessage> CreateIssue(AuthApiFixture f, string token, Guid project, string title, Guid? assignee = null) =>
        Send(f, token, HttpMethod.Post, $"/api/organizations/{f.A.Id}/projects/{project}/issues",
            new CreateIssueDto { Title = title, AssigneeUserId = assignee });

    private static async Task<IEnumerable<string?>> ProjectNames(AuthApiFixture f, string token) =>
        (await (await f.Get($"/api/organizations/{f.A.Id}/projects", token)).Content.ReadFromJsonAsync<JsonElement>())
        .GetProperty("data").EnumerateArray().Select(p => p.GetProperty("name").GetString()).ToArray();

    private static async Task<IEnumerable<Guid>> CandidateIds(AuthApiFixture f, string token, string search) =>
        (await (await f.Get($"/api/organizations/{f.A.Id}/projects/candidates?search={search}", token)).Content.ReadFromJsonAsync<JsonElement>())
        .GetProperty("data").EnumerateArray().Select(p => p.GetProperty("userId").GetGuid()).ToArray();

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
