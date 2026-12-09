using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Forgebase.Test.Integration;

public class OrganizationInvitationListingTests
{
    [Fact]
    public async Task List_RequiresActiveOwnerAndReturnsOnlyRequestedOrganizationPage()
    {
        await using var fixture = new AuthApiFixture();
        await fixture.Initialize();
        await fixture.Db(async db =>
        {
            for (var i = 0; i < 3; i++) db.Add(new OrganizationInvitation
            {
                OrganizationId = fixture.A.Id, InvitedByUserId = fixture.Main.Id,
                Email = $"person{i}@example.test", TokenHash = $"private-hash-{i}",
                LastSentAtUtc = DateTime.UtcNow, ExpiresAtUtc = DateTime.UtcNow.AddDays(1)
            });
            db.Add(new OrganizationInvitation
            {
                OrganizationId = fixture.Unrelated.Id, InvitedByUserId = fixture.Other.Id,
                Email = "private@example.test", TokenHash = "other-private-hash",
                ExpiresAtUtc = DateTime.UtcNow.AddDays(1)
            });
            await db.SaveChangesAsync();
        });
        var path = $"/api/organization-invitations?organizationId={fixture.A.Id}&page=2&pageSize=2";
        Assert.Equal(HttpStatusCode.Unauthorized, (await fixture.Get(path, null)).StatusCode);
        var token = await fixture.Authenticate(fixture.A.Id);
        var response = await fixture.Get(path, token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl!.NoStore);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2, json.GetProperty("page").GetInt32());
        Assert.Equal(2, json.GetProperty("pageSize").GetInt32());
        Assert.Equal(3, json.GetProperty("totalCount").GetInt32());
        Assert.Equal(2, json.GetProperty("totalPages").GetInt32());
        var item = Assert.Single(json.GetProperty("data").EnumerateArray());
        Assert.Equal(fixture.A.Id, item.GetProperty("organizationId").GetGuid());
        Assert.Equal("Pending", item.GetProperty("status").GetString());
        Assert.False(item.TryGetProperty("tokenHash", out _));
        foreach (var organization in new[] { fixture.B.Id, fixture.Suspended.Id, fixture.Unrelated.Id })
            Assert.Equal(HttpStatusCode.BadRequest, (await fixture.Get($"/api/organization-invitations?organizationId={organization}", token)).StatusCode);
        await fixture.Db(async db =>
        {
            var membership = await db.OrganizationMemberships.SingleAsync(m => m.OrganizationId == fixture.A.Id && m.OrgUserId == fixture.Main.Id);
            membership.IsOwner = false;
            await db.SaveChangesAsync();
        });
        var denied = await fixture.Get(path, token);
        Assert.Equal(HttpStatusCode.BadRequest, denied.StatusCode);
        Assert.Equal("2000", (await denied.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
    }
}
