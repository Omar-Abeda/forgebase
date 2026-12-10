using Forgebase.Application.Common.Options;
using Xunit;

namespace Forgebase.Test.Services;

public class OtpServiceTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Disabled_SkipsSendingAndVerification_ForEveryPurpose(bool recovery, bool verify)
    {
        var service = new OtpService(null!, null!, null!, new OtpOptions { RequireForLogin = false });
        var result = await service.ProcessAsync(Guid.NewGuid(), "user@example.test", null,
            verify, recovery, Guid.NewGuid());
        Assert.Null(result.Challenge);
        Assert.Null(result.Failure);
    }
}
