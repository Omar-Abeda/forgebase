using Forgebase.Application.Interfaces.Repositories;
using Forgebase.Domain.Entities;

public interface IUserRepository: IRepository<User>
{

    Task<bool> ExistByEmailAsync(string email, Guid? excludedUserId = null, CancellationToken cancellationToken = default);

    Task<User?> GetUserByEmailAsync(string email, CancellationToken cancellationToken = default);
    
}