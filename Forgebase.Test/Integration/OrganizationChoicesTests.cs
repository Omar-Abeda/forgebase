using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Forgebase.Test.Integration;

public sealed class OrganizationChoicesTests
{
    [Fact]
    public async Task Organizations_UsesTokenOnly_ReturnsActiveAlternativesAndTracksSwitch()
    {
        await using var fixture = new AuthApiFixture();
        await fixture.Initialize();
        var token = await fixture.Authenticate(fixture.A.Id);
        Guid sessionId = default;
        await fixture.Db(async db => sessionId = (await db.Sessions.SingleAsync()).Id);

        await AssertChoices(fixture, token, new(fixture.B.Id, fixture.B.Name, false));
        // Caller-supplied IDs cannot change whose organizations are returned.
        var injected = await fixture.Get($"/api/auth/organizations?userId={fixture.Other.Id}&organizationId={fixture.Unrelated.Id}", token);
        Assert.Equal(HttpStatusCode.OK, injected.StatusCode);
        Assert.Equal(new[] { new UserOrganizationDto(fixture.B.Id, fixture.B.Name, false) },
            await injected.Content.ReadFromJsonAsync<List<UserOrganizationDto>>());
        await fixture.Db(async db => Assert.Equal(fixture.A.Id, (await db.Sessions.SingleAsync()).OrganizationId));

        Assert.Equal(HttpStatusCode.OK, (await fixture.Get($"/api/auth/switch?organizationId={fixture.B.Id}", token)).StatusCode);
        await AssertChoices(fixture, token, new(fixture.A.Id, fixture.A.Name, true));
        await fixture.Db(async db =>
        {
            Assert.Equal(sessionId, (await db.Sessions.SingleAsync()).Id);
            Assert.Single(await db.Otps.ToListAsync());
        });
    }

    [Fact]
    public async Task Organizations_NoOtherActiveMemberships_ReturnsEmptyArray()
    {
        await using var fixture = new AuthApiFixture();
        await fixture.Initialize(1);
        var token = await fixture.Authenticate(fixture.A.Id);
        var response = await fixture.Get("/api/auth/organizations", token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty((await response.Content.ReadFromJsonAsync<List<UserOrganizationDto>>())!);
    }

    [Theory]
    [InlineData("unauthenticated")]
    [InlineData("revoked")]
    [InlineData("expired")]
    [InlineData("other-user-session")]
    public async Task Organizations_RejectsInvalidAuthentication(string state)
    {
        await using var fixture = new AuthApiFixture();
        await fixture.Initialize();
        string? token = null;
        if (state != "unauthenticated")
        {
            token = await fixture.Authenticate(fixture.A.Id);
            if (state == "other-user-session")
            {
                await fixture.Authenticate(fixture.Unrelated.Id, fixture.Other);
                await fixture.Db(async db => token = fixture.Sign(fixture.Main.Id,
                    (await db.Sessions.SingleAsync(s => s.UserId == fixture.Other.Id)).Id));
            }
            else await fixture.Db(async db =>
            {
                var session = await db.Sessions.SingleAsync();
                if (state == "revoked") session.RevokedAtUtc = DateTime.UtcNow;
                else session.ExpiresAtUtc = DateTime.UtcNow.AddMinutes(-1);
                await db.SaveChangesAsync();
            });
        }
        var response = await fixture.Get("/api/auth/organizations", token);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.DoesNotContain(fixture.B.Name, await response.Content.ReadAsStringAsync());
    }

    private static async Task AssertChoices(AuthApiFixture fixture, string token, UserOrganizationDto expected)
    {
        var response = await fixture.Get("/api/auth/organizations", token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var org = Assert.Single(body.EnumerateArray());
        Assert.Equal(new[] { "id", "isOwner", "name" }, org.EnumerateObject().Select(p => p.Name).OrderBy(n => n));
        Assert.Equal(expected.Id, org.GetProperty("id").GetGuid());
        Assert.Equal(expected.Name, org.GetProperty("name").GetString());
        Assert.Equal(expected.IsOwner, org.GetProperty("isOwner").GetBoolean());
    }
}
