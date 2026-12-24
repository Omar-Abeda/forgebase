using System.Data;
using System.IdentityModel.Tokens.Jwt;
using System.Text.Json;
using Forgebase.API.Controllers;
using Forgebase.Application.Common.Configuration;
using Forgebase.Application.Common.Exceptions;
using Forgebase.Application.Common.Interfaces;
using Forgebase.Application.Common.Options;
using Forgebase.Domain.Entities;
using Forgebase.Infrastructure;
using Forgebase.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace Forgebase.Test.Services;

public class AuthServiceTests
{
    private const string Password = "Strong-password1!";

    [Fact]
    public async Task RegistrationThroughLogin_PersistsUserOrganizationOtpAndSession()
    {
        using var fixture = new Fixture();
        var controller = new AuthController(fixture.Service);
        var request = RegisterRequest();
        Assert.IsType<NoContentResult>(await controller.Register(request));
        var user = await fixture.Db.Users.SingleAsync();
        var invitation = await fixture.Db.Invitations.SingleAsync();
        Assert.False(user.IsVerified);
        Assert.True(BCrypt.Net.BCrypt.Verify(Password, user.PasswordHash));
        Assert.Equal(Password, request.Password);
        Assert.Equal(user.Id, invitation.UserId);
        Assert.Contains(invitation.Id.ToString(), fixture.Body!);
        Assert.DoesNotContain(Password, fixture.Body!);
        // The welcome email is queued inside the registration transaction, never sent directly.
        Assert.Equal(new[] { "begin", "queued", "commit" }, fixture.Events);

        Assert.IsType<NoContentResult>(await controller.CompleteRegistration(CompleteRequest(invitation.Id)));
        Assert.True(user.IsVerified);
        Assert.True(invitation.IsUsed);
        var organization = await fixture.Db.Organizations.SingleAsync();
        var membership = await fixture.Db.OrganizationMemberships.SingleAsync();
        Assert.Equal(user.Id, membership.OrgUserId);
        Assert.Equal(organization.Id, membership.OrganizationId);
        Assert.True(membership.IsOwner);
        Assert.True(await new OrganizationMembershipRepository(fixture.Db).IsAdminAsync(membership.OrgUserId, membership.OrganizationId));
        Assert.Equal(OrganizationMembershipStatusEnum.Active, membership.Status);
        Assert.Same(membership, Assert.Single(user.OrganizationMemberships));
        Assert.Same(membership, Assert.Single(organization.OrganizationMemberships));

        Assert.IsType<OkObjectResult>(await controller.Login(LoginRequest()));
        Assert.Empty(fixture.Db.Sessions);
        var otp = await fixture.Db.Otps.SingleAsync();
        Assert.Matches("^[0-9]{6}$", otp.OtpCode);
        var result = Assert.IsType<OkObjectResult>(await controller.Login(LoginRequest(otp.OtpCode)));
        var json = JsonSerializer.SerializeToElement(result.Value);
        var session = await fixture.Db.Sessions.SingleAsync();
        var token = new JwtSecurityTokenHandler().ReadJwtToken(json.GetProperty("AccessToken").GetString());
        Assert.Equal(session.Id.ToString(), token.Claims.Single(c => c.Type == "sid").Value);
        Assert.Equal(user.Id.ToString(), token.Subject);
        Assert.Equal(fixture.Tokens.HashRefreshToken(json.GetProperty("RefreshToken").GetString()!), session.RefreshTokenHash);
        Assert.NotEqual(json.GetProperty("RefreshToken").GetString(), session.RefreshTokenHash);
        Assert.InRange(session.ExpiresAtUtc - session.CreatedAt, TimeSpan.FromDays(29.99), TimeSpan.FromDays(30.01));
        Assert.True(otp.IsUsed);
        await AssertError(AuthenticationErrorCodes.InvalidOtp, () => fixture.Service.LoginAsync(LoginRequest(otp.OtpCode)));
        Assert.Single(fixture.Db.Sessions);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Login_OtpDisabled_CreatesSessionWithoutEmail_AfterOrganizationSelection(int count)
    {
        using var fixture = new Fixture { FailEmail = true };
        fixture.Otp.RequireForLogin = false;
        var user = await fixture.AddUser();
        for (var i = 0; i < count; i++) await fixture.AddOrganization(user);
        var request = LoginRequest();
        var result = JsonSerializer.SerializeToElement(await fixture.Service.LoginAsync(request));
        if (count > 1)
        {
            Assert.Equal(JsonValueKind.Array, result.ValueKind);
            Assert.Empty(fixture.Db.Sessions);
            request.OrganizationId = (await fixture.Db.Organizations.FirstAsync()).Id;
            result = JsonSerializer.SerializeToElement(await fixture.Service.LoginAsync(request));
        }
        Assert.False(string.IsNullOrWhiteSpace(result.GetProperty("AccessToken").GetString()));
        var session = Assert.Single(fixture.Db.Sessions);
        Assert.Equal(user.Id, session.UserId);
        Assert.Equal(count == 0 ? null : request.OrganizationId ?? (await fixture.Db.Organizations.SingleAsync()).Id, session.OrganizationId);
        Assert.Empty(fixture.Db.Otps);
        Assert.Null(fixture.Body);
    }

    [Fact]
    public async Task Login_OtpDisabled_StillValidatesCredentialsAndOrganization_AndRecoveryStillRequiresCode()
    {
        using var fixture = new Fixture();
        fixture.Otp.RequireForLogin = false;
        var user = await fixture.AddUser(false);
        await AssertError(AuthenticationErrorCodes.UserNotVerified, () => fixture.Service.LoginAsync(LoginRequest()));
        user.VerifyAccount();
        await fixture.Db.SaveChangesAsync();
        var request = LoginRequest();
        request.Password = "incorrect";
        await AssertError(AuthenticationErrorCodes.WrongCredintials, () => fixture.Service.LoginAsync(request));
        request = LoginRequest();
        request.OrganizationId = Guid.NewGuid();
        await Assert.ThrowsAsync<BadRequestException>(() => fixture.Service.LoginAsync(request));
        Assert.Empty(fixture.Db.Sessions);
        Assert.Empty(fixture.Db.Otps);

        // Disabling login codes must never let an email address alone reset the password.
        var challenge = JsonSerializer.SerializeToElement(await fixture.Service.ForgetPasswordAsync(new() { Email = user.Email }));
        Assert.False(challenge.TryGetProperty("OtpRequired", out _));
        var recovery = await fixture.Db.Otps.SingleAsync(o => o.IsPasswordRecovery);
        Assert.Contains(recovery.OtpCode, fixture.Body!);
        await AssertError(AuthenticationErrorCodes.InvalidOtp, () => fixture.Service.ForgetPasswordAsync(new() {
            Email = user.Email, Password = "New-password123!", ConfirmPassword = "New-password123!"
        }));
        await AssertError(AuthenticationErrorCodes.InvalidOtp, () => fixture.Service.ForgetPasswordAsync(new() {
            Email = user.Email, RecoveryId = recovery.Id, Password = "New-password123!", ConfirmPassword = "New-password123!"
        }));
        Assert.True(BCrypt.Net.BCrypt.Verify(Password, user.PasswordHash));
        await fixture.Service.ForgetPasswordAsync(new() {
            Email = user.Email, RecoveryId = recovery.Id, Otp = recovery.OtpCode,
            Password = "New-password123!", ConfirmPassword = "New-password123!"
        });
        Assert.True(BCrypt.Net.BCrypt.Verify("New-password123!", user.PasswordHash));
        Assert.True(recovery.IsUsed);
    }

    [Theory]
    [InlineData("Strong-password1!", "other", AuthenticationErrorCodes.PasswordMissmatch)]
    [InlineData("weak", "weak", AuthenticationErrorCodes.WeakPassword)]
    public async Task Register_RejectsInvalidPasswords(string password, string confirmation, string code)
    {
        using var fixture = new Fixture();
        var request = RegisterRequest();
        request.Password = password;
        request.ConfirmPassword = confirmation;
        await AssertError(code, () => fixture.Service.RegisterUserAsync(request));
        Assert.Empty(fixture.Db.Users);
        Assert.Empty(fixture.Events);
    }

    [Fact]
    public async Task Register_RejectsDuplicateEmail()
    {
        using var fixture = new Fixture();
        await fixture.Service.RegisterUserAsync(RegisterRequest());
        await AssertError(AuthenticationErrorCodes.EmailAlreadyExist,
            () => fixture.Service.RegisterUserAsync(RegisterRequest()));
        Assert.Single(fixture.Db.Users);
        Assert.Single(fixture.Db.Invitations);
    }

    [Fact]
    public async Task Register_EmailFailureDoesNotRollback()
    {
        using var fixture = new Fixture { FailEmail = true };
        await fixture.Service.RegisterUserAsync(RegisterRequest());
        Assert.Single(fixture.Db.Users);
        Assert.DoesNotContain("rollback", fixture.Events);
    }

    [Fact]
    public async Task Register_CommitFailureRollsBackTheQueuedEmailAndSendsNothing()
    {
        using var fixture = new Fixture { FailCommit = true };
        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Service.RegisterUserAsync(RegisterRequest()));
        Assert.Equal(new[] { "begin", "queued", "commit", "rollback" }, fixture.Events);
    }

