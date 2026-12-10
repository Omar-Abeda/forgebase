public record OtpResult(object? Challenge, OtpFailure? Failure);

public interface IOtpService
{
    Task<OtpResult> ProcessAsync(Guid? userId, string email, string? code,
        bool verify, bool passwordRecovery = false, Guid? recoveryId = null);
}
