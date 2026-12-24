using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Forgebase.Test.Integration;

public class OrganizationInvitationAcceptanceTests
{
    private const string Token = "test-secret-invitation-token";
    private const string NewEmail = "new@example.test";

    [Fact]
    public async Task ExistingUser_JoinsAndReceivesWelcome_RejectsReplay()
    {
        await using var fixture = new AuthApiFixture();
        await fixture.Initialize();
        var invitation = await Seed(fixture, fixture.Other.Email);
        var result = await Accept(fixture, fixture.Other.Email);
        Assert.Equal(HttpStatusCode.OK, result.StatusCode);
        var body = await result.Content.ReadFromJsonAsync<AcceptOrganizationInvitationResult>();
        Assert.True(body!.Completed);
        Assert.Null(body.TemporaryToken);
        Assert.Contains(fixture.A.Name, (await fixture.EmailBody(fixture.Other.Email))!);
        await fixture.Db(async db =>
        {
            var membership = await db.OrganizationMemberships.SingleAsync(m =>
                m.OrgUserId == fixture.Other.Id && m.OrganizationId == fixture.A.Id);
            Assert.False(membership.IsOwner);
            Assert.Equal(OrganizationMembershipStatusEnum.Active, membership.Status);
            var saved = await db.Set<OrganizationInvitation>().FindAsync(invitation.Id);
            Assert.Equal(InvitationStatusEnum.Accepted, saved!.Status);
            Assert.Equal(fixture.Other.Id, saved.AcceptedByUserId);
            Assert.NotNull(saved.RespondedAtUtc);
        });
        Assert.Equal(HttpStatusCode.BadRequest, (await Accept(fixture, fixture.Other.Email)).StatusCode);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RemovedMember_RequiresInvitationIssuedAfterRemoval_AndKeepsIdentity(bool freshInvitation)
    {
        await using var fixture = new AuthApiFixture();
        await fixture.Initialize();
        var invitation = await Seed(fixture, fixture.Other.Email);
        Guid membershipId = default;
        await fixture.Db(async db => {
            var member = new OrganizationMembership { OrganizationId = fixture.A.Id, OrgUserId = fixture.Other.Id,
                Status = OrganizationMembershipStatusEnum.Removed,
                SuspendedAt = invitation.CreatedAt.AddMinutes(freshInvitation ? -1 : 1) };
            db.Add(member);
            await db.SaveChangesAsync();
            membershipId = member.Id;
        });
        Assert.Equal(freshInvitation ? HttpStatusCode.OK : HttpStatusCode.BadRequest,
            (await Accept(fixture, fixture.Other.Email)).StatusCode);
        await fixture.Db(async db => {
            var member = await db.OrganizationMemberships.SingleAsync(m => m.Id == membershipId);
            Assert.Equal(freshInvitation ? OrganizationMembershipStatusEnum.Active : OrganizationMembershipStatusEnum.Removed, member.Status);
            Assert.Equal(freshInvitation ? InvitationStatusEnum.Accepted : InvitationStatusEnum.Pending,
                (await db.Set<OrganizationInvitation>().FindAsync(invitation.Id))!.Status);
        });
    }

    [Fact]
    public async Task NewUser_ReceivesToken_RegistersVerifiedWithoutNormalInvitation()
    {
        await using var fixture = new AuthApiFixture();
        await fixture.Initialize();
        await Seed(fixture, NewEmail);
        var response = await Accept(fixture, NewEmail);
        var result = await response.Content.ReadFromJsonAsync<AcceptOrganizationInvitationResult>();
        Assert.False(result!.Completed);
        Assert.Equal(Token, result.TemporaryToken);
        await fixture.Db(async db =>
        {
            Assert.False(await db.Users.AnyAsync(u => u.Email == NewEmail));
            Assert.Equal(InvitationStatusEnum.Pending, (await db.Set<OrganizationInvitation>().SingleAsync()).Status);
        });

        Assert.Equal(HttpStatusCode.NoContent, (await Register(fixture, NewEmail, result.TemporaryToken!)).StatusCode);
        await fixture.Db(async db =>
        {
            var user = await db.Users.SingleAsync(u => u.Email == NewEmail);
            Assert.True(user.IsVerified);
            Assert.True(BCrypt.Net.BCrypt.Verify(AuthApiFixture.Password, user.PasswordHash));
            Assert.True(await db.OrganizationMemberships.AnyAsync(m =>
                m.OrgUserId == user.Id && m.OrganizationId == fixture.A.Id && !m.IsOwner));
            Assert.Empty(await db.Invitations.ToListAsync());
            Assert.Equal(user.Id, (await db.Set<OrganizationInvitation>().SingleAsync()).AcceptedByUserId);
        });
        Assert.Contains(fixture.A.Name, (await fixture.EmailBody(NewEmail))!);
        Assert.Equal(HttpStatusCode.BadRequest, (await Register(fixture, NewEmail, Token)).StatusCode);
    }

    [Theory]
    [InlineData("wrong-token")]
    [InlineData("wrong-email")]
    [InlineData("expired")]
    [InlineData("revoked")]
    [InlineData("accepted")]
    [InlineData("deleted")]
    [InlineData("stored-hash")]
    public async Task InvalidInvitation_CannotAcceptOrRegister(string scenario)
    {
        await using var fixture = new AuthApiFixture();
        await fixture.Initialize();
        var invitation = await Seed(fixture, NewEmail);
        await fixture.Db(async db =>
        {
            var saved = await db.Set<OrganizationInvitation>().FindAsync(invitation.Id);
            if (scenario == "expired") saved!.ExpiresAtUtc = DateTime.UtcNow.AddMinutes(-1);
            if (scenario == "revoked") saved!.Status = InvitationStatusEnum.Revoked;
            if (scenario == "accepted") saved!.Status = InvitationStatusEnum.Accepted;
            if (scenario == "deleted") saved!.IsDeleted = true;
            await db.SaveChangesAsync();
        });
        var token = scenario == "wrong-token" ? "wrong" :
            scenario == "stored-hash" ? invitation.TokenHash : Token;
        var email = scenario == "wrong-email" ? "wrong@example.test" : NewEmail;
        Assert.Equal(HttpStatusCode.BadRequest, (await Accept(fixture, email, token)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Register(fixture, email, token)).StatusCode);
        await fixture.Db(async db =>
        {
            Assert.False(await db.Users.AnyAsync(u => u.Email == NewEmail));
            Assert.False(await db.Users.AnyAsync(u => u.Email == "wrong@example.test"));
        });
    }

    [Fact]
    public async Task ExistingMembership_IsNotDuplicatedOrPromoted()
    {
        await using var fixture = new AuthApiFixture();
        await fixture.Initialize();
        await Seed(fixture, fixture.Main.Email);
        Assert.Equal(HttpStatusCode.OK, (await Accept(fixture, fixture.Main.Email)).StatusCode);
        await fixture.Db(async db =>
        {
            var membership = await db.OrganizationMemberships.SingleAsync(m =>
                m.OrgUserId == fixture.Main.Id && m.OrganizationId == fixture.A.Id);
            Assert.True(membership.IsOwner);
        });
    }

    [Fact]
    public async Task SuspendedMembership_RollsBackAcceptance()
    {
        await using var fixture = new AuthApiFixture();
        await fixture.Initialize();
        await Seed(fixture, fixture.Main.Email);
        await fixture.Db(async db =>
        {
            var membership = await db.OrganizationMemberships.SingleAsync(m =>
                m.OrgUserId == fixture.Main.Id && m.OrganizationId == fixture.A.Id);
            membership.Status = OrganizationMembershipStatusEnum.Suspended;
            await db.SaveChangesAsync();
        });
        Assert.Equal(HttpStatusCode.BadRequest, (await Accept(fixture, fixture.Main.Email)).StatusCode);
        await fixture.Db(async db =>
            Assert.Equal(InvitationStatusEnum.Pending, (await db.Set<OrganizationInvitation>().SingleAsync()).Status));
    }

    [Fact]
    public async Task NormalRegistration_StillCreatesSeparateInvitationAndUnverifiedUser()
    {
        await using var fixture = new AuthApiFixture();
        await fixture.Initialize();
        var response = await fixture.Client.PostAsJsonAsync("/api/auth/register", Request(NewEmail));
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await fixture.Db(async db =>
        {
            Assert.False((await db.Users.SingleAsync(u => u.Email == NewEmail)).IsVerified);
            Assert.Single(await db.Invitations.ToListAsync());
            Assert.Empty(await db.Set<OrganizationInvitation>().ToListAsync());
        });
    }

    private static Task<HttpResponseMessage> Accept(AuthApiFixture fixture, string email, string token = Token) =>
        fixture.Client.PostAsJsonAsync("/api/organization-invitations/accept",
            new AcceptOrganizationInvitationDto { Email = email, Token = token });

    private static Task<HttpResponseMessage> Register(AuthApiFixture fixture, string email, string token)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/register-invited")
        {
            Content = JsonContent.Create(Request(email))
        };
        request.Headers.Add("X-Invitation-Token", token);
        return fixture.Client.SendAsync(request);
    }

    private static RegisterUserDto Request(string email) => new()
    {
        Email = email, FirstName = "New", LastName = "User",
        Password = AuthApiFixture.Password, ConfirmPassword = AuthApiFixture.Password
    };

    private static async Task<OrganizationInvitation> Seed(AuthApiFixture fixture, string email)
    {
        var invitation = new OrganizationInvitation
        {
            OrganizationId = fixture.A.Id, InvitedByUserId = fixture.Main.Id,
            Email = email, TokenHash = new InvitationTokenGenerator().Hash(Token),
            ExpiresAtUtc = DateTime.UtcNow.AddDays(1), LastSentAtUtc = DateTime.UtcNow
        };
        await fixture.Db(async db => { db.Add(invitation); await db.SaveChangesAsync(); });
        return invitation;
    }
}