    [Theory]
    [InlineData("missing", AuthenticationErrorCodes.InvitationNotFound)]
    [InlineData("used", AuthenticationErrorCodes.InvitationUsed)]
    [InlineData("expired", AuthenticationErrorCodes.InvitationIsExpired)]
    [InlineData("user-missing", AuthenticationErrorCodes.UserNotFound)]
    public async Task CompleteRegistration_RejectsInvalidInvitation(string state, string code)
    {
        using var fixture = new Fixture();
        var invitation = new Invitation(Guid.NewGuid()) { IsUsed = state == "used" };
        if (state == "expired")
            typeof(Invitation).GetProperty(nameof(Invitation.ExpiresAt))!.SetValue(invitation, DateTime.UtcNow.AddDays(-1));
        if (state != "missing")
        {
            fixture.Db.Invitations.Add(invitation);
            await fixture.Db.SaveChangesAsync();
        }
        await AssertError(code, () => fixture.Service.CompleteRegistrationAsync(CompleteRequest(invitation.Id)));
        Assert.Empty(fixture.Db.Organizations);
        Assert.Empty(fixture.Events);
    }

    [Fact]
    public async Task CompleteRegistration_CommitFailureRequestsRollback()
    {
        using var fixture = new Fixture();
        await fixture.Service.RegisterUserAsync(RegisterRequest());
        fixture.Events.Clear();
        fixture.FailCommit = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Service.CompleteRegistrationAsync(
            CompleteRequest(fixture.Db.Invitations.Single().Id)));
        Assert.Equal(new[] { "begin", "commit", "rollback" }, fixture.Events);
    }

    [Theory]
    [InlineData("missing", AuthenticationErrorCodes.WrongCredintials)]
    [InlineData("unverified", AuthenticationErrorCodes.UserNotVerified)]
    [InlineData("password", AuthenticationErrorCodes.WrongCredintials)]
    [InlineData("otp", AuthenticationErrorCodes.InvalidOtp)]
    [InlineData("expired", AuthenticationErrorCodes.OtpExpired)]
    public async Task Login_RejectsInvalidCredentialsOrOtp(string state, string code)
    {
        using var fixture = new Fixture();
        var user = await fixture.AddUser(state != "unverified");
        var request = LoginRequest("123456");
        if (state == "missing") request.Email = "missing@example.com";
        if (state == "password") request.Password = "wrong";
        if (state == "expired")
        {
            fixture.Db.Otps.Add(new Otp { UserId = user.Id, OtpCode = "123456", CreatedAt = DateTime.UtcNow.AddMinutes(-6) });
            await fixture.Db.SaveChangesAsync();
        }
        await AssertError(code, () => fixture.Service.LoginAsync(request));
        Assert.Empty(fixture.Db.Sessions);
    }

    [Fact]
    public async Task Login_WithoutOtpCommitsBeforeReturning()
    {
        using var fixture = new Fixture();
        await fixture.AddUser();

        await fixture.Service.LoginAsync(LoginRequest());

        Assert.Equal(new[] { "begin", "email", "commit" }, fixture.Events);
        Assert.Single(fixture.Db.Otps);
        Assert.Empty(fixture.Db.Sessions);
    }

    [Fact]
    public async Task Login_OtpCommitFailureRollsBackAndDoesNotReturnSuccess()
    {
        using var fixture = new Fixture { FailCommit = true };
        await fixture.AddUser();

        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Service.LoginAsync(LoginRequest()));

        Assert.Equal(new[] { "begin", "email", "commit", "rollback" }, fixture.Events);
        Assert.Empty(fixture.Db.Sessions);
    }

    [Fact]
    public async Task Login_ReusesActiveOtpWithoutSendingAgain()
    {
        using var fixture = new Fixture();
        await fixture.AddUser();
        await fixture.Service.LoginAsync(LoginRequest());
        await fixture.Service.LoginAsync(LoginRequest());
        Assert.Single(fixture.Db.Otps);
        Assert.Single(fixture.Events, e => e == "email");
        Assert.Equal(new[] { "begin", "email", "commit", "begin", "commit" }, fixture.Events);
        Assert.Empty(fixture.Db.Sessions);
    }

    [Fact]
    public async Task Login_SessionPersistenceFailureDoesNotReturnTokens()
    {
        using var fixture = new Fixture();
        var user = await fixture.AddUser();
        await fixture.AddOrganization(user);
        fixture.Db.Otps.Add(new Otp { UserId = user.Id, OtpCode = "123456" });
        await fixture.Db.SaveChangesAsync();
        fixture.Db.FailSessions = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Service.LoginAsync(LoginRequest("123456")));
    }

    [Fact]
    // Controllers leave domain errors to ApiExceptionHandler, which returns them as 400 { code, message, traceId }.
    public async Task Controllers_LeaveDomainErrorsToTheGlobalHandler()
    {
        using var fixture = new Fixture();
        var controller = new AuthController(fixture.Service);
        var request = RegisterRequest();
        request.ConfirmPassword = "mismatch";
        await Assert.ThrowsAsync<BadRequestException>(() => controller.Register(request));
        await Assert.ThrowsAsync<BadRequestException>(() => controller.CompleteRegistration(CompleteRequest(Guid.NewGuid())));
        var error = await Assert.ThrowsAsync<BadRequestException>(() => controller.Login(LoginRequest()));
        Assert.Equal(AuthenticationErrorCodes.WrongCredintials, error.Code);
    }

    [Fact]
    public async Task DependencyInjection_ResolvesSessionRepositoryAndAuthService()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddInfrastructure(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Invitation:LifetimeDays"] = "3" })
            .Build());
        services.AddSingleton<ITokenService>(CreateTokens());
        await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        await using var scope = provider.CreateAsyncScope();
        Assert.IsType<SessionRepository>(scope.ServiceProvider.GetRequiredService<ISessionRepository>());
        Assert.IsType<OrganizationMembershipRepository>(scope.ServiceProvider.GetRequiredService<IOrganizationMembershipRepository>());
        Assert.IsType<AuthService>(scope.ServiceProvider.GetRequiredService<IAuthService>());
        Assert.IsType<OrganizationInvitationService>(scope.ServiceProvider.GetRequiredService<IOrrganizationInvitationService>());
    }


    [Fact]
    public async Task ForgetPassword_EmailsRecoveryAndConsumesCodeWithoutAcceptingLoginOtp()
    {
        using var fixture = new Fixture();
        var user = await fixture.AddUser();
        await fixture.Service.LoginAsync(LoginRequest());
        await fixture.Service.ForgetPasswordAsync(new() { Email = user.Email });
        var recovery = await fixture.Db.Otps.SingleAsync(o => o.IsPasswordRecovery);
        Assert.Contains($"recoveryId={recovery.Id:D}", fixture.Body!);
        Assert.Contains(recovery.OtpCode, fixture.Body!);
        await fixture.Service.ForgetPasswordAsync(new() { Email = user.Email });
        Assert.Single(fixture.Db.Otps.Where(o => o.IsPasswordRecovery));
        var request = new ForgetPasswordDto
        {
            Email = user.Email, RecoveryId = recovery.Id, Otp = recovery.OtpCode,
            Password = "New-password123!", ConfirmPassword = "New-password123!"
        };
        var loginOtp = await fixture.Db.Otps.SingleAsync(o => !o.IsPasswordRecovery);
        request.RecoveryId = loginOtp.Id;
        request.Otp = loginOtp.OtpCode;
        await AssertError(AuthenticationErrorCodes.InvalidOtp, () => fixture.Service.ForgetPasswordAsync(request));
        request.RecoveryId = recovery.Id;
        request.Otp = recovery.OtpCode;
        await fixture.Service.ForgetPasswordAsync(request);
        Assert.True(BCrypt.Net.BCrypt.Verify(request.Password, user.PasswordHash));
        Assert.True(recovery.IsUsed);
        Assert.False(loginOtp.IsUsed);
        await AssertError(AuthenticationErrorCodes.InvalidOtp, () => fixture.Service.ForgetPasswordAsync(request));
    }

    [Fact]
    public async Task ForgetPassword_LocksAfterThreeFailures()
    {
        using var fixture = new Fixture();
        var user = await fixture.AddUser();
        await fixture.Service.ForgetPasswordAsync(new() { Email = user.Email });
        var recovery = await fixture.Db.Otps.SingleAsync();
        var request = new ForgetPasswordDto
        {
            Email = user.Email, RecoveryId = recovery.Id, Otp = "wrong!",
            Password = Password, ConfirmPassword = Password
        };
        for (var attempt = 1; attempt <= 3; attempt++)
            await AssertError(attempt == 3 ? AuthenticationErrorCodes.OtpLocked : AuthenticationErrorCodes.InvalidOtp,
                () => fixture.Service.ForgetPasswordAsync(request));
        Assert.Equal(3, recovery.Attempts);
        Assert.True(recovery.IsUsed);
    }

    [Fact]
    public async Task ResetPassword_ChangesHashAndRevokesSessionsWithoutInvitation()
    {
        using var fixture = new Fixture();
        var user = await fixture.AddUser();
        await fixture.AddOrganization(user);
        await fixture.Service.LoginAsync(LoginRequest());
        await fixture.Service.LoginAsync(LoginRequest((await fixture.Db.Otps.SingleAsync()).OtpCode));
        await fixture.Service.ResetPasswordAsync(user.Id, new()
        {
            CurrentPassword = Password, Password = "New-password123!", ConfirmPassword = "New-password123!"
        });
        Assert.True(BCrypt.Net.BCrypt.Verify("New-password123!", user.PasswordHash));
        Assert.NotNull((await fixture.Db.Sessions.SingleAsync()).RevokedAtUtc);
        Assert.Empty(fixture.Db.Invitations);
        var controller = new AuthController(fixture.Service)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext()
            }
        };
        Assert.IsType<UnauthorizedResult>(await controller.ResetPassword(new()
        {
            CurrentPassword = "New-password123!", Password = Password, ConfirmPassword = Password
        }));
    }

    [Theory]
    [InlineData("")]
    [InlineData("Wrong-password1!")]
    public async Task ResetPassword_RequiresCurrentPassword_SoAStolenTokenCannotTakeOverTheAccount(string current)
    {
        using var fixture = new Fixture();
        var user = await fixture.AddUser();
        await fixture.AddOrganization(user);
        await fixture.Service.LoginAsync(LoginRequest());
        await fixture.Service.LoginAsync(LoginRequest((await fixture.Db.Otps.SingleAsync()).OtpCode));
        await AssertError(AuthenticationErrorCodes.CurrentPasswordIncorrect, () => fixture.Service.ResetPasswordAsync(user.Id, new()
        {
            CurrentPassword = current, Password = "New-password123!", ConfirmPassword = "New-password123!"
        }));
        Assert.True(BCrypt.Net.BCrypt.Verify(Password, user.PasswordHash));
        Assert.Null((await fixture.Db.Sessions.SingleAsync()).RevokedAtUtc);
    }

    [Fact]
    public async Task Memberships_AllowMultipleUsersAndOrganizationsWithOwnershipPerMembership()
    {
        using var fixture = new Fixture();
        var firstUser = await fixture.AddUser();
        var secondUser = new User("second@example.com", firstUser.PasswordHash, true, "Second", "User");
        var firstOrg = new Organization { Name = "First" };
        var secondOrg = new Organization { Name = "Second" };
        fixture.Db.AddRange(secondUser, firstOrg, secondOrg);
        await fixture.Db.SaveChangesAsync();
        var repository = new OrganizationMembershipRepository(fixture.Db);
        await repository.AddAsync(new() { OrgUserId = firstUser.Id, OrganizationId = firstOrg.Id, IsOwner = true });
        await repository.AddAsync(new() { OrgUserId = firstUser.Id, OrganizationId = secondOrg.Id });
        await repository.AddAsync(new() { OrgUserId = secondUser.Id, OrganizationId = secondOrg.Id, IsOwner = true });
        fixture.Db.ChangeTracker.Clear();

        var user = await fixture.Db.Users.Include(u => u.OrganizationMemberships)
            .ThenInclude(m => m.Organization).SingleAsync(u => u.Id == firstUser.Id);
        Assert.Equal(2, user.OrganizationMemberships.Count);
        Assert.Equal(firstOrg.Id, Assert.Single(user.OrganizationMemberships, m => m.IsOwner).OrganizationId);
        var org = await fixture.Db.Organizations.Include(o => o.OrganizationMemberships)
            .ThenInclude(m => m.OrgUser).SingleAsync(o => o.Id == secondOrg.Id);
        Assert.Equal(2, org.OrganizationMemberships.Count);
        Assert.Equal(secondUser.Id, Assert.Single(org.OrganizationMemberships, m => m.IsOwner).OrgUserId);

        var entity = fixture.Db.Model.FindEntityType(typeof(OrganizationMembership))!;
        Assert.Contains(entity.GetIndexes(), index => index.IsUnique &&
            index.Properties.Select(p => p.Name).SequenceEqual(new[] { "OrganizationId", "OrgUserId" }));
        Assert.Equal(2, entity.GetForeignKeys().Count());
        Assert.All(entity.GetForeignKeys(), fk => Assert.Equal(DeleteBehavior.Restrict, fk.DeleteBehavior));
    }

    private static async Task AssertError(string code, Func<Task> action) =>
        Assert.Equal(code, (await Assert.ThrowsAsync<BadRequestException>(action)).Code);

    private static RegisterUserDto RegisterRequest() => new()
    {
        FirstName = "Test", LastName = "User", Email = "test@example.com",
        Password = Password, ConfirmPassword = Password
    };
    private static RegisterOrganizationDto CompleteRequest(Guid id) =>
        new() { InvitationId = id, OrganizationName = "Test organization", Description = "Description" };
    private static LoginDto LoginRequest(string? otp = null) =>
        new() { Email = "test@example.com", Password = Password, Otp = otp };
    private static TokenService CreateTokens() => new(Options.Create(new JwtOptions
    {
        Issuer = "tests", Audience = "tests", SigningKeyBase64 = Convert.ToBase64String(new byte[32])
    }));

    private sealed class TestDb(DbContextOptions<ForgebaseDbContext> options) : ForgebaseDbContext(options)
    {
        public bool FailSessions { get; set; }
        public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            if (FailSessions && ChangeTracker.Entries<Session>().Any(e => e.State == EntityState.Added))
                throw new InvalidOperationException("Session persistence failed");
            return base.SaveChangesAsync(cancellationToken);
        }
    }

    // EF InMemory cannot execute the production repository's bulk update.
    private sealed class TestSessionRepository(TestDb db) : SessionRepository(db), ISessionRepository
    {
        async Task<int> ISessionRepository.RevokeActiveSessionsByUserIdAsync(
            Guid userId, CancellationToken cancellationToken)
        {
            var sessions = await db.Sessions.Where(s => s.UserId == userId &&
                s.RevokedAtUtc == null && s.ExpiresAtUtc > DateTime.UtcNow).ToListAsync(cancellationToken);
            foreach (var session in sessions)
                session.RevokedAtUtc = DateTime.UtcNow;
            await db.SaveChangesAsync(cancellationToken);
            return sessions.Count;
        }
    }

    private sealed class Fixture : IUnitOfWork, IEmailSender, IEmailOutbox, IDisposable
    {
        public TestDb Db { get; } = new(new DbContextOptionsBuilder<ForgebaseDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        public TokenService Tokens { get; } = CreateTokens();
        public List<string> Events { get; } = [];
        public string? Body { get; private set; }
        public OtpOptions Otp { get; } = new();
        public bool FailEmail { get; set; }
        public bool FailCommit { get; set; }
        public Fixture()
        {
            Db.Roles.Add(new Role { Name = "Admin", NormalizedName = "ADMIN" });
            Db.SaveChanges();
        }

        public AuthService Service => new(new UserRepository(Db), this, new InvitationRepository(Db), this,
            new SiteOptions(), Tokens, new OtpService(new OtpRepository(Db), this, new SiteOptions(), Otp), new OrganizationRepository(Db),
            new TestSessionRepository(Db), new OrganizationMembershipRepository(Db), new SessionOptions(),
            new UserService(new UserRepository(Db), this, new InvitationRepository(Db), this, new SiteOptions()),
            new OrganizationInvitationService(new InvitationTokenGenerator(), new OrganizationMembershipRepository(Db),
                new OrganizationInvitationRepository(Db), new OrganizationRepository(Db), this, new SiteOptions(),
                new InvitationOptions(), new UserRepository(Db), this), new RoleRepository(Db), new LoginThrottle(TimeProvider.System));
        public async Task<User> AddUser(bool verified = true)
        {
            var user = new User("test@example.com", BCrypt.Net.BCrypt.HashPassword(Password), verified, "Test", "User");
            Db.Users.Add(user);
            await Db.SaveChangesAsync();
            return user;
        }
        public async Task AddOrganization(User user)
        {
            var organization = new Organization { Name = "Test organization" };
            Db.Organizations.Add(organization);
            Db.OrganizationMemberships.Add(new OrganizationMembership
            {
                OrgUserId = user.Id, OrganizationId = organization.Id,
                Status = OrganizationMembershipStatusEnum.Active, IsOwner = true
            });
            await Db.SaveChangesAsync();
        }
        public Task BeginTransactionAsync(IsolationLevel isolationLevel = IsolationLevel.ReadCommitted,
            CancellationToken cancellationToken = default) { Events.Add("begin"); return Task.CompletedTask; }
        public Task CommitAsync(CancellationToken cancellationToken = default)
        {
            Events.Add("commit");
            if (FailCommit) throw new InvalidOperationException("Commit failed");
            return Task.CompletedTask;
        }
        public Task RollbackAsync(CancellationToken cancellationToken = default) { Events.Add("rollback"); return Task.CompletedTask; }
        public void ClearTrackedChanges() => Db.ChangeTracker.Clear();
        public bool HasChanges() => Db.ChangeTracker.HasChanges();
        public void Enqueue(string recipient, string subject, string body) { Events.Add("queued"); Body = body; }
        public Task EnqueueOrganizationInvitationAsync(Guid invitationId, CancellationToken cancellationToken = default)
        { Events.Add("queued"); return Task.CompletedTask; }
        public Task SendAsync(string recipient, string subject, string body, CancellationToken cancellationToken = default)
        {
            Events.Add("email"); Body = body;
            if (FailEmail) throw new InvalidOperationException("Email failed");
            return Task.CompletedTask;
        }
        public void Dispose() => Db.Dispose();
    }
}
