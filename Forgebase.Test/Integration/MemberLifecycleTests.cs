using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Forgebase.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Forgebase.Test.Integration;

public class MemberLifecycleTests
{
    [Fact]
    public async Task Deactivate_RevokesAllGrantsAndOldToken_ReactivationRestoresOnlyMembership()
    {
        await using var f = new AuthApiFixture();
        await f.Initialize();
        Guid membershipId = default;
        await f.Db(async db => {
            var member = new OrganizationMembership { OrganizationId = f.A.Id, OrgUserId = f.Other.Id };
            db.Add(member);
            db.UserRoles.Add(new UserRole { OrganizationId = f.A.Id, UserId = f.Other.Id, RoleId = Guid.Parse("91000000-0000-0000-0000-000000000001") });
            db.UserPermissions.Add(new UserPermission { OrganizationId = f.A.Id, UserId = f.Other.Id, PermissionId = Guid.Parse("90000000-0000-0000-0000-000000000007") });
            foreach (var scope in Enum.GetValues<MembershipGrantScope>())
                db.Add(new MembershipScopedGrant { OrganizationId = f.A.Id, UserId = f.Other.Id, ResourceId = Guid.NewGuid(), Scope = scope });
            db.Add(new MembershipScopedGrant { OrganizationId = f.Unrelated.Id, UserId = f.Other.Id, ResourceId = Guid.NewGuid() });
            await db.SaveChangesAsync();
            membershipId = member.Id;
        });
        var admin = await f.Authenticate(f.A.Id);
        var target = await f.Authenticate(f.A.Id, f.Other);
        Assert.Equal(HttpStatusCode.OK, (await f.Get($"/api/organizations/{f.A.Id}/members", target)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(f, admin, f.A.Id, f.Other.Id, "deactivate")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await f.Get($"/api/organizations/{f.A.Id}/members", target)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(f, admin, f.A.Id, f.Other.Id, "deactivate")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(f, admin, f.A.Id, f.Other.Id, "role", new AssignRolesDto())).StatusCode);
        var listing = await (await f.Get($"/api/organizations/{f.A.Id}/members", admin)).Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        Assert.Contains(listing.GetProperty("data").EnumerateArray(), m => m.GetProperty("status").GetString() == "Suspended");
        Assert.Equal(HttpStatusCode.NoContent, (await Send(f, admin, f.A.Id, f.Other.Id, "reactivate")).StatusCode);
        await f.Db(async db => {
            var member = await db.OrganizationMemberships.SingleAsync(m => m.Id == membershipId);
            Assert.Equal(OrganizationMembershipStatusEnum.Active, member.Status);
            Assert.False(member.IsDeleted);
            Assert.Equal(4, await db.Set<MembershipScopedGrant>().CountAsync(g => g.OrganizationId == f.A.Id && g.RevokedAtUtc != null));
            Assert.Single(await db.Set<MembershipScopedGrant>().Where(g => g.OrganizationId == f.Unrelated.Id && g.RevokedAtUtc == null).ToListAsync());
            Assert.False(await db.UserRoles.AnyAsync(r => r.UserId == f.Other.Id && r.OrganizationId == f.A.Id));
            Assert.False(await db.UserPermissions.AnyAsync(r => r.UserId == f.Other.Id && r.OrganizationId == f.A.Id));
            var notification = Assert.Single(await db.Set<MembershipRevokedEvent>().ToListAsync());
            Assert.Equal(f.Main.Id, notification.ActorId);
            Assert.Null(notification.DeliveredAtUtc);
        });
        Assert.Equal(HttpStatusCode.Forbidden, (await f.Get($"/api/organizations/{f.A.Id}/members", target)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(f, admin, f.A.Id, f.Other.Id, "", method: HttpMethod.Delete)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(f, admin, f.A.Id, f.Other.Id, "reactivate")).StatusCode);
    }

    [Theory]
    [InlineData("deactivate", "members.deactivate")]
    [InlineData("reactivate", "members.reactivate")]
    [InlineData("", "members.remove")]
    [InlineData("role", "members.role.change")]
    public async Task EachAction_RequiresItsOwnPermission_AndRejectsOtherOrganization(string action, string permission)
    {
        await using var f = new AuthApiFixture();
        await f.Initialize();
        await f.Db(async db => {
            db.OrganizationMemberships.Add(new OrganizationMembership { OrganizationId = f.A.Id, OrgUserId = f.Other.Id,
                Status = action == "reactivate" ? OrganizationMembershipStatusEnum.Suspended : OrganizationMembershipStatusEnum.Active });
            await db.UserRoles.Where(r => r.OrganizationId == f.A.Id && r.UserId == f.Main.Id).ExecuteDeleteAsync();
            var read = await db.Permissions.SingleAsync(p => p.Name == PermissionNames.MembersRead);
            db.UserPermissions.Add(new UserPermission { OrganizationId = f.A.Id, UserId = f.Main.Id, PermissionId = read.Id });
            await db.SaveChangesAsync();
        });
        var token = await f.Authenticate(f.A.Id);
        var method = action == "" ? HttpMethod.Delete : action == "role" ? HttpMethod.Patch : HttpMethod.Post;
        var body = action == "role" ? new AssignRolesDto() : null;
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(f, token, f.A.Id, f.Other.Id, action, body, method)).StatusCode);
        await f.Db(async db => {
            db.UserPermissions.Add(new UserPermission { OrganizationId = f.A.Id, UserId = f.Main.Id,
                PermissionId = (await db.Permissions.SingleAsync(p => p.Name == permission)).Id });
            await db.SaveChangesAsync();
        });
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(f, token, f.B.Id, f.Other.Id, action, body, method)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(f, token, f.A.Id, f.Other.Id, action, body, method)).StatusCode);
    }

    [Fact]
    public async Task OwnerIsProtected_AndRoleRemovalAffectsExistingToken()
    {
        await using var f = new AuthApiFixture();
        await f.Initialize();
        await f.Db(async db => {
            db.Add(new OrganizationMembership { OrganizationId = f.A.Id, OrgUserId = f.Other.Id });
            db.UserRoles.Add(new UserRole { OrganizationId = f.A.Id, UserId = f.Other.Id, RoleId = Guid.Parse("91000000-0000-0000-0000-000000000001") });
            await db.SaveChangesAsync();
        });
        var admin = await f.Authenticate(f.A.Id);
        var member = await f.Authenticate(f.A.Id, f.Other);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(f, admin, f.A.Id, f.Main.Id, "deactivate")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(f, admin, f.A.Id, f.Main.Id, "", method: HttpMethod.Delete)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await f.Get("/api/roles", member)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(f, admin, f.A.Id, f.Other.Id, "role", new AssignRolesDto())).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await f.Get("/api/roles", member)).StatusCode);
    }

    private static Task<HttpResponseMessage> Send(AuthApiFixture f, string token, Guid organization, Guid user, string action,
        AssignRolesDto? body = null, HttpMethod? method = null)
    {
        var request = new HttpRequestMessage(method ?? (body is null ? HttpMethod.Post : HttpMethod.Patch),
            $"/api/organizations/{organization}/members/{user}" + (action == "" ? "" : $"/{action}"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null) request.Content = JsonContent.Create(body);
        return f.Client.SendAsync(request);
    }
}
