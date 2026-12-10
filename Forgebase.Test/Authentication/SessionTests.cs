using System.Security.Claims;
using System.Text.Json;
using Forgebase.API.Controllers;
using Forgebase.Application.Common.Exceptions;
using Forgebase.Application.Common.Options;
using Forgebase.Domain.Entities;
using Forgebase.Infrastructure.Persistence;
using Forgebase.Infrastructure.Repositories;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Xunit;

namespace Forgebase.Test.Authentication;

public class SessionTests
{
    [Fact]
    public async Task Logout_PersistsRevocationOfOnlyTheCurrentSession()
    {
        using var fixture = new Fixture();
        var session = await fixture.AddSession();
        var other = await fixture.AddSession(session.UserId);
        var before = DateTime.UtcNow;

        await fixture.Service.LogoutAsync(session.UserId, session.Id);

        fixture.Db.ChangeTracker.Clear();
        var saved = await fixture.Db.Sessions.SingleAsync(s => s.Id == session.Id);
        Assert.InRange(saved.RevokedAtUtc!.Value, before, DateTime.UtcNow);
        Assert.Null((await fixture.Db.Sessions.SingleAsync(s => s.Id == other.Id)).RevokedAtUtc);
    }

    [Fact]
    public async Task Logout_MissingSessionReturnsDomainError()
    {
        using var fixture = new Fixture();
        var error = await Assert.ThrowsAsync<BadRequestException>(() =>
            fixture.Service.LogoutAsync(Guid.NewGuid(), Guid.NewGuid()));
        Assert.Equal(AuthenticationErrorCodes.SessionNotFound, error.Code);
    }

