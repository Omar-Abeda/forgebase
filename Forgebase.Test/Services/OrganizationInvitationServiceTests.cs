using Forgebase.Application.Common.Configuration;
using Forgebase.Application.Common.Exceptions;
using Forgebase.Application.Common.Interfaces;
using Forgebase.Domain.Entities;
using Forgebase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Forgebase.Test.Services;

public class OrganizationInvitationServiceTests
{
    [Fact]
    public async Task List_OnlyActiveAdminCanReadOrganizationInvitations()
    {
        using var fixture = new Fixture();
        await fixture.AddInvitation();
        var page = await fixture.Service.ListAsync(fixture.OrganizationId, fixture.UserId, 1, 10);
        Assert.Single(page.Data);
        var membership = await fixture.Db.Set<OrganizationMembership>().SingleAsync();
        fixture.Db.UserRoles.RemoveRange(fixture.Db.UserRoles);
        await fixture.Db.SaveChangesAsync();
        var denied = await Assert.ThrowsAsync<BadRequestException>(() =>
            fixture.Service.ListAsync(fixture.OrganizationId, fixture.UserId, 1, 10));
        Assert.Equal(InvitationsErrorCodes.NotPermittedToSendInvites, denied.Code);
        membership.IsOwner = true;
        membership.Status = OrganizationMembershipStatusEnum.Suspended;
        await fixture.Db.SaveChangesAsync();
        await Assert.ThrowsAsync<BadRequestException>(() => fixture.Service.ListAsync(fixture.OrganizationId, fixture.UserId, 1, 10));
        membership.Status = OrganizationMembershipStatusEnum.Active;
        membership.IsDeleted = true;
        await fixture.Db.SaveChangesAsync();
        await Assert.ThrowsAsync<BadRequestException>(() => fixture.Service.ListAsync(fixture.OrganizationId, fixture.UserId, 1, 10));
        await Assert.ThrowsAsync<BadRequestException>(() => fixture.Service.ListAsync(fixture.OrganizationId, Guid.NewGuid(), 1, 10));
        await Assert.ThrowsAsync<BadRequestException>(() => fixture.Service.ListAsync(Guid.NewGuid(), fixture.UserId, 1, 10));
    }

    [Fact]
    public async Task Create_UsesConfiguredLifetime()
    {
        using var fixture = new Fixture();
        var before = DateTime.UtcNow;
        await fixture.Service.CreateAndSendInvitationAsync(new InviteToOrgDto
        {
            OrganizationId = fixture.OrganizationId, Email = "recipient@example.com"
        }, fixture.UserId);

        var invitation = await fixture.Db.Set<OrganizationInvitation>().SingleAsync();
        Assert.InRange(invitation.ExpiresAtUtc, before.AddDays(3), DateTime.UtcNow.AddDays(3));
        Assert.Single(fixture.Email.Bodies);
    }

    [Fact]
    public async Task Reinvite_UpdatesSameRecordAndSendsEmail()
    {
        using var fixture = new Fixture();
        var invitation = await fixture.AddInvitation();
        var originalHash = invitation.TokenHash;
        var before = DateTime.UtcNow;

        await fixture.Service.ReinviteAsync(invitation.Id, fixture.UserId);

        fixture.Db.ChangeTracker.Clear();
        var saved = await fixture.Db.Set<OrganizationInvitation>().SingleAsync();
        Assert.Equal(invitation.Id, saved.Id);
        Assert.NotEqual(originalHash, saved.TokenHash);
        Assert.Contains("&token=", Assert.Single(fixture.Email.Bodies));
        Assert.Equal(InvitationStatusEnum.Pending, saved.Status);
        Assert.InRange(saved.LastSentAtUtc, before, DateTime.UtcNow);
        Assert.Equal(saved.LastSentAtUtc.AddDays(3), saved.ExpiresAtUtc);
        Assert.Contains($"invitationId={saved.Id:D}", Assert.Single(fixture.Email.Bodies));
    }

    [Theory]
    [InlineData(InvitationStatusEnum.Accepted)]
    [InlineData(InvitationStatusEnum.Declined)]
    [InlineData(InvitationStatusEnum.Revoked)]
    public async Task Reinvite_RejectsNonPending(InvitationStatusEnum status)
    {
        using var fixture = new Fixture();
        var invitation = await fixture.AddInvitation(status);
        await AssertRejected(fixture, invitation, InvitationsErrorCodes.InvitationNotPending);
    }

    [Fact]
    public async Task Reinvite_RejectsExpiredPending()
    {
        using var fixture = new Fixture();
        var invitation = await fixture.AddInvitation();
        invitation.ExpiresAtUtc = DateTime.UtcNow.AddSeconds(-1);
        await fixture.Db.SaveChangesAsync();
        await AssertRejected(fixture, invitation, InvitationsErrorCodes.InvitationExpired);
    }

