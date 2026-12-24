using System.Security.Cryptography;
using System.Text;
using Forgebase.Application.Common.Interfaces;
using Forgebase.Application.Common.Configuration;
using Forgebase.Application.Common.Options;
using Forgebase.Domain.Entities;

public class OtpService : IOtpService
{
    private readonly IOtpRepository _otpRepository;
    private readonly IEmailSender _emailSender;
    private readonly SiteOptions _siteOptions;
    private readonly OtpOptions _options;

    public OtpService(IOtpRepository otpRepository, IEmailSender emailSender, SiteOptions siteOptions, OtpOptions options)
    {
        _otpRepository = otpRepository;
        _emailSender = emailSender;
        _siteOptions = siteOptions;
        _options = options;
    }

    // The caller owns the transaction so OTP consumption and password changes remain atomic.
    public async Task<OtpResult> ProcessAsync(Guid? userId, string email, string? code,
        bool verify, bool passwordRecovery = false, Guid? recoveryId = null)
    {
        // Login codes may be switched off for local development. Password recovery always
        // requires the emailed code: an email address alone must never reset a password.
        if (!passwordRecovery && !_options.RequireForLogin) return new(null, null);

        if (!verify)
        {
            if (!passwordRecovery)
                return new(await CreateAndSendOtpByEmail(userId!.Value, email), null);
            if (userId.HasValue)
                await SendRecoveryAsync(userId.Value, email);
            return new(new { Message = "If the account is eligible, a recovery email has been sent." }, null);
        }

        if (!passwordRecovery)
            return new(null, await VerifyOtp(userId!.Value, code ?? ""));

        var recovery = recoveryId.HasValue ? await _otpRepository.GetByIdAsync(recoveryId.Value) : null;
        if (userId is null || recovery is null || !recovery.IsPasswordRecovery ||
            recovery.UserId != userId || recovery.IsUsed || recovery.IsDeleted)
            return new(null, new(AuthenticationErrorCodes.InvalidOtp, "Invalid recovery request"));
        return new(null, await VerifyOtpRecord(recovery, code ?? ""));
    }

    private async Task SendRecoveryAsync(Guid userId, string email)
    {
        var existing = await _otpRepository.GetActiveOtpAsync(userId, DateTime.UtcNow, true);
        if (existing is null)
        {
            var otp = await _otpRepository.AddAsync(new Otp
            {
                UserId = userId,
                OtpCode = GenerateCode(),
                IsPasswordRecovery = true
            });
            var url = new UriBuilder(_siteOptions.Url);
            var query = url.Query.TrimStart('?');
            url.Query = (query.Length > 0 ? query + "&" : "") + $"recoveryId={otp.Id:D}";
            await _emailSender.SendAsync(email, "Reset your Forgebase password",
                $"Open this link to recover your password:\n{url.Uri.AbsoluteUri}\n\n" +
                $"Your verification code is: {otp.OtpCode}\n\n" +
                "This link and code expire in 5 minutes and can only be used once.");
        }
    }

    internal static string GenerateCode(int length = 6)
    {
        const string digits = "0123456789";
        var sb = new StringBuilder(length);

        for (int i = 0; i < length; i++)
        {
            sb.Append(digits[RandomNumberGenerator.GetInt32(digits.Length)]);
        }

        return sb.ToString();
    }

    private async Task<object> CreateAndSendOtpByEmail(Guid userId, string email)
    {

        var otp = await _otpRepository.GetActiveOtpAsync(userId, DateTime.UtcNow);

        if (otp == null)
        {
            var otpCode = GenerateCode();

            var newOtp = new Otp
            {
                OtpCode = otpCode,
                UserId = userId
            };

            newOtp = await _otpRepository.AddAsync(newOtp);

            await _emailSender.SendAsync(
            email,
            "Your Forgebase verification code",
            $"Your verification code is: {newOtp.OtpCode}\n\n" +
            "This code expires in 5 minutes and can only be used once.\n\n" +
            "If you didn't request this code, you can ignore this email.\n\n" +
            "The Forgebase team");

            return BuildOtpSentResponse(DateTime.UtcNow);
        }

        return BuildOtpAlreadySentResponse(DateTime.UtcNow);
    }

    private async Task<OtpFailure?> VerifyOtp(Guid userId, string otpCode)
    {
        var otp = await _otpRepository.GetLatestUnusedByUserAsync(userId);

        if (otp is null)
            return new(AuthenticationErrorCodes.InvalidOtp, "Invalid OTP");

        return await VerifyOtpRecord(otp, otpCode);
    }

    private async Task<OtpFailure?> VerifyOtpRecord(Otp otp, string otpCode)
    {
        if (otp.CreatedAt <= DateTime.UtcNow.AddMinutes(-5))
            return new(AuthenticationErrorCodes.OtpExpired, "The OTP has expired");

        if (otp.Attempts >= 3)
            return new(AuthenticationErrorCodes.OtpLocked, "OTP locked");

        if (otp.OtpCode != otpCode)
        {
            otp.Attempts++;

            if (otp.Attempts >= 3)
                otp.IsUsed = true;

            await _otpRepository.UpdateAsync(otp);

            return otp.IsUsed
                ? new(AuthenticationErrorCodes.OtpLocked, "Wrong OTP sent, locked")
                : new(AuthenticationErrorCodes.InvalidOtp, "Wrong OTP sent");
        }

        otp.IsUsed = true;
        await _otpRepository.UpdateAsync(otp);

        return null;
    }


    private object BuildOtpSentResponse(DateTime createdAtUtc)
    {
        var expiresAtUtc = createdAtUtc.AddMinutes(5);
        var expiresInMs = (long)Math.Max(0, (expiresAtUtc - DateTime.UtcNow).TotalMilliseconds);

        return new
        {
            message = "Otp Sent",
            expiresInMs
        };
    }

    private object BuildOtpAlreadySentResponse(DateTime createdAtUtc)
    {
        var expiresAtUtc = createdAtUtc.AddMinutes(5);
        var expiresInMs = (long)Math.Max(0, (expiresAtUtc - DateTime.UtcNow).TotalMilliseconds);

        return new
        {
            message = "Otp Has Already Been Sent",
            expiresInMs
        };
    }
}