    [Fact]
    public async Task Logout_OtherUsersSessionIsNotRevoked()
    {
        using var fixture = new Fixture();
        var session = await fixture.AddSession();
        var error = await Assert.ThrowsAsync<BadRequestException>(() =>
            fixture.Service.LogoutAsync(Guid.NewGuid(), session.Id));
        Assert.Equal(AuthenticationErrorCodes.NotSessionOwner, error.Code);
        fixture.Db.ChangeTracker.Clear();
        Assert.Null((await fixture.Db.Sessions.SingleAsync()).RevokedAtUtc);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public async Task LogoutAll_UsesCurrentUserAndReportsRevokedCount(int count)
    {
        using var fixture = new Fixture();
        fixture.Repository.RevokedCount = count;
        var userId = Guid.NewGuid();
        Assert.Equal($"{count} Sessions have been Terminated", await fixture.Service.LogoutAllAsync(userId));
        Assert.Equal(userId, fixture.Repository.RevokedUserId);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Refresh_EmptyTokenDoesNotQuerySessions(string token)
    {
        using var fixture = new Fixture();
        Assert.Null(await fixture.Service.RefreshAsync(new() { RefreshToken = token }));
        Assert.Null(fixture.Repository.LookedUpHash);
        Assert.Null(fixture.Repository.Rotation);
    }

    [Fact]
    public async Task Refresh_UnknownTokenDoesNotRotate()
    {
        using var fixture = new Fixture();
        Assert.Null(await fixture.Service.RefreshAsync(new() { RefreshToken = "unknown" }));
        Assert.Equal(fixture.Tokens.HashRefreshToken("unknown"), fixture.Repository.LookedUpHash);
        Assert.Null(fixture.Repository.Rotation);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Refresh_ReturnsTokensOnlyWhenAtomicRotationSucceeds(bool succeeds)
    {
        using var fixture = new Fixture();
        var session = await fixture.AddSession();
        fixture.Repository.FoundSession = session;
        fixture.Repository.RotateResult = succeeds;
        var before = DateTime.UtcNow;

        var result = await fixture.Service.RefreshAsync(new() { RefreshToken = "old-token" });

        var rotation = Assert.IsType<Rotation>(fixture.Repository.Rotation);
        Assert.Equal(session.Id, rotation.SessionId);
        Assert.Equal(fixture.Tokens.HashRefreshToken("old-token"), rotation.OldHash);
        Assert.NotEqual(rotation.OldHash, rotation.NewHash);
        Assert.InRange(rotation.Now, before, DateTime.UtcNow);
        if (!succeeds)
        {
            Assert.Null(result);
            return;
        }
        Assert.NotNull(result);
        Assert.Equal(fixture.Tokens.HashRefreshToken(result.RefreshToken), rotation.NewHash);
        var jwt = new System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler().ReadJwtToken(result.AccessToken);
        Assert.Equal(session.UserId.ToString(), jwt.Subject);
        Assert.Equal(session.Id.ToString(), jwt.Claims.Single(c => c.Type == "sid").Value);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Validator_PassesIdentityInactivityWindowAndCancellation(bool valid)
    {
        using var fixture = new Fixture();
        fixture.Repository.TouchResult = valid;
        var userId = Guid.NewGuid();
        var sessionId = Guid.NewGuid();
        using var cancellation = new CancellationTokenSource();
        var before = DateTime.UtcNow;

        Assert.Equal(valid, await new SessionValidator(fixture.Repository)
            .ValidateAndTouchAsync(userId, sessionId, cancellation.Token));

        var touch = Assert.IsType<Touch>(fixture.Repository.Touch);
        Assert.Equal(userId, touch.UserId);
        Assert.Equal(sessionId, touch.SessionId);
        Assert.InRange(touch.Now, before, DateTime.UtcNow);
        Assert.Equal(touch.Now.AddDays(-30), touch.Cutoff);
        Assert.Equal(cancellation.Token, touch.Cancellation);
    }

    [Theory]
    [InlineData(null, "valid")]
    [InlineData("invalid", "valid")]
    [InlineData("valid", null)]
    [InlineData("valid", "invalid")]
    public async Task BearerValidation_RejectsMissingOrMalformedClaimsWithoutTouchingSession(string? sub, string? sid)
    {
        using var fixture = new Fixture();
        var context = BearerContext(Principal(sub, sid));
        await new SessionJwtBearerEvents(new SessionValidator(fixture.Repository)).TokenValidated(context);
        Assert.NotNull(context.Result?.Failure);
        Assert.Null(fixture.Repository.Touch);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task BearerValidation_RejectsInvalidSessionAndAcceptsValidSession(bool valid)
    {
        using var fixture = new Fixture();
        fixture.Repository.TouchResult = valid;
        var context = BearerContext(Principal("valid", "valid"));
        await new SessionJwtBearerEvents(new SessionValidator(fixture.Repository)).TokenValidated(context);
        Assert.NotNull(fixture.Repository.Touch);
        if (valid) Assert.Null(context.Result?.Failure);
        else Assert.NotNull(context.Result?.Failure);
    }

    [Fact]
    public async Task LogoutEndpoint_UsesTokenIdentityAndReturnsNoContent()
    {
        using var fixture = new Fixture();
        var session = await fixture.AddSession();
        var controller = fixture.Controller(Principal(session.UserId.ToString(), session.Id.ToString()));
        Assert.IsType<NoContentResult>(await controller.Logout());
        Assert.NotNull(session.RevokedAtUtc);
    }

    [Fact]
    public async Task LogoutEndpoint_MapsOwnershipErrorToBadRequest()
    {
        using var fixture = new Fixture();
        var session = await fixture.AddSession();
        var controller = fixture.Controller(Principal("valid", session.Id.ToString()));
        var result = Assert.IsType<BadRequestObjectResult>(await controller.Logout());
        Assert.Equal(AuthenticationErrorCodes.NotSessionOwner,
            JsonSerializer.SerializeToElement(result.Value).GetProperty("Code").GetString());
        Assert.Null(session.RevokedAtUtc);
    }

    [Theory]
    [InlineData(null, "valid")]
    [InlineData("invalid", "valid")]
    [InlineData("valid", null)]
    [InlineData("valid", "invalid")]
    public async Task LogoutEndpoint_RejectsInvalidClaims(string? sub, string? sid)
    {
        using var fixture = new Fixture();
        Assert.IsType<UnauthorizedResult>(await fixture.Controller(Principal(sub, sid)).Logout());
    }

    [Fact]
    public async Task LogoutAllEndpoint_UsesTokenUserAndReturnsMessage()
    {
        using var fixture = new Fixture();
        fixture.Repository.RevokedCount = 2;
        var userId = Guid.NewGuid();
        var result = Assert.IsType<OkObjectResult>(await fixture.Controller(Principal(userId.ToString(), "valid")).LogoutAll());
        Assert.Equal(userId, fixture.Repository.RevokedUserId);
        Assert.Equal("2 Sessions have been Terminated",
            JsonSerializer.SerializeToElement(result.Value).GetProperty("Message").GetString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("invalid")]
    public async Task LogoutAllEndpoint_RejectsInvalidUserClaim(string? sub)
    {
        using var fixture = new Fixture();
        Assert.IsType<UnauthorizedResult>(await fixture.Controller(Principal(sub, "valid")).LogoutAll());
        Assert.Null(fixture.Repository.RevokedUserId);
    }

    private static ClaimsPrincipal Principal(string? sub, string? sid)
    {
        var claims = new List<Claim>();
        if (sub is not null) claims.Add(new("sub", sub == "valid" ? Guid.NewGuid().ToString() : sub));
        if (sid is not null) claims.Add(new("sid", sid == "valid" ? Guid.NewGuid().ToString() : sid));
        return new(new ClaimsIdentity(claims, "Bearer"));
    }

    private static TokenValidatedContext BearerContext(ClaimsPrincipal principal) => new(
        new DefaultHttpContext(), new AuthenticationScheme("Bearer", null, typeof(JwtBearerHandler)),
        new JwtBearerOptions()) { Principal = principal };

    private sealed class Fixture : IDisposable
    {
        public ForgebaseDbContext Db { get; } = new(new DbContextOptionsBuilder<ForgebaseDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        public SessionDouble Repository { get; }
        public TokenService Tokens { get; } = new(Options.Create(new JwtOptions
        {
            Issuer = "tests", Audience = "tests", SigningKeyBase64 = Convert.ToBase64String(new byte[32])
        }));
        // These session methods do not use registration, email, or unit-of-work dependencies.
        public AuthService Service => new(null!, null!, null!, null!, null!, Tokens, null!, null!, Repository, null!, new SessionOptions(), null!, null!, null!);
        public Fixture() => Repository = new(Db);
        public async Task<Session> AddSession(Guid? userId = null)
        {
            var session = new Session
            {
                Id = Guid.NewGuid(), UserId = userId ?? Guid.NewGuid(),
                RefreshTokenHash = Guid.NewGuid().ToString(), ExpiresAtUtc = DateTime.UtcNow.AddDays(1)
            };
            await Repository.AddAsync(session);
            return session;
        }
        public AuthController Controller(ClaimsPrincipal principal) => new(Service)
        {
            ControllerContext = new() { HttpContext = new DefaultHttpContext { User = principal } }
        };
        public void Dispose() => Db.Dispose();
    }

    private sealed record Rotation(Guid SessionId, string OldHash, string NewHash, DateTime Now);
    private sealed record Touch(Guid UserId, Guid SessionId, DateTime Now, DateTime Cutoff, CancellationToken Cancellation);

    // Real persistence for single-session logout; controlled results for atomic database operations.
    private sealed class SessionDouble(ForgebaseDbContext db) : Repository<Session>(db), ISessionRepository
    {
        public Session? FoundSession { get; set; }
        public string? LookedUpHash { get; private set; }
        public bool RotateResult { get; set; }
        public Rotation? Rotation { get; private set; }
        public bool TouchResult { get; set; }
        public Touch? Touch { get; private set; }
        public int RevokedCount { get; set; }
        public Guid? RevokedUserId { get; private set; }
        public Task<Session?> GetByRefreshTokenHashAsync(string hash, CancellationToken cancellationToken = default)
        {
            LookedUpHash = hash;
            return Task.FromResult(FoundSession);
        }
        public Task<bool> TryRotateRefreshTokenAsync(Guid sessionId, string oldHash, string newHash, DateTime now,
            CancellationToken cancellationToken = default)
        {
            Rotation = new(sessionId, oldHash, newHash, now);
            return Task.FromResult(RotateResult);
        }
        public Task<bool> TryTouchActiveSessionAsync(Guid userId, Guid sessionId, DateTime now, DateTime inactivityCutoff,
            CancellationToken cancellationToken = default)
        {
            Touch = new(userId, sessionId, now, inactivityCutoff, cancellationToken);
            return Task.FromResult(TouchResult);
        }
        public Task<int> RevokeActiveSessionsByUserIdAsync(Guid userId, CancellationToken cancellationToken = default)
        {
            RevokedUserId = userId;
            return Task.FromResult(RevokedCount);
        }
        public Task<List<Session>> GetActiveSessionsByUserIdAsync(Guid userId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }
}
