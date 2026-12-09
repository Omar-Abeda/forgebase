using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Forgebase.Application.Common.Queries;
using Forgebase.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Forgebase.Test.Integration;

public class AccessControlTests
{
    private static readonly Guid Read = Guid.Parse("90000000-0000-0000-0000-000000000001");
    private static readonly Guid Viewer = Guid.Parse("91000000-0000-0000-0000-000000000001");

    [Theory]
    [InlineData("role")]
    [InlineData("direct")]
    [InlineData("inherited")]
    [InlineData("system")]
    public async Task Guard_AllowsEachAlternative_OnlyInAssignedOrganization(string grant)
    {
        await using var f = new AuthApiFixture();
        await f.Initialize();
        var token = await Session(f, f.Main.Id, f.B.Id);
        await f.Db(async db => {
            if (grant == "direct") db.UserPermissions.Add(new UserPermission { UserId = f.Main.Id, OrganizationId = f.B.Id, PermissionId = Read });
            else if (grant == "system") db.UserRoles.Add(new UserRole { UserId = f.Main.Id, OrganizationId = f.B.Id, RoleId = Viewer });
            else {
                var role = new Role { Name = grant == "role" ? "Editor" : "Reader", NormalizedName = grant == "role" ? "EDITOR" : "READER", OrganizationId = f.B.Id };
                db.Roles.Add(role);
                await db.SaveChangesAsync();
                db.UserRoles.Add(new UserRole { UserId = f.Main.Id, OrganizationId = f.B.Id, RoleId = role.Id });
                if (grant == "inherited") db.RolePermissions.Add(new RolePermission { RoleId = role.Id, OrganizationId = f.B.Id, PermissionId = Read });
            }
            await db.SaveChangesAsync();
        });
        Assert.Equal(HttpStatusCode.OK, (await f.Get("/guard-probe/either", token)).StatusCode);
        Assert.Equal(grant == "role" ? HttpStatusCode.OK : HttpStatusCode.Forbidden, (await f.Get("/guard-probe/role", token)).StatusCode);
        Assert.Equal(grant == "role" ? HttpStatusCode.Forbidden : HttpStatusCode.OK, (await f.Get("/guard-probe/permission", token)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await f.Get("/guard-probe/empty", token)).StatusCode);
        // The same JWT sees the new session organization. Use a non-owner membership to verify isolation.
        await f.Db(async db => {
            (await db.OrganizationMemberships.SingleAsync(m => m.OrganizationId == f.A.Id && m.OrgUserId == f.Main.Id)).IsOwner = false;
            await db.SaveChangesAsync();
        });
        Assert.Equal(HttpStatusCode.OK, (await f.Get($"/api/auth/switch?organizationId={f.A.Id}", token)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await f.Get($"/guard-probe/either?organizationId={f.B.Id}", token)).StatusCode);
    }

