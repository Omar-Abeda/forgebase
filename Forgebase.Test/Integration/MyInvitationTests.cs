using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Forgebase.Application.Common.Queries;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Forgebase.Test.Integration;

public class MyInvitationTests
{
    [Fact]
    public async Task Inbox_IsAuthenticatedPaginatedAndScopedToAccountWithoutOrganization()
    {
        await using var fixture = new AuthApiFixture();
        await fixture.Initialize(0);
        await Seed(fixture, fixture.Main.Email.ToUpperInvariant());
        await Seed(fixture, fixture.Main.Email);
        await Seed(fixture, fixture.Other.Email);
        Assert.Equal(HttpStatusCode.Unauthorized, (await fixture.Get("/api/organization-invitations/mine", null)).StatusCode);
        var login = await fixture.Login(null);
        var token = (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString();
        var response = await fixture.Get("/api/organization-invitations/mine?page=1&pageSize=1", token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var page = await response.Content.ReadFromJsonAsync<PageResult<MyOrganizationInvitation>>();
        Assert.Equal(2, page!.TotalCount);
        Assert.Single(page.Data);
        Assert.Equal(fixture.A.Name, page.Data[0].OrganizationName);
        var second = await (await fixture.Get("/api/organization-invitations/mine?page=2&pageSize=1", token))
            .Content.ReadFromJsonAsync<PageResult<MyOrganizationInvitation>>();
        Assert.NotEqual(page.Data[0].Id, second!.Data[0].Id);
        Assert.DoesNotContain("tokenHash", await response.Content.ReadAsStringAsync());
        var injected = await (await fixture.Get($"/api/organization-invitations/mine?userId={fixture.Other.Id}", token))
            .Content.ReadFromJsonAsync<PageResult<MyOrganizationInvitation>>();
        Assert.Equal(2, injected!.TotalCount);
        Assert.Equal(HttpStatusCode.OK, (await fixture.Get("/api/auth/me", token)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Respond(fixture, page.Data[0].Id, token, "accept")).StatusCode);
        var organizations = await (await fixture.Get("/api/auth/organizations", token))
            .Content.ReadFromJsonAsync<List<UserOrganizationDto>>();
        Assert.Equal(fixture.A.Id, Assert.Single(organizations!).Id);
    }

    [Theory]
    [InlineData("accept", InvitationStatusEnum.Accepted)]
    [InlineData("decline", InvitationStatusEnum.Declined)]
    public async Task Decision_OnlyRecipientCanRespond_NotifiesOwner_RejectsReplay(string decision, InvitationStatusEnum expected)
    {
        await using var fixture = new AuthApiFixture();
        await fixture.Initialize();
        var invitation = await Seed(fixture, fixture.Other.Email);
        var owner = await fixture.Authenticate(fixture.A.Id);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Respond(fixture, invitation.Id, null, decision)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Respond(fixture, invitation.Id, owner, decision)).StatusCode);
        var recipient = await fixture.Authenticate(fixture.Unrelated.Id, fixture.Other);
        Assert.Equal(HttpStatusCode.BadRequest, (await Respond(fixture, invitation.Id, recipient, "invalid")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Respond(fixture, invitation.Id, recipient, decision)).StatusCode);
        Assert.Contains(expected == InvitationStatusEnum.Accepted ? "accepted" : "declined", (await fixture.EmailBody(fixture.Main.Email))!);
        Assert.Contains(fixture.Other.Email, (await fixture.EmailBody(fixture.Main.Email))!);
        await fixture.Db(async db =>
        {
            var saved = await db.Set<OrganizationInvitation>().FindAsync(invitation.Id);
            Assert.Equal(expected, saved!.Status);
            Assert.NotNull(saved.RespondedAtUtc);
            Assert.Equal(decision == "accept", await db.OrganizationMemberships.AnyAsync(m =>
                m.OrgUserId == fixture.Other.Id && m.OrganizationId == fixture.A.Id && !m.IsOwner));
        });
        Assert.Equal(HttpStatusCode.BadRequest, (await Respond(fixture, invitation.Id, recipient, decision)).StatusCode);
    }

    [Theory]
    [InlineData("expired")]
    [InlineData("revoked")]
    [InlineData("deleted")]
    [InlineData("suspended")]
    public async Task UnavailableInvitation_CannotCreateMembership(string state)
    {
        await using var fixture = new AuthApiFixture();
        await fixture.Initialize();
        var invitation = await Seed(fixture, fixture.Other.Email);
        await fixture.Db(async db =>
        {
            var saved = await db.Set<OrganizationInvitation>().FindAsync(invitation.Id);
            if (state == "expired") saved!.ExpiresAtUtc = DateTime.UtcNow.AddMinutes(-1);
            if (state == "revoked") saved!.Status = InvitationStatusEnum.Revoked;
            if (state == "deleted") saved!.IsDeleted = true;
            if (state == "suspended") db.Add(new OrganizationMembership {
                OrgUserId = fixture.Other.Id, OrganizationId = fixture.A.Id, Status = OrganizationMembershipStatusEnum.Suspended });
            await db.SaveChangesAsync();
        });
        var token = await fixture.Authenticate(fixture.Unrelated.Id, fixture.Other);
        Assert.Equal(HttpStatusCode.BadRequest, (await Respond(fixture, invitation.Id, token, "accept")).StatusCode);
        await fixture.Db(async db =>
        {
            Assert.False(await db.OrganizationMemberships.AnyAsync(m => m.OrgUserId == fixture.Other.Id &&
                m.OrganizationId == fixture.A.Id && m.Status == OrganizationMembershipStatusEnum.Active));
            Assert.NotEqual(InvitationStatusEnum.Accepted, (await db.Set<OrganizationInvitation>().FindAsync(invitation.Id))!.Status);
        });
    }

    private static Task<HttpResponseMessage> Respond(AuthApiFixture fixture, Guid id, string? token, string decision)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/organization-invitations/mine/{id}/respond")
        { Content = JsonContent.Create(new { decision }) };
        if (token != null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return fixture.Client.SendAsync(request);
    }

    private static async Task<OrganizationInvitation> Seed(AuthApiFixture fixture, string email)
    {
        var invitation = new OrganizationInvitation {
            Email = email, OrganizationId = fixture.A.Id, InvitedByUserId = fixture.Main.Id,
            TokenHash = Guid.NewGuid().ToString(), ExpiresAtUtc = DateTime.UtcNow.AddDays(1), LastSentAtUtc = DateTime.UtcNow };
        await fixture.Db(async db => { db.Add(invitation); await db.SaveChangesAsync(); });
        return invitation;
    }
}
