public interface IAuthService
{
    Task<object> ForgetPasswordAsync(ForgetPasswordDto request);

    Task ResetPasswordAsync(Guid userId, ResetPasswordDto request);

    Task<object> LoginAsync(LoginDto request);

    Task RegisterInvitedUserAsync(RegisterUserDto request, string token);

    Task RegisterUserAsync(RegisterUserDto request);

    Task CompleteRegistrationAsync(RegisterOrganizationDto request);

    Task LogoutAsync(Guid userId, Guid sId);

    Task<string> LogoutAllAsync(Guid userId);

    Task<TokenResponse?> RefreshAsync(
   RefreshTokenDto request);


    Task<MeDto> GetMeInfo(Guid userId, Guid SessionId);

    Task<List<UserOrganizationDto>> GetSwitchOrganizationsAsync(Guid userId, Guid sessionId);

    Task<MeDto> SwitchAccount(Guid userId, Guid sessionId, Guid organizationId);
}
