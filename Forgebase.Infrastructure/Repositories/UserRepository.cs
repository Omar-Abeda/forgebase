using Forgebase.Domain.Entities;
using Forgebase.Infrastructure.Persistence;
using Forgebase.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;

public class UserRepository : Repository<User>, IUserRepository
{

    private readonly ForgebaseDbContext _context;

    public UserRepository(ForgebaseDbContext dbContext) : base(dbContext)
    {
        _context = dbContext;
    }


    public async Task<bool> ExistByEmailAsync(string email, Guid? excludedUserId = null, CancellationToken cancellationToken = default)
    {
        return await _context.Users.AnyAsync(u => u.Email.ToLower() == email.ToLower()
        && (excludedUserId == null || u.Id != excludedUserId), cancellationToken);
        
    }

    public async Task<User?> GetUserByEmailAsync(string email, CancellationToken cancellationToken = default)
    {
        return await _context.Users.FirstOrDefaultAsync(u => u.Email.ToLower() == email && !u.IsDeleted, cancellationToken);
    }
}