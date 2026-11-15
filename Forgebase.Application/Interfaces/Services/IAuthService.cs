public interface IAuthService
{
    Task<object> ForgetPasswordAsync(ForgetPasswordDto request);

    Task ResetPasswordAsync(Guid userId, ResetPasswordDto request);

    Task<object> LoginAsync(LoginDto request);

    Task RegisterUserAsync(RegisterUserDto request);

    Task CompleteRegistrationAsync(RegisterOrganizationDto request);

    Task LogoutAsync(Guid userId, Guid sId);

    Task<string> LogoutAllAsync(Guid userId);

     Task<TokenResponse?> RefreshAsync(
    RefreshTokenDto request);
}
