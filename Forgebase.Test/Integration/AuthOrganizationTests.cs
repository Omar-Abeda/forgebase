using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Forgebase.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Forgebase.Test.Integration;

public sealed class AuthOrganizationTests
{
    [Fact]
    public async Task Login_WrongOtpAttemptsPersist_AndConsumedOtpCannotBeReplayed()
    {
        await using var fixture = new AuthApiFixture();
        await fixture.Initialize();
        var request = new LoginDto
        {
            Email = fixture.Main.Email, Password = AuthApiFixture.Password, OrganizationId = fixture.A.Id
        };
        Assert.Equal(HttpStatusCode.OK, (await fixture.Client.PostAsJsonAsync("/api/auth/login", request)).StatusCode);
        string code = "";
        await fixture.Db(async db => code = (await db.Otps.SingleAsync()).OtpCode);
        request.Otp = code == "000000" ? "111111" : "000000";
        for (var attempt = 1; attempt <= 3; attempt++)
        {
            var response = await fixture.Client.PostAsJsonAsync("/api/auth/login", request);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal(attempt == 3 ? AuthenticationErrorCodes.OtpLocked : AuthenticationErrorCodes.InvalidOtp,
                (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
            await fixture.Db(async db =>
            {
                var otp = await db.Otps.SingleAsync();
                Assert.Equal(attempt, otp.Attempts);
                Assert.Equal(attempt == 3, otp.IsUsed);
                Assert.Empty(await db.Sessions.ToListAsync());
            });
        }
        var token = await fixture.Authenticate(fixture.A.Id);
        await AssertProfile(fixture, token, fixture.A, true);
        await fixture.Db(async db => request.Otp = (await db.Otps.SingleAsync(o => o.Attempts == 0)).OtpCode);
        var replay = await fixture.Client.PostAsJsonAsync("/api/auth/login", request);
        Assert.Equal(HttpStatusCode.BadRequest, replay.StatusCode);
        Assert.Equal(AuthenticationErrorCodes.InvalidOtp,
            (await replay.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        await fixture.Db(async db => Assert.Single(await db.Sessions.ToListAsync()));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Login_ExplicitActiveMembership_PersistsSelectionAndReturnsPrivateProfile(bool owner)
    {
        await using var fixture = new AuthApiFixture();
        await fixture.Initialize();
        var org = owner ? fixture.A : fixture.B;
        var token = await fixture.Authenticate(org.Id);
        await fixture.Db(async db =>
        {
            var session = Assert.Single(await db.Sessions.ToListAsync());
            Assert.Equal(fixture.Main.Id, session.UserId);
            Assert.Equal(org.Id, session.OrganizationId);
            Assert.True((await db.Otps.SingleAsync()).IsUsed);
        });
        await AssertProfile(fixture, token, org, owner);
    }

    [Fact]
    public async Task Login_OneActiveAndOneSuspendedMembership_AutomaticallySelectsActiveOrganization()
    {
        await using var fixture = new AuthApiFixture();
        await fixture.Initialize(1);
        var response = await fixture.Login(null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(body.ValueKind == JsonValueKind.Object && body.TryGetProperty("accessToken", out _),
            "A single active membership must complete login with tokens, not return an organization list.");
        await fixture.Db(async db => Assert.Equal(fixture.A.Id, (await db.Sessions.SingleAsync()).OrganizationId));
        await AssertProfile(fixture, body.GetProperty("accessToken").GetString()!, fixture.A, true);
    }

    [Fact]
    public async Task Login_MultipleActiveMemberships_ReturnsChoicesWithoutSilentlySelecting()
    {
        await using var fixture = new AuthApiFixture();
        await fixture.Initialize();
        var response = await fixture.Client.PostAsJsonAsync("/api/auth/login", new LoginDto
        {
            Email = fixture.Main.Email, Password = AuthApiFixture.Password
        });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var choices = await response.Content.ReadFromJsonAsync<List<UserOrganizationDto>>();
        Assert.NotNull(choices);
        Assert.Equal(new[] { new UserOrganizationDto(fixture.A.Id, fixture.A.Name, true),
            new UserOrganizationDto(fixture.B.Id, fixture.B.Name, false) }, choices.OrderBy(o => o.Name));
        await fixture.Db(async db =>
        {
            Assert.Empty(await db.Sessions.ToListAsync());
            Assert.Empty(await db.Otps.ToListAsync());
        });
        Assert.Null(await fixture.EmailBody(fixture.Main.Email));
        // Organization selection precedes the OTP challenge; choosing an entry starts authentication.
        var token = await fixture.Authenticate(fixture.B.Id);
        await AssertProfile(fixture, token, fixture.B, false);
    }

    [Fact]
    public async Task Login_ZeroActiveMemberships_CreatesAccountSession()
    {
        await using var fixture = new AuthApiFixture();
        await fixture.Initialize(0);
        var response = await fixture.Login(null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(string.IsNullOrEmpty(body.GetProperty("accessToken").GetString()));
        await fixture.Db(async db => Assert.Null((await db.Sessions.SingleAsync()).OrganizationId));
    }

    [Theory]
    [InlineData("suspended")]
    [InlineData("unrelated")]
    [InlineData("nonexistent")]
    public async Task Login_RejectedSelection_DoesNotPersistScopeOrDiscloseOrganization(string selection)
    {
        await using var fixture = new AuthApiFixture();
        await fixture.Initialize();
        var id = Selection(fixture, selection);
        var response = await fixture.Client.PostAsJsonAsync("/api/auth/login", new LoginDto
        {
            Email = fixture.Main.Email, Password = AuthApiFixture.Password, OrganizationId = id
        });
        // Invalid selection must be rejected before issuing an OTP or creating a session.
        await fixture.Db(async db =>
        {
            Assert.Empty(await db.Sessions.ToListAsync());
            Assert.Empty(await db.Otps.ToListAsync());
        });
        Assert.Null(await fixture.EmailBody(fixture.Main.Email));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(AuthenticationErrorCodes.MembershipNotFound, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        AssertNoOrganizationData(await response.Content.ReadAsStringAsync(), fixture);

    }

    [Fact]
    public async Task Me_MembershipSuspendedAfterLogin_ReturnsUserWithNullActiveOrganization()
    {
        await using var fixture = new AuthApiFixture();
        await fixture.Initialize();
        var token = await fixture.Authenticate(fixture.A.Id);
        await fixture.Db(async db =>
        {
            (await db.OrganizationMemberships.SingleAsync(m => m.OrgUserId == fixture.Main.Id && m.OrganizationId == fixture.A.Id)).Status = OrganizationMembershipStatusEnum.Suspended;
            await db.SaveChangesAsync();
        });
        var profile = await ReadProfile(fixture, token);
        Assert.Equal(fixture.Main.Id, profile.GetProperty("id").GetGuid());
        Assert.Equal(JsonValueKind.Null, profile.GetProperty("activeOrganization").ValueKind);
    }

    [Fact]
    public async Task Me_ValidSessionWithoutSelection_ReturnsNullActiveOrganization()
    {
        await using var fixture = new AuthApiFixture();
        await fixture.Initialize();
        var token = await fixture.Authenticate(fixture.A.Id);
        await fixture.Db(async db =>
        {
            (await db.Sessions.SingleAsync()).OrganizationId = null;
            await db.SaveChangesAsync();
        });
        var profile = await ReadProfile(fixture, token);
        Assert.Equal(fixture.Main.Id, profile.GetProperty("id").GetGuid());
        Assert.Equal(fixture.Main.FirstName, profile.GetProperty("firstName").GetString());
        Assert.Equal(fixture.Main.LastName, profile.GetProperty("lastName").GetString());
        Assert.Equal(fixture.Main.Email, profile.GetProperty("email").GetString());
        Assert.Equal(JsonValueKind.Null, profile.GetProperty("activeOrganization").ValueKind);
        Assert.Equal(HttpStatusCode.OK, (await fixture.Get($"/api/auth/switch?organizationId={fixture.B.Id}", token)).StatusCode);
        await AssertProfile(fixture, token, fixture.B, false);
    }

    [Theory]
    [InlineData("unauthenticated")]
    [InlineData("revoked")]
    [InlineData("expired")]
    [InlineData("other-user-session")]
    public async Task Me_RejectsMissingAuthenticationOrInvalidSession(string state)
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
                if (state == "expired") session.ExpiresAtUtc = DateTime.UtcNow.AddMinutes(-1);
                await db.SaveChangesAsync();
            });
        }
        Assert.Equal(HttpStatusCode.Unauthorized, (await fixture.Get("/api/auth/me", token)).StatusCode);
    }

    [Fact]
    public async Task Switch_ChangesOrganizationAndOwnershipInSameSession_AndIsRepeatable()
    {
        await using var fixture = new AuthApiFixture();
        await fixture.Initialize();
        var token = await fixture.Authenticate(fixture.A.Id);
        await AssertProfile(fixture, token, fixture.A, true);
        Session original = null!;
        await fixture.Db(async db => original = await db.Sessions.AsNoTracking().SingleAsync());
        for (var attempt = 0; attempt < 2; attempt++)
        {
            Assert.Equal(HttpStatusCode.OK, (await fixture.Get($"/api/auth/switch?organizationId={fixture.B.Id}", token)).StatusCode);
            await AssertProfile(fixture, token, fixture.B, false);
            await fixture.Db(async db =>
            {
                var session = Assert.Single(await db.Sessions.ToListAsync());
                Assert.Equal(original.Id, session.Id);
                Assert.Equal(original.UserId, session.UserId);
                Assert.Equal(original.RefreshTokenHash, session.RefreshTokenHash);
                Assert.Equal(original.ExpiresAtUtc, session.ExpiresAtUtc);
                Assert.Equal(fixture.B.Id, session.OrganizationId);
                Assert.Null(session.RevokedAtUtc);
                Assert.Single(await db.Otps.ToListAsync());
            });
        }
    }

    [Theory]
    [InlineData("suspended")]
    [InlineData("unrelated")]
    [InlineData("nonexistent")]
    public async Task Switch_RejectedSelection_PreservesPreviousOrganization(string selection)
    {
        await using var fixture = new AuthApiFixture();
        await fixture.Initialize();
        var token = await fixture.Authenticate(fixture.A.Id);
        Guid sessionId = default;
        await fixture.Db(async db => sessionId = (await db.Sessions.SingleAsync()).Id);
        HttpResponseMessage? response = null;
        var error = await Record.ExceptionAsync(async () =>
            response = await fixture.Get($"/api/auth/switch?organizationId={Selection(fixture, selection)}", token));
        await AssertProfile(fixture, token, fixture.A, true);
        await fixture.Db(async db =>
        {
            var session = Assert.Single(await db.Sessions.ToListAsync());
            Assert.Equal(sessionId, session.Id);
            Assert.Equal(fixture.A.Id, session.OrganizationId);
        });
        Assert.True(error is null, $"Switch threw an unmapped {error?.GetType().Name}; no HTTP error contract was returned.");
        Assert.NotNull(response);
        Assert.False(response.IsSuccessStatusCode);
        AssertNoOrganizationData(await response.Content.ReadAsStringAsync(), fixture);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(AuthenticationErrorCodes.MembershipNotFound, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
    }

    private static Guid Selection(AuthApiFixture fixture, string selection) => selection switch
    { "suspended" => fixture.Suspended.Id, "unrelated" => fixture.Unrelated.Id, _ => Guid.NewGuid() };

    private static void AssertNoOrganizationData(string body, AuthApiFixture fixture)
    {
        foreach (var org in new[] { fixture.A, fixture.B, fixture.Suspended, fixture.Unrelated })
        {
            Assert.DoesNotContain(org.Id.ToString(), body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(org.Name, body, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static async Task<JsonElement> ReadProfile(AuthApiFixture fixture, string token)
    {
        var response = await fixture.Get("/api/auth/me", token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task AssertProfile(AuthApiFixture fixture, string token, Organization organization, bool owner)
    {
        var profile = await ReadProfile(fixture, token);
        Assert.Equal(new[] { "activeOrganization", "email", "firstName", "id", "isAdmin", "lastName", "permissions" },
            profile.EnumerateObject().Select(p => p.Name).OrderBy(n => n));
        Assert.Equal(fixture.Main.Id, profile.GetProperty("id").GetGuid());
        Assert.Equal(fixture.Main.FirstName, profile.GetProperty("firstName").GetString());
        Assert.Equal(fixture.Main.LastName, profile.GetProperty("lastName").GetString());
        Assert.Equal(fixture.Main.Email, profile.GetProperty("email").GetString());
        var org = profile.GetProperty("activeOrganization");
        Assert.Equal(new[] { "id", "isOwner", "name" }, org.EnumerateObject().Select(p => p.Name).OrderBy(n => n));
        Assert.Equal(organization.Id, org.GetProperty("id").GetGuid());
        Assert.Equal(organization.Name, org.GetProperty("name").GetString());
        Assert.Equal(owner, org.GetProperty("isOwner").GetBoolean());
        Assert.DoesNotContain(token, profile.GetRawText());
        Assert.DoesNotContain(fixture.Main.PasswordHash, profile.GetRawText());
        await fixture.Db(async db => Assert.DoesNotContain((await db.Sessions.SingleAsync(s => s.UserId == fixture.Main.Id)).Id.ToString(), profile.GetRawText()));
    }
}