    [Fact]
    public async Task Reinvite_RejectsNonAdmin()
    {
        using var fixture = new Fixture();
        var invitation = await fixture.AddInvitation();
        var membership = await fixture.Db.Set<OrganizationMembership>().SingleAsync();
        fixture.Db.UserRoles.RemoveRange(fixture.Db.UserRoles);
        await fixture.Db.SaveChangesAsync();
        await AssertRejected(fixture, invitation, InvitationsErrorCodes.NotPermittedToSendInvites);
    }

    [Fact]
    public async Task Reinvite_RejectsUserOutsideOrganization()
    {
        using var fixture = new Fixture();
        var invitation = await fixture.AddInvitation();
        var error = await Assert.ThrowsAsync<BadRequestException>(() =>
            fixture.Service.ReinviteAsync(invitation.Id, Guid.NewGuid()));
        Assert.Equal(AuthenticationErrorCodes.MembershipNotFound, error.Code);
        Assert.Empty(fixture.Email.Bodies);
    }

    [Fact]
    public async Task Reinvite_RejectsMissingInvitation()
    {
        using var fixture = new Fixture();
        var error = await Assert.ThrowsAsync<BadRequestException>(() =>
            fixture.Service.ReinviteAsync(Guid.NewGuid(), fixture.UserId));
        Assert.Equal(InvitationsErrorCodes.InvitationNotFound, error.Code);
        Assert.Empty(fixture.Email.Bodies);
    }

    [Fact]
    public async Task Reinvite_EmailFailureCanBeRetriedWithoutNewRecord()
    {
        using var fixture = new Fixture();
        var invitation = await fixture.AddInvitation();
        fixture.Email.Fail = true;
        var error = await Assert.ThrowsAsync<BadRequestException>(() =>
            fixture.Service.ReinviteAsync(invitation.Id, fixture.UserId));
        Assert.Equal(InvitationsErrorCodes.EmailFailed, error.Code);

        fixture.Email.Fail = false;
        await fixture.Service.ReinviteAsync(invitation.Id, fixture.UserId);
        Assert.Equal(invitation.Id, (await fixture.Db.Set<OrganizationInvitation>().SingleAsync()).Id);
        Assert.Single(fixture.Email.Bodies);
    }

    [Fact]
    public async Task Cancel_RevokesSameRecordWithoutEmail()
    {
        using var fixture = new Fixture();
        var invitation = await fixture.AddInvitation();
        await fixture.Service.CancelAsync(invitation.Id, fixture.UserId);
        fixture.Db.ChangeTracker.Clear();
        var saved = await fixture.Db.Set<OrganizationInvitation>().SingleAsync();
        Assert.Equal(invitation.Id, saved.Id);
        Assert.Equal(InvitationStatusEnum.Revoked, saved.Status);
        Assert.Null(saved.RespondedAtUtc);
        Assert.Empty(fixture.Email.Bodies);
        var error = await Assert.ThrowsAsync<BadRequestException>(() =>
            fixture.Service.ReinviteAsync(invitation.Id, fixture.UserId));
        Assert.Equal(InvitationsErrorCodes.InvitationNotPending, error.Code);
    }

    [Theory]
    [InlineData(InvitationStatusEnum.Accepted)]
    [InlineData(InvitationStatusEnum.Declined)]
    [InlineData(InvitationStatusEnum.Revoked)]
    [InlineData(InvitationStatusEnum.Expired)]
    public async Task Cancel_RejectsNonPending(InvitationStatusEnum status)
    {
        using var fixture = new Fixture();
        var invitation = await fixture.AddInvitation(status);
        await Assert.ThrowsAsync<BadRequestException>(() =>
            fixture.Service.CancelAsync(invitation.Id, fixture.UserId));
        Assert.Equal(status, invitation.Status);
        Assert.Empty(fixture.Email.Bodies);
    }

    [Fact]
    public async Task Cancel_RejectsOverdueBeforeSweep()
    {
        using var fixture = new Fixture();
        var invitation = await fixture.AddInvitation();
        invitation.ExpiresAtUtc = DateTime.UtcNow.AddSeconds(-1);
        await fixture.Db.SaveChangesAsync();
        var error = await Assert.ThrowsAsync<BadRequestException>(() =>
            fixture.Service.CancelAsync(invitation.Id, fixture.UserId));
        Assert.Equal(InvitationsErrorCodes.InvitationExpired, error.Code);
        Assert.Equal(InvitationStatusEnum.Pending, invitation.Status);
    }

