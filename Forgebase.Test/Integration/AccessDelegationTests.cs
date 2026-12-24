using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Forgebase.Domain.Entities;
using Forgebase.Infrastructure.Persistence.Seeding;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Forgebase.Test.Integration;

// Regression tests for privilege escalation through delegated access management.
public class AccessDelegationTests
{
    [Fact]
    public async Task PermissionAssigner_CannotGrantThemselvesOrOthersPermissionsTheyDoNotHold()
    {
        await using var f = new AuthApiFixture();
        await f.Initialize();
        var assigner = await AddMember(f, "assigner");
        var target = await AddMember(f, "target");
        await Grant(f, assigner, PermissionNames.PermissionsAssign, PermissionNames.MembersRead);
        var token = await f.Authenticate(f.A.Id, assigner);
        var everything = await f.Db(async db => await db.Permissions.Select(p => p.Id).ToListAsync());
        var membersRead = await PermissionId(f, PermissionNames.MembersRead);
        var rolesManage = await PermissionId(f, PermissionNames.RolesManage);

        // The reported escalation: granting yourself every permission.
        Assert.Equal("SelfAccessChangeNotAllowed", await Code(await Send(f, token, HttpMethod.Put,
            $"/api/permissions/users/{assigner.Id}", new AssignPermissionsDto { PermissionIds = everything })));
        Assert.Equal("PermissionDelegationNotAllowed", await Code(await Send(f, token, HttpMethod.Put,
            $"/api/permissions/users/{target.Id}", new AssignPermissionsDto { PermissionIds = [membersRead, rolesManage] })));
        await f.Db(async db => Assert.False(await db.UserPermissions.AnyAsync(p => p.UserId == target.Id)));
        Assert.Equal(2, await f.Db(db => db.UserPermissions.CountAsync(p => p.UserId == assigner.Id)));

        // Permissions the assigner holds can still be delegated and revoked.
        Assert.Equal(HttpStatusCode.NoContent, (await Send(f, token, HttpMethod.Put, $"/api/permissions/users/{target.Id}",
            new AssignPermissionsDto { PermissionIds = [membersRead] })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(f, token, HttpMethod.Put, $"/api/permissions/users/{target.Id}",
            new AssignPermissionsDto())).StatusCode);

        // Someone else's permission outside the assigner's own set cannot be removed either.
        await Grant(f, target, PermissionNames.RolesManage);
        Assert.Equal("PermissionDelegationNotAllowed", await Code(await Send(f, token, HttpMethod.Put,
            $"/api/permissions/users/{target.Id}", new AssignPermissionsDto())));
    }

    [Fact]
    public async Task RoleAssigner_CannotUseRolesToGainOrGrantPermissionsTheyDoNotHold()
    {
        await using var f = new AuthApiFixture();
        await f.Initialize();
        var assigner = await AddMember(f, "assigner");
        var target = await AddMember(f, "target");
        await Grant(f, assigner, PermissionNames.RolesAssign, PermissionNames.MembersRoleChange, PermissionNames.MembersRead);
        var powerful = await AddRole(f, "Powerful", PermissionNames.RolesManage, PermissionNames.PermissionsAssign);
        var reader = await AddRole(f, "Reader", PermissionNames.MembersRead);
        var token = await f.Authenticate(f.A.Id, assigner);

        Assert.Equal("SelfAccessChangeNotAllowed", await Code(await Send(f, token, HttpMethod.Put,
            $"/api/roles/users/{assigner.Id}", new AssignRolesDto { RoleIds = [powerful] })));
        Assert.Equal("SelfAccessChangeNotAllowed", await Code(await Send(f, token, HttpMethod.Patch,
            $"/api/organizations/{f.A.Id}/members/{assigner.Id}/role", new AssignRolesDto { RoleIds = [powerful] })));
        Assert.Equal("PermissionDelegationNotAllowed", await Code(await Send(f, token, HttpMethod.Put,
            $"/api/roles/users/{target.Id}", new AssignRolesDto { RoleIds = [powerful] })));
        Assert.Equal("PermissionDelegationNotAllowed", await Code(await Send(f, token, HttpMethod.Patch,
            $"/api/organizations/{f.A.Id}/members/{target.Id}/role", new AssignRolesDto { RoleIds = [powerful] })));
        await f.Db(async db => Assert.False(await db.UserRoles.AnyAsync(r => r.RoleId == powerful)));

        Assert.Equal(HttpStatusCode.NoContent, (await Send(f, token, HttpMethod.Put, $"/api/roles/users/{target.Id}",
            new AssignRolesDto { RoleIds = [reader] })).StatusCode);
    }

