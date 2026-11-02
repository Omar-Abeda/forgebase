public interface IAuthService
{
    Task RegisterUserAsync(RegisterUserDto request);

    Task CompleteRegistrationAsync(RegisterOrganizationDto request);
}