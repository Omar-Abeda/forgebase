using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Forgebase.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Forgebase.Test.Integration;

public class EffectivePermissionsTests
{
    private static readonly Guid Read = Guid.Parse("90000000-0000-0000-0000-000000000001");
    private static readonly Guid Manage = Guid.Parse("90000000-0000-0000-0000-000000000002");
    private static readonly Guid Invite = Guid.Parse("90000000-0000-0000-0000-000000000006");

    [Fact]
    public async Task Owner_HasAccessWithoutPermissionRows_OnlyInOwnedOrganization()
    {
        await using var f = new AuthApiFixture(); await f.Initialize();
        await f.Db(async db => {
            await db.RolePermissions.ExecuteDeleteAsync();
            await db.Permissions.ExecuteDeleteAsync();
        });
        var token = await f.Authenticate(f.A.Id);
        var owner = await (await f.Get("/api/auth/me", token)).Content.ReadFromJsonAsync<MeDto>();
        Assert.True(owner!.IsOwner);
        Assert.Empty(owner.Permissions);
        Assert.Equal(HttpStatusCode.OK, (await f.Get("/guard-probe/future", token)).StatusCode);
        var member = await (await f.Get($"/api/auth/switch?organizationId={f.B.Id}", token)).Content.ReadFromJsonAsync<MeDto>();
        Assert.False(member!.IsOwner);
        Assert.Empty(member.Permissions);
        Assert.Equal(HttpStatusCode.Forbidden, (await f.Get("/guard-probe/future", token)).StatusCode);
    }

    [Fact]
    public async Task FormerOwner_DoesNotInheritLegacyOwnerRolePermissions()
    {
        await using var f = new AuthApiFixture(); await f.Initialize();
        await f.Db(async db => {
            var role = new Role { Name = "Owner", NormalizedName = "OWNER" };
            db.Roles.Add(role); await db.SaveChangesAsync();
            db.UserRoles.Add(new UserRole { OrganizationId = f.B.Id, UserId = f.Main.Id, RoleId = role.Id });
            db.RolePermissions.Add(new RolePermission { RoleId = role.Id, PermissionId = Read });
            await db.SaveChangesAsync();
        });
        var token = await f.Authenticate(f.B.Id);
        var member = await (await f.Get("/api/auth/me", token)).Content.ReadFromJsonAsync<MeDto>();
        Assert.False(member!.IsOwner);
        Assert.Empty(member.Permissions);
        Assert.Equal(HttpStatusCode.Forbidden, (await f.Get("/guard-probe/permission", token)).StatusCode);
    }

    [Fact]
    public async Task Me_UnionsDirectAndMultipleRolePermissions_AndSwitchesOrganizationWithoutExposingRoles()
    {
        await using var f = new AuthApiFixture(); await f.Initialize();
        await f.Db(async db => {
            var role1 = new Role { Name = "Reader", NormalizedName = "READER", OrganizationId = f.B.Id };
            var role2 = new Role { Name = "Manager", NormalizedName = "MANAGER", OrganizationId = f.B.Id };
            db.AddRange(role1, role2); await db.SaveChangesAsync();
            db.UserRoles.AddRange(new UserRole { OrganizationId = f.B.Id, UserId = f.Main.Id, RoleId = role1.Id }, new UserRole { OrganizationId = f.B.Id, UserId = f.Main.Id, RoleId = role2.Id });
            db.RolePermissions.AddRange(new RolePermission { OrganizationId = f.B.Id, RoleId = role1.Id, PermissionId = Read }, new RolePermission { OrganizationId = f.B.Id, RoleId = role2.Id, PermissionId = Manage });
            db.UserPermissions.AddRange(new UserPermission { OrganizationId = f.B.Id, UserId = f.Main.Id, PermissionId = Read }, new UserPermission { OrganizationId = f.B.Id, UserId = f.Main.Id, PermissionId = Invite });
            await db.SaveChangesAsync();
        });
        var token = await f.Authenticate(f.B.Id);
        var json = await (await f.Get("/api/auth/me", token)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(json.TryGetProperty("roles", out _));
        Assert.False(json.GetProperty("isOwner").GetBoolean());
        Assert.False(json.GetProperty("activeOrganization").GetProperty("isOwner").GetBoolean());
        Assert.Equal(new[] { "invitations.manage", "roles.manage", "roles.read" }, json.GetProperty("permissions").EnumerateArray().Select(p => p.GetString()));
        var owner = await (await f.Get($"/api/auth/switch?organizationId={f.A.Id}", token)).Content.ReadFromJsonAsync<MeDto>();
        Assert.True(owner!.ActiveOrganization!.IsOwner);
        Assert.True(owner.IsOwner);
        Assert.Empty(owner.Permissions);
        var member = await (await f.Get($"/api/auth/switch?organizationId={f.B.Id}", token)).Content.ReadFromJsonAsync<MeDto>();
        Assert.False(member!.IsOwner);
        Assert.DoesNotContain(PermissionNames.PermissionsAssign, member.Permissions);
        await f.Db(async db => {
            await db.UserPermissions.Where(p => p.OrganizationId == f.B.Id).ExecuteDeleteAsync();
            await db.Roles.Where(r => r.OrganizationId == f.B.Id).ExecuteUpdateAsync(s => s.SetProperty(r => r.IsDeleted, true));
        });
        var revoked = await (await f.Get("/api/auth/me", token)).Content.ReadFromJsonAsync<MeDto>();
        Assert.Empty(revoked!.Permissions);
    }

    [Fact]
    public async Task InvitationPermission_AllowsNonOwner_AndRevocationIsEnforced()
    {
        await using var f = new AuthApiFixture(); await f.Initialize();
        var token = await f.Authenticate(f.B.Id);
        var path = $"/api/organization-invitations?organizationId={f.B.Id}";
        Assert.Equal(HttpStatusCode.Forbidden, (await f.Get(path, token)).StatusCode);
        await f.Db(async db => { db.UserPermissions.Add(new UserPermission { OrganizationId = f.B.Id, UserId = f.Main.Id, PermissionId = Invite }); await db.SaveChangesAsync(); });
        Assert.Equal(HttpStatusCode.OK, (await f.Get(path, token)).StatusCode);
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/organization-invitations") {
            Content = JsonContent.Create(new InviteToOrgDto { OrganizationId = f.B.Id, Email = "invited@example.test" }) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        Assert.Equal(HttpStatusCode.NoContent, (await f.Client.SendAsync(request)).StatusCode);
        await f.Db(async db => await db.UserPermissions.Where(p => p.OrganizationId == f.B.Id).ExecuteDeleteAsync());
        Assert.Equal(HttpStatusCode.Forbidden, (await f.Get(path, token)).StatusCode);
    }

    [Fact]
    public async Task Members_UsesSessionScopeAndPermission()
    {
        await using var f = new AuthApiFixture(); await f.Initialize();
        var token = await f.Authenticate(f.A.Id);
        var result = await (await f.Get("/api/roles/members?pageSize=1", token)).Content.ReadFromJsonAsync<Forgebase.Application.Common.Queries.PageResult<OrganizationMemberDto>>();
        Assert.Equal(f.Main.Id, Assert.Single(result!.Data).Id);
        Assert.Equal(HttpStatusCode.OK, (await f.Get($"/api/auth/switch?organizationId={f.B.Id}", token)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await f.Get("/api/roles/members", token)).StatusCode);
    }
}
