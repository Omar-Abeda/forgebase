using Forgebase.Application.Common.Configuration;
using Forgebase.Application.Common.Exceptions;
using Forgebase.Application.Common.Interfaces;
using Forgebase.Domain.Entities;
using Forgebase.Infrastructure.BackgroundJobs;
using Forgebase.Infrastructure.Email;
using Forgebase.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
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
        // Queued with the invitation, and sent by the outbox job with a token issued at send time.
        Assert.Equal(invitation.Id, (await fixture.Db.EmailOutbox.SingleAsync()).OrganizationInvitationId);
        Assert.Empty(fixture.Email.Bodies);

        Assert.Equal(1, await fixture.DeliverEmailsAsync());
        var body = Assert.Single(fixture.Email.Bodies);
        Assert.Contains($"invitationId={invitation.Id:D}", body);
        fixture.Db.ChangeTracker.Clear();
        var saved = await fixture.Db.Set<OrganizationInvitation>().SingleAsync();
        Assert.Equal(saved.TokenHash, new InvitationTokenGenerator().Hash(TokenIn(body)));
        Assert.Null((await fixture.Db.EmailOutbox.SingleAsync()).Body);
    }

    [Fact]
    public async Task Reinvite_UpdatesSameRecordAndSendsEmail()
    {
        using var fixture = new Fixture();
        var invitation = await fixture.AddInvitation();
        var originalHash = invitation.TokenHash;
        var before = DateTime.UtcNow;

        await fixture.Service.ReinviteAsync(invitation.Id, fixture.UserId);
        Assert.Equal(1, await fixture.DeliverEmailsAsync());

        fixture.Db.ChangeTracker.Clear();
        var saved = await fixture.Db.Set<OrganizationInvitation>().SingleAsync();
        Assert.Equal(invitation.Id, saved.Id);
        Assert.NotEqual(originalHash, saved.TokenHash);
        Assert.Equal(saved.TokenHash, new InvitationTokenGenerator().Hash(TokenIn(Assert.Single(fixture.Email.Bodies))));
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
    public async Task InvitationEmail_FailedDeliveryIsRetried_AndOnlyTheLatestLinkWorks()
    {
        using var fixture = new Fixture();
        var invitation = await fixture.AddInvitation();
        await fixture.Service.ReinviteAsync(invitation.Id, fixture.UserId);
        fixture.Email.Fail = true;
        Assert.Equal(0, await fixture.DeliverEmailsAsync());

        var queued = await fixture.Outbox();
        Assert.Equal(1, queued.Attempts);
        Assert.Equal("Email delivery failed", queued.LastError);
        Assert.Null(queued.DeliveredAtUtc);
        Assert.True(queued.NextAttemptAtUtc > DateTime.UtcNow);
        Assert.Equal(0, await fixture.DeliverEmailsAsync()); // Backing off.

        // Retrying never creates another invitation, and a waiting email is not queued twice.
        await fixture.Service.ReinviteAsync(invitation.Id, fixture.UserId);
        Assert.Single(await fixture.Db.EmailOutbox.ToListAsync());
        await fixture.MakeDueAsync();
        fixture.Email.Fail = false;
        Assert.Equal(1, await fixture.DeliverEmailsAsync());
        fixture.Db.ChangeTracker.Clear();
        var saved = await fixture.Db.Set<OrganizationInvitation>().SingleAsync();
        Assert.Equal(invitation.Id, saved.Id);
        Assert.Equal(saved.TokenHash, new InvitationTokenGenerator().Hash(TokenIn(Assert.Single(fixture.Email.Bodies))));
        Assert.Equal(2, (await fixture.Outbox()).Attempts);
    }

    [Fact]
    public async Task InvitationEmail_IsNotSentOnceTheInvitationIsCancelled()
    {
        using var fixture = new Fixture();
        await fixture.Service.CreateAndSendInvitationAsync(new InviteToOrgDto
        {
            OrganizationId = fixture.OrganizationId, Email = "recipient@example.com"
        }, fixture.UserId);
        var invitation = await fixture.Db.Set<OrganizationInvitation>().SingleAsync();
        await fixture.Service.CancelAsync(invitation.Id, fixture.UserId);

        await fixture.DeliverEmailsAsync();
        Assert.Empty(fixture.Email.Bodies);
        Assert.NotNull((await fixture.Outbox()).DeliveredAtUtc);
    }

    [Fact]
    public async Task Outbox_ConcurrentWorkersSendEachEmailOnce()
    {
        using var fixture = new Fixture();
        for (var i = 0; i < 20; i++)
            fixture.Db.EmailOutbox.Add(new EmailOutboxMessage { Recipient = $"r{i}@example.com", Subject = "Hello", Body = $"Body {i}" });
        await fixture.Db.SaveChangesAsync();

        var sent = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => fixture.DeliverEmailsAsync()));
        Assert.Equal(20, sent.Sum());
        Assert.Equal(20, fixture.Email.Bodies.Count);
        Assert.Equal(20, fixture.Email.Bodies.Distinct().Count());
    }

    [Fact]
    public async Task Outbox_RetriesAnEmailWhoseWorkerStoppedMidSend_AndGivesUpAfterTheLimit()
    {
        using var fixture = new Fixture();
        // A worker claimed this row and stopped before acknowledging it; its lease has run out.
        var abandoned = new EmailOutboxMessage { Recipient = "a@example.com", Subject = "Hello", Body = "Abandoned", Attempts = 1, NextAttemptAtUtc = DateTime.UtcNow.AddSeconds(-1) };
        var exhausted = new EmailOutboxMessage { Recipient = "b@example.com", Subject = "Hello", Body = "Exhausted", Attempts = EmailOutboxJob.MaxAttempts };
        fixture.Db.EmailOutbox.AddRange(abandoned, exhausted);
        await fixture.Db.SaveChangesAsync();

        Assert.Equal(1, await fixture.DeliverEmailsAsync());
        Assert.Equal(["Abandoned"], fixture.Email.Bodies);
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
        Assert.Empty(await fixture.Db.EmailOutbox.ToListAsync());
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
        Assert.Empty(await fixture.Db.EmailOutbox.ToListAsync());
    }

    private static string TokenIn(string body) =>
        Uri.UnescapeDataString(System.Text.RegularExpressions.Regex.Match(body, @"[?&]token=([^&\s]+)").Groups[1].Value);

    // The real service, outbox and outbox job on a throwaway SQLite file, so concurrent workers
    // get their own connections as they would with PostgreSQL.
    private sealed class Fixture : IDisposable
    {
        private readonly string _database = Path.Combine(Path.GetTempPath(), $"forgebase-invitations-{Guid.NewGuid():N}.db");
        private readonly ServiceProvider _provider;
        private readonly AsyncServiceScope _scope;
        public ForgebaseDbContext Db => _scope.ServiceProvider.GetRequiredService<ForgebaseDbContext>();
        public Guid UserId { get; } = Guid.NewGuid();
        public Guid OrganizationId { get; } = Guid.NewGuid();
        public EmailSender Email { get; } = new();
        public IOrrganizationInvitationService Service => _scope.ServiceProvider.GetRequiredService<IOrrganizationInvitationService>();

        public Fixture()
        {
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddDbContext<ForgebaseDbContext>(o => o.UseSqlite($"Data Source={_database}"));
            services.AddScoped<IUnitOfWork, EfUnitOfWork>();
            services.AddScoped<IEmailOutbox, EmailOutbox>();
            services.AddSingleton<IEmailSender>(Email);
            services.AddSingleton(new SiteOptions());
            services.AddSingleton(new InvitationOptions { LifetimeDays = 3 });
            services.AddScoped<IInvitationTokenGenerator, InvitationTokenGenerator>();
            services.AddScoped<IOrganizationMembershipRepository, OrganizationMembershipRepository>();
            services.AddScoped<IOrganizationInvitationRepository, OrganizationInvitationRepository>();
            services.AddScoped<IOrganizationRepository, OrganizationRepository>();
            services.AddScoped<IUserRepository, UserRepository>();
            services.AddScoped<IOrrganizationInvitationService, OrganizationInvitationService>();
            _provider = services.BuildServiceProvider();
            _scope = _provider.CreateAsyncScope();

            Db.Database.EnsureCreated();
            Db.Add(new User("admin@example.com", "hash", true, "Admin", "User") { Id = UserId });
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

        public Task<int> DeliverEmailsAsync() =>
            new EmailOutboxJob(_provider.GetRequiredService<IServiceScopeFactory>(), NullLogger<EmailOutboxJob>.Instance)
                .DispatchAsync(CancellationToken.None);

        public Task<EmailOutboxMessage> Outbox() => Db.EmailOutbox.AsNoTracking().SingleAsync();

        public Task MakeDueAsync() =>
            Db.EmailOutbox.ExecuteUpdateAsync(set => set.SetProperty(m => m.NextAttemptAtUtc, DateTime.UtcNow.AddSeconds(-1)));

        public void Dispose()
        {
            // The unit of work only supports async disposal.
            _scope.DisposeAsync().AsTask().GetAwaiter().GetResult();
            _provider.DisposeAsync().AsTask().GetAwaiter().GetResult();
            SqliteConnection.ClearAllPools();
            foreach (var suffix in new[] { "", "-wal", "-shm" }) File.Delete(_database + suffix);
        }
    }

    private sealed class EmailSender : IEmailSender
    {
        public bool Fail { get; set; }
        public List<string> Bodies { get; } = [];
        public Task SendAsync(string recipient, string subject, string body, CancellationToken cancellationToken = default)
        {
            if (Fail) throw new InvalidOperationException("Delivery failed");
            lock (Bodies) Bodies.Add(body);
            return Task.CompletedTask;
        }
    }
}