    [Fact]
    public async Task RoleManager_CannotBuildOrEditRolesWithPermissionsTheyDoNotHold()
    {
        await using var f = new AuthApiFixture();
        await f.Initialize();
        var manager = await AddMember(f, "manager");
        await Grant(f, manager, PermissionNames.RolesManage, PermissionNames.RolesRead);
        var heldRole = await AddRole(f, "Held", PermissionNames.RolesRead);
        await f.Db(async db => {
            db.UserRoles.Add(new UserRole { OrganizationId = f.A.Id, UserId = manager.Id, RoleId = heldRole });
            await db.SaveChangesAsync();
        });
        var token = await f.Authenticate(f.A.Id, manager);
        var rolesRead = await PermissionId(f, PermissionNames.RolesRead);
        var permissionsAssign = await PermissionId(f, PermissionNames.PermissionsAssign);

        Assert.Equal("PermissionDelegationNotAllowed", await Code(await Send(f, token, HttpMethod.Post, "/api/roles",
            new SaveRoleDto { Name = "Escalation", PermissionIds = [permissionsAssign] })));
        // Editing a role the manager already holds is the self-escalation path through roles.manage.
        Assert.Equal("PermissionDelegationNotAllowed", await Code(await Send(f, token, HttpMethod.Put, $"/api/roles/{heldRole}",
            new SaveRoleDto { Name = "Held", PermissionIds = [rolesRead, permissionsAssign] })));
        await f.Db(async db => Assert.Single(await db.RolePermissions.Where(p => p.RoleId == heldRole).ToListAsync()));

        Assert.Equal(HttpStatusCode.Created, (await Send(f, token, HttpMethod.Post, "/api/roles",
            new SaveRoleDto { Name = "Readers", PermissionIds = [rolesRead] })).StatusCode);
        var foreign = await AddRole(f, "Foreign", PermissionNames.PermissionsAssign);
        Assert.Equal("PermissionDelegationNotAllowed", await Code(await Send(f, token, HttpMethod.Delete, $"/api/roles/{foreign}")));
    }

    [Theory]
    [InlineData("deactivate")]
    [InlineData("remove")]
    public async Task OnlyTheOwnerCanDeactivateOrRemoveAnAdmin(string action)
    {
        await using var f = new AuthApiFixture();
        await f.Initialize();
        var admin = await AddMember(f, "admin");
        var operatorUser = await AddMember(f, "operator");
        await f.Db(async db => {
            db.UserRoles.Add(new UserRole { OrganizationId = f.A.Id, UserId = admin.Id, RoleId = AccessControlSeeder.AdminRoleId });
            await db.SaveChangesAsync();
        });
        await Grant(f, operatorUser, PermissionNames.MembersDeactivate, PermissionNames.MembersRemove, PermissionNames.MembersRead);
        var operatorToken = await f.Authenticate(f.A.Id, operatorUser);
        var method = action == "remove" ? HttpMethod.Delete : HttpMethod.Post;
        var path = $"/api/organizations/{f.A.Id}/members/{admin.Id}" + (action == "remove" ? "" : "/deactivate");

        var refused = await Send(f, operatorToken, method, path);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal("AdminProtected", await Code(refused));
        await f.Db(async db => {
            Assert.Equal(OrganizationMembershipStatusEnum.Active,
                (await db.OrganizationMemberships.SingleAsync(m => m.OrgUserId == admin.Id && m.OrganizationId == f.A.Id)).Status);
            Assert.Empty(await db.Set<MembershipRevokedEvent>().ToListAsync());
        });
        var members = await (await f.Get($"/api/organizations/{f.A.Id}/members", operatorToken)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(members.GetProperty("data").EnumerateArray().Single(m => m.GetProperty("userId").GetGuid() == admin.Id).GetProperty("isAdmin").GetBoolean());

        // Ordinary members remain manageable with the permission; the owner can act on admins.
        Assert.Equal(HttpStatusCode.NoContent, (await Send(f, operatorToken, method,
            $"/api/organizations/{f.A.Id}/members/{(await AddMember(f, "plain")).Id}" + (action == "remove" ? "" : "/deactivate"))).StatusCode);
        var owner = await f.Authenticate(f.A.Id);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(f, owner, method, path)).StatusCode);
    }

    private static async Task<User> AddMember(AuthApiFixture f, string name)
    {
        var user = new User($"{name}-{Guid.NewGuid():N}@example.test", BCrypt.Net.BCrypt.HashPassword(AuthApiFixture.Password), true, name, "User");
        await f.Db(async db => {
            db.Users.Add(user);
            db.OrganizationMemberships.Add(new OrganizationMembership { OrganizationId = f.A.Id, OrgUserId = user.Id });
            await db.SaveChangesAsync();
        });
        return user;
    }

    private static Task Grant(AuthApiFixture f, User user, params string[] permissions) => f.Db(async db => {
        foreach (var name in permissions)
            db.UserPermissions.Add(new UserPermission { OrganizationId = f.A.Id, UserId = user.Id,
                PermissionId = (await db.Permissions.SingleAsync(p => p.Name == name)).Id });
        await db.SaveChangesAsync();
    });

    private static async Task<Guid> AddRole(AuthApiFixture f, string name, params string[] permissions)
    {
        var role = new Role { Id = Guid.NewGuid(), OrganizationId = f.A.Id, Name = name, NormalizedName = name.ToUpperInvariant() };
        await f.Db(async db => {
            db.Roles.Add(role);
            foreach (var permission in permissions)
                db.RolePermissions.Add(new RolePermission { OrganizationId = f.A.Id, RoleId = role.Id,
                    PermissionId = (await db.Permissions.SingleAsync(p => p.Name == permission)).Id });
            await db.SaveChangesAsync();
        });
        return role.Id;
    }

    private static Task<Guid> PermissionId(AuthApiFixture f, string name) =>
        f.Db(db => db.Permissions.Where(p => p.Name == name).Select(p => p.Id).SingleAsync());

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
