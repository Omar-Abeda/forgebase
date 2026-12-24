using Forgebase.Application.Common.Configuration;
using Forgebase.Application.Common.Options;
using Forgebase.Domain.Entities;
using Forgebase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Forgebase.Test.Services;

public class OtpServiceTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Disabled_SkipsLoginCodes(bool verify)
    {
        var service = new OtpService(null!, null!, null!, new OtpOptions { RequireForLogin = false });
        var result = await service.ProcessAsync(Guid.NewGuid(), "user@example.test", null, verify);
        Assert.Null(result.Challenge);
        Assert.Null(result.Failure);
    }

    // Regression: with login codes disabled, recovery used to accept an email and a new password alone.
    [Fact]
    public async Task Disabled_StillRequiresTheEmailedCodeForPasswordRecovery()
    {
        await using var db = new ForgebaseDbContext(new DbContextOptionsBuilder<ForgebaseDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var mail = new Mailbox();
        var service = new OtpService(new OtpRepository(db), mail, new SiteOptions(), new OtpOptions { RequireForLogin = false });
        var userId = Guid.NewGuid();

        var started = await service.ProcessAsync(userId, "user@example.test", null, verify: false, passwordRecovery: true);
        Assert.NotNull(started.Challenge);
        var recovery = await db.Otps.SingleAsync(o => o.IsPasswordRecovery);
        Assert.Contains(recovery.OtpCode, mail.Body);

        var missing = await service.ProcessAsync(userId, "user@example.test", null, verify: true, passwordRecovery: true);
        Assert.Equal(AuthenticationErrorCodes.InvalidOtp, missing.Failure?.Code);
        var wrong = await service.ProcessAsync(userId, "user@example.test", "wrong!", verify: true, passwordRecovery: true,
            recoveryId: recovery.Id);
        Assert.Equal(AuthenticationErrorCodes.InvalidOtp, wrong.Failure?.Code);
        var accepted = await service.ProcessAsync(userId, "user@example.test", recovery.OtpCode, verify: true,
            passwordRecovery: true, recoveryId: recovery.Id);
        Assert.Null(accepted.Failure);
        Assert.True(recovery.IsUsed);
    }

    private sealed class Mailbox : Forgebase.Application.Common.Interfaces.IEmailSender
    {
        public string Body { get; private set; } = "";
        public Task SendAsync(string recipient, string subject, string body, CancellationToken cancellationToken = default)
        { Body = body; return Task.CompletedTask; }
    }
}
