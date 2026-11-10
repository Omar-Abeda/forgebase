using Forgebase.Infrastructure.Persistence;
using Forgebase.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;

public class OtpRepository : Repository<Otp>, IOtpRepository
{
    private readonly ForgebaseDbContext _context;


    public OtpRepository(ForgebaseDbContext dbContext) : base(dbContext)
    {
        _context = dbContext;
    }


    public async Task<Otp?> GetActiveOtpAsync(Guid userId, DateTime now)
    {
        return await _context.Otps
            .Where(o => o.UserId == userId &&
                        o.CreatedAt >= now.AddMinutes(-5) &&
                        !o.IsUsed)
            .OrderByDescending(o => o.CreatedAt)
            .FirstOrDefaultAsync();

    }


    public async Task<Otp?> GetLatestUnusedByUserAsync(Guid userId)
    {
        return await _context.Otps
            .Where(o => o.UserId == userId && !o.IsUsed)
            .OrderByDescending(o => o.CreatedAt)
            .ThenByDescending(o => o.Id)
            .FirstOrDefaultAsync();
    }
}