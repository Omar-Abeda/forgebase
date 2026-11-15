using Forgebase.Application.Interfaces.Repositories;

public interface IOtpRepository : IRepository<Otp>
{
    Task<Otp?> GetActiveOtpAsync(Guid userId, DateTime now, bool isPasswordRecovery = false);

    Task<Otp?> GetLatestUnusedByUserAsync(Guid userId);
}