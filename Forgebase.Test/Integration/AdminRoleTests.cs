using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Forgebase.Domain.Entities;
using Forgebase.Infrastructure.Persistence.Seeding;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Forgebase.Test.Integration;

public class AdminRoleTests
{
    [Fact]
    public async Task OwnerAdmin_CanPromoteAndDemote_WithoutChangingOwnershipOrOtherRoles()
    {
        await using var f = new AuthApiFixture();
        await f.Initialize();
        await f.Db(async db => {
            db.OrganizationMemberships.Add(new OrganizationMembership { OrganizationId = f.A.Id, OrgUserId = f.Other.Id });
            db.UserRoles.Add(new UserRole { OrganizationId = f.A.Id, UserId = f.Other.Id,
                RoleId = Guid.Parse("91000000-0000-0000-0000-000000000001") });
            await db.SaveChangesAsync();
        });
        var owner = await f.Authenticate(f.A.Id);
        var member = await f.Authenticate(f.A.Id, f.Other);
        foreach (var action in new[] { "promote-admin", "promote-admin" })
            Assert.Equal(HttpStatusCode.NoContent, (await Send(f, owner, f.Other.Id, action)).StatusCode);
        var me = await (await f.Get("/api/auth/me", member)).Content.ReadFromJsonAsync<MeDto>();
        Assert.True(me!.IsAdmin);
        Assert.False(me.ActiveOrganization!.IsOwner);
        Assert.Equal(HttpStatusCode.OK, (await f.Get("/guard-probe/future", member)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(f, member, f.Main.Id, "demote-admin")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(f, member, f.Other.Id, "promote-admin")).StatusCode);
        var preserve = new HttpRequestMessage(HttpMethod.Put, $"/api/roles/users/{f.Other.Id}") {
            Content = JsonContent.Create(new AssignRolesDto { RoleIds = [Guid.Parse("91000000-0000-0000-0000-000000000001")] }) };
        preserve.Headers.Authorization = new AuthenticationHeaderValue("Bearer", member);
        Assert.Equal(HttpStatusCode.NoContent, (await f.Client.SendAsync(preserve)).StatusCode);
        Assert.True((await (await f.Get("/api/auth/me", member)).Content.ReadFromJsonAsync<MeDto>())!.IsAdmin);
        var replace = new HttpRequestMessage(HttpMethod.Put, $"/api/roles/users/{f.Other.Id}") {
            Content = JsonContent.Create(new AssignRolesDto { RoleIds = [AccessControlSeeder.AdminRoleId] }) };
        replace.Headers.Authorization = new AuthenticationHeaderValue("Bearer", member);
        Assert.Equal(HttpStatusCode.BadRequest, (await f.Client.SendAsync(replace)).StatusCode);
        foreach (var action in new[] { "demote-admin", "demote-admin" })
            Assert.Equal(HttpStatusCode.NoContent, (await Send(f, owner, f.Other.Id, action)).StatusCode);
        me = await (await f.Get("/api/auth/me", member)).Content.ReadFromJsonAsync<MeDto>();
        Assert.False(me!.IsAdmin);
        Assert.Equal(HttpStatusCode.Forbidden, (await f.Get("/guard-probe/future", member)).StatusCode);
        await f.Db(async db => {
            Assert.Single(await db.UserRoles.Where(r => r.UserId == f.Other.Id && r.OrganizationId == f.A.Id).ToListAsync());
            Assert.True(await db.UserRoles.AnyAsync(r => r.UserId == f.Other.Id && r.OrganizationId == f.Unrelated.Id && r.RoleId == AccessControlSeeder.AdminRoleId));
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Admin_CannotDemoteSelf_AndRetainsAdminAccess(bool isOwner)
    {
        await using var f = new AuthApiFixture();
        await f.Initialize();
        if (!isOwner)
            await f.Db(async db => {
                var membership = await db.OrganizationMemberships.SingleAsync(m =>
                    m.OrganizationId == f.A.Id && m.OrgUserId == f.Main.Id);
                membership.IsOwner = false;
                await db.SaveChangesAsync();
            });
        var token = await f.Authenticate(f.A.Id);
        var response = await Send(f, token, f.Main.Id, "demote-admin");
        Assert.Equal(isOwner ? HttpStatusCode.BadRequest : HttpStatusCode.Forbidden, response.StatusCode);
        if (isOwner)
        {
            var error = await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
            Assert.Equal("SelfDemotionNotAllowed", error.GetProperty("code").GetString());
        }
        var me = await (await f.Get("/api/auth/me", token)).Content.ReadFromJsonAsync<MeDto>();
        Assert.True(me!.IsAdmin);
        Assert.Equal(isOwner, me.ActiveOrganization!.IsOwner);
        await f.Db(async db => Assert.True(await db.UserRoles.AnyAsync(r =>
            r.OrganizationId == f.A.Id && r.UserId == f.Main.Id && r.RoleId == AccessControlSeeder.AdminRoleId)));
    }

    [Theory]
    [InlineData("promote-admin")]
    [InlineData("demote-admin")]
    public async Task OwnerWithoutAdmin_IsForbidden_AndTargetsMustBeActiveMembers(string action)
    {
        await using var f = new AuthApiFixture();
        await f.Initialize();
        var token = await f.Authenticate(f.A.Id);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(f, token, f.Other.Id, action)).StatusCode);
        await f.Db(async db => {
            db.OrganizationMemberships.Add(new OrganizationMembership { OrganizationId = f.A.Id, OrgUserId = f.Other.Id, Status = OrganizationMembershipStatusEnum.Suspended });
            await db.SaveChangesAsync();
        });
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(f, token, f.Other.Id, action)).StatusCode);
        await f.Db(async db => await db.UserRoles.Where(r => r.UserId == f.Main.Id && r.OrganizationId == f.A.Id).ExecuteDeleteAsync());
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(f, token, f.Main.Id, action)).StatusCode);
    }

    private static Task<HttpResponseMessage> Send(AuthApiFixture f, string token, Guid userId, string action)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/roles/users/{userId}/{action}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return f.Client.SendAsync(request);
    }
}
