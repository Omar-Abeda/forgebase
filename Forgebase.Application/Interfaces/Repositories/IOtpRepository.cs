using Forgebase.Application.Interfaces.Repositories;

public interface IOtpRepository: IRepository<Otp>
{
    Task<Otp?> GetActiveOtpAsync(Guid userId, DateTime now);

    Task<Otp?> GetByOtpAndUserAsync(Guid userId, string otpCode);
   
}