    [Theory]
    [InlineData(false, false, OrganizationMembershipStatusEnum.Active)]
    [InlineData(true, true, OrganizationMembershipStatusEnum.Active)]
    [InlineData(true, false, OrganizationMembershipStatusEnum.Suspended)]
    [InlineData(true, false, OrganizationMembershipStatusEnum.Pending)]
    public async Task Manage_RequiresActiveAdmin(bool owner, bool deleted, OrganizationMembershipStatusEnum status)
    {
        using var fixture = new Fixture();
        var invitation = await fixture.AddInvitation();
        var membership = await fixture.Db.Set<OrganizationMembership>().SingleAsync();
        if (!owner) fixture.Db.UserRoles.RemoveRange(fixture.Db.UserRoles);
        membership.IsDeleted = deleted;
        membership.Status = status;
        await fixture.Db.SaveChangesAsync();

        foreach (var action in new Func<Task>[]
        {
            () => fixture.Service.CancelAsync(invitation.Id, fixture.UserId),
            () => fixture.Service.ReinviteAsync(invitation.Id, fixture.UserId),
            () => fixture.Service.CreateAndSendInvitationAsync(new InviteToOrgDto
                { OrganizationId = fixture.OrganizationId, Email = "recipient@example.com" }, fixture.UserId)
        })
        {
            var error = await Assert.ThrowsAsync<BadRequestException>(action);
            Assert.Equal(InvitationsErrorCodes.NotPermittedToSendInvites, error.Code);
        }
        Assert.Equal(InvitationStatusEnum.Pending, invitation.Status);
        Assert.Empty(fixture.Email.Bodies);
    }

    [Fact]
    public async Task Cancel_RejectsUserOutsideOrganization()
    {
        using var fixture = new Fixture();
        var invitation = await fixture.AddInvitation();
        var error = await Assert.ThrowsAsync<BadRequestException>(() =>
            fixture.Service.CancelAsync(invitation.Id, Guid.NewGuid()));
        Assert.Equal(AuthenticationErrorCodes.MembershipNotFound, error.Code);
        Assert.Equal(InvitationStatusEnum.Pending, invitation.Status);
    }

    private static async Task AssertRejected(Fixture fixture, OrganizationInvitation invitation, string code)
    {
        var expiry = invitation.ExpiresAtUtc;
        var sent = invitation.LastSentAtUtc;
        var error = await Assert.ThrowsAsync<BadRequestException>(() =>
            fixture.Service.ReinviteAsync(invitation.Id, fixture.UserId));
        Assert.Equal(code, error.Code);
        fixture.Db.ChangeTracker.Clear();
        var saved = await fixture.Db.Set<OrganizationInvitation>().SingleAsync();
        Assert.Equal(expiry, saved.ExpiresAtUtc);
        Assert.Equal(sent, saved.LastSentAtUtc);
        Assert.Empty(fixture.Email.Bodies);
    }

    private sealed class Fixture : IDisposable
    {
        public ForgebaseDbContext Db { get; } = new(new DbContextOptionsBuilder<ForgebaseDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        public Guid UserId { get; } = Guid.NewGuid();
        public Guid OrganizationId { get; } = Guid.NewGuid();
        public EmailSender Email { get; } = new();
        public OrganizationInvitationService Service { get; }

        public Fixture()
        {
            Db.Add(new Organization { Id = OrganizationId, Name = "Test organization" });
            Db.Add(new OrganizationMembership
            {
                Id = Guid.NewGuid(), OrganizationId = OrganizationId, OrgUserId = UserId,
                IsOwner = true, Status = OrganizationMembershipStatusEnum.Active
            });
            var admin = new Role { Name = "Admin", NormalizedName = "ADMIN" };
            Db.Roles.Add(admin);
            Db.UserRoles.Add(new UserRole { UserId = UserId, OrganizationId = OrganizationId, RoleId = admin.Id });
            Db.SaveChanges();
            Service = new OrganizationInvitationService(new InvitationTokenGenerator(),
                new OrganizationMembershipRepository(Db), new OrganizationInvitationRepository(Db),
                new OrganizationRepository(Db), Email, new SiteOptions(),
                new InvitationOptions { LifetimeDays = 3 }, new UserRepository(Db), null!);
        }

        public async Task<OrganizationInvitation> AddInvitation(InvitationStatusEnum status = InvitationStatusEnum.Pending)
        {
            var invitation = new OrganizationInvitation
            {
                Id = Guid.NewGuid(), OrganizationId = OrganizationId, Email = "recipient@example.com",
                TokenHash = "original-hash", InvitedByUserId = UserId, Status = status,
                ExpiresAtUtc = DateTime.UtcNow.AddDays(1), LastSentAtUtc = DateTime.UtcNow.AddDays(-2)
            };
            Db.Add(invitation);
            await Db.SaveChangesAsync();
            return invitation;
        }

        public void Dispose() => Db.Dispose();
    }

    private sealed class EmailSender : IEmailSender
    {
        public bool Fail { get; set; }
        public List<string> Bodies { get; } = [];
        public Task SendAsync(string recipient, string subject, string body, CancellationToken cancellationToken = default)
        {
            if (Fail) throw new InvalidOperationException("Delivery failed");
            Bodies.Add(body);
            return Task.CompletedTask;
        }
    }
}
