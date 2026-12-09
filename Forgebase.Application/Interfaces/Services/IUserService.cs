using Forgebase.Domain.Entities;

public interface IUserService
{
    Task<User> CreateUserAsync(RegisterUserDto request);
}