    [Theory]
    [InlineData("suspended")]
    [InlineData("deleted-membership")]
    [InlineData("deleted-role")]
    [InlineData("deleted-permission")]
    [InlineData("revoked-session")]
    [InlineData("expired-session")]
    [InlineData("missing-organization")]
    [InlineData("deleted-organization")]
    [InlineData("deleted-user")]
    public async Task Guard_DeniesUnavailableAccess(string state)
    {
        await using var f = new AuthApiFixture();
        await f.Initialize();
        var token = await Session(f, f.Main.Id, f.B.Id);
        await f.Db(async db => {
            db.UserRoles.Add(new UserRole { UserId = f.Main.Id, OrganizationId = f.B.Id, RoleId = Viewer });
            var member = await db.OrganizationMemberships.SingleAsync(m => m.OrgUserId == f.Main.Id && m.OrganizationId == f.B.Id);
            if (state == "suspended") member.Status = OrganizationMembershipStatusEnum.Suspended;
            if (state == "deleted-membership") member.IsDeleted = true;
            if (state == "deleted-role") (await db.Roles.FindAsync(Viewer))!.IsDeleted = true;
            if (state == "deleted-permission") (await db.Permissions.FindAsync(Read))!.IsDeleted = true;
            if (state == "deleted-organization") (await db.Organizations.FindAsync(f.B.Id))!.IsDeleted = true;
            if (state == "deleted-user") (await db.Users.FindAsync(f.Main.Id))!.IsDeleted = true;
            var session = await db.Sessions.SingleAsync();
            if (state == "revoked-session") session.RevokedAtUtc = DateTime.UtcNow;
            if (state == "expired-session") session.ExpiresAtUtc = DateTime.UtcNow.AddMinutes(-1);
            if (state == "missing-organization") session.OrganizationId = null;
            await db.SaveChangesAsync();
        });
        var response = await f.Get("/guard-probe/permission", token);
        Assert.True(response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task RoleCrud_IsScoped_ValidatesPermissionIds_AndSystemRolesAreReadOnly()
    {
        await using var f = new AuthApiFixture();
        await f.Initialize();
        var token = await Session(f, f.Main.Id, f.A.Id);
        var created = await Send(f, HttpMethod.Post, "/api/roles", token, new SaveRoleDto { Name = "Editor", PermissionIds = [Read, Read] });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var role = (await created.Content.ReadFromJsonAsync<RoleDto>())!;
        Assert.Equal(f.A.Id, role.OrganizationId);
        Assert.Single(role.PermissionIds);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(f, HttpMethod.Post, "/api/roles", token, new SaveRoleDto { Name = " editor " })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(f, HttpMethod.Post, "/api/roles", token, new SaveRoleDto { Name = "Invalid", PermissionIds = [Guid.NewGuid()] })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(f, HttpMethod.Post, "/api/roles", token, new SaveRoleDto { Name = "Owner" })).StatusCode);
        var list = await (await f.Get("/api/roles?pageSize=1", token)).Content.ReadFromJsonAsync<PageResult<RoleDto>>();
        Assert.Equal(2, list!.TotalCount);
        Assert.Single(list.Data);
        Assert.Equal(HttpStatusCode.OK, (await Send(f, HttpMethod.Put, $"/api/roles/{role.Id}", token, new SaveRoleDto { Name = "Renamed", PermissionIds = [] })).StatusCode);
        var updated = await (await f.Get($"/api/roles/{role.Id}", token)).Content.ReadFromJsonAsync<RoleDto>();
        Assert.Equal("Renamed", updated!.Name);
        Assert.Empty(updated.PermissionIds);
        foreach (var method in new[] { HttpMethod.Put, HttpMethod.Delete })
            Assert.Equal(HttpStatusCode.BadRequest, (await Send(f, method, $"/api/roles/{Viewer}", token, new SaveRoleDto { Name = "Changed" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(f, HttpMethod.Delete, $"/api/roles/{role.Id}", token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await f.Get($"/api/roles/{role.Id}", token)).StatusCode);
        // No permission creation, update or deletion API exists.
        foreach (var method in new[] { HttpMethod.Post, HttpMethod.Put, HttpMethod.Delete })
            Assert.Equal(HttpStatusCode.MethodNotAllowed, (await Send(f, method, "/api/permissions", token, new { name = "made.up" })).StatusCode);
    }

    [Fact]
    public async Task Assignments_ReplaceAndRevoke_WithoutAffectingOtherOrganizations()
    {
        await using var f = new AuthApiFixture();
        await f.Initialize();
        await f.Db(async db => {
            db.OrganizationMemberships.Add(new OrganizationMembership { OrgUserId = f.Other.Id, OrganizationId = f.A.Id, Status = OrganizationMembershipStatusEnum.Active });
            db.UserPermissions.Add(new UserPermission { UserId = f.Other.Id, OrganizationId = f.Unrelated.Id, PermissionId = Read });
            await db.SaveChangesAsync();
        });
        var owner = await Session(f, f.Main.Id, f.A.Id);
        var member = await Session(f, f.Other.Id, f.A.Id);
        Assert.Equal(HttpStatusCode.Forbidden, (await f.Get("/api/roles", member)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(f, HttpMethod.Put, $"/api/roles/users/{f.Other.Id}", owner, new AssignRolesDto { RoleIds = [Viewer, Viewer] })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await f.Get("/api/roles", member)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(f, HttpMethod.Put, $"/api/permissions/users/{f.Other.Id}", member, new AssignPermissionsDto { PermissionIds = [Read] })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(f, HttpMethod.Put, $"/api/roles/users/{f.Other.Id}", owner, new AssignRolesDto())).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await f.Get("/api/roles", member)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(f, HttpMethod.Put, $"/api/permissions/users/{f.Other.Id}", owner, new AssignPermissionsDto { PermissionIds = [Read, Read] })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await f.Get("/api/roles", member)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(f, HttpMethod.Put, $"/api/permissions/users/{f.Other.Id}", owner, new AssignPermissionsDto())).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await f.Get("/api/roles", member)).StatusCode);
        await f.Db(async db => Assert.Single(await db.UserPermissions.Where(p => p.UserId == f.Other.Id && p.OrganizationId == f.Unrelated.Id).ToArrayAsync()));
    }

    [Fact]
    public async Task CrossOrganizationRolesAndNonMemberTargets_AreRejected()
    {
        await using var f = new AuthApiFixture();
        await f.Initialize();
        var token = await Session(f, f.Main.Id, f.A.Id);
        var foreign = new Role { OrganizationId = f.B.Id, Name = "Foreign", NormalizedName = "FOREIGN" };
        await f.Db(async db => { db.Roles.Add(foreign); await db.SaveChangesAsync(); });
        Assert.Equal(HttpStatusCode.NotFound, (await f.Get($"/api/roles/{foreign.Id}", token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(f, HttpMethod.Put, $"/api/roles/{foreign.Id}", token, new SaveRoleDto { Name = "Hijack" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(f, HttpMethod.Delete, $"/api/roles/{foreign.Id}", token)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(f, HttpMethod.Put, $"/api/roles/users/{f.Main.Id}", token, new AssignRolesDto { RoleIds = [foreign.Id] })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(f, HttpMethod.Put, $"/api/roles/users/{f.Other.Id}", token, new AssignRolesDto { RoleIds = [Viewer] })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(f, HttpMethod.Put, $"/api/permissions/users/{f.Other.Id}", token, new AssignPermissionsDto { PermissionIds = [Read] })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(f, HttpMethod.Put, $"/api/permissions/users/{f.Main.Id}", token, new AssignPermissionsDto { PermissionIds = [Guid.NewGuid()] })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await f.Get("/api/roles", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await f.Get("/guard-probe/either", null)).StatusCode);
    }

    private static async Task<string> Session(AuthApiFixture f, Guid userId, Guid? organizationId)
    {
        var session = new Session { UserId = userId, OrganizationId = organizationId, RefreshTokenHash = Guid.NewGuid().ToString(), ExpiresAtUtc = DateTime.UtcNow.AddDays(1) };
        await f.Db(async db => { db.Sessions.Add(session); await db.SaveChangesAsync(); });
        return f.Sign(userId, session.Id);
    }

    private static Task<HttpResponseMessage> Send(AuthApiFixture f, HttpMethod method, string path, string token, object? body = null)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body != null) request.Content = JsonContent.Create(body);
        return f.Client.SendAsync(request);
    }
}
