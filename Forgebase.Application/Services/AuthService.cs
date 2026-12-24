using System.Data.Common;
using Forgebase.Application.Common.Configuration;
using Forgebase.Application.Common.Exceptions;
using Forgebase.Application.Common.Interfaces;
using Forgebase.Application.Common.Options;
using Forgebase.Application.Common.Text;
using Forgebase.Domain.Entities;

public class AuthService : IAuthService
{
    private readonly IOrrganizationInvitationService _organizationInvitationService;
    private readonly IInvitationRepository _invitationRepository;
    private readonly IUserRepository _userRepository;
    private readonly IUserService _userService;
    private readonly IRoleRepository _roleRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IEmailOutbox _emailOutbox;
    private readonly SiteOptions _siteOptions;
    private readonly IOrganizationRepository _organizationRepository;
    private readonly IOtpService _otpService;
    private readonly ISessionRepository _sessionRepository;
    private readonly SessionOptions _sessionOptions;
    private readonly ITokenService _tokenService;
    private readonly IOrganizationMembershipRepository _organizationMembershipRepository;
    private readonly ILoginThrottle _loginThrottle;

    public AuthService(IUserRepository userRepository,
      IUnitOfWork unitOfWork,
      IInvitationRepository invitationRepository,
      IEmailOutbox emailOutbox,
      SiteOptions siteOptions,
      ITokenService tokenService,
      IOtpService otpService,
      IOrganizationRepository organizationRepository,
      ISessionRepository sessionRepository,
      IOrganizationMembershipRepository organizationMembershipRepository,
      SessionOptions sessionOptions,
      IUserService userService,
      IOrrganizationInvitationService organizationInvitationService, IRoleRepository roleRepository,
      ILoginThrottle loginThrottle)
    {
        _loginThrottle = loginThrottle;
        _roleRepository = roleRepository;
        _organizationInvitationService = organizationInvitationService;
        _userService = userService;
        _sessionRepository = sessionRepository;
        _sessionOptions = sessionOptions;
        _userRepository = userRepository;
        _unitOfWork = unitOfWork;
        _invitationRepository = invitationRepository;
        _emailOutbox = emailOutbox;
        _siteOptions = siteOptions;
        _organizationRepository = organizationRepository;
        _otpService = otpService;
        _tokenService = tokenService;
        _organizationMembershipRepository = organizationMembershipRepository;
    }

    public async Task RegisterInvitedUserAsync(RegisterUserDto request, string token)
    {
        var invitation = await _organizationInvitationService.ValidateInvitationAsync(request.Email, token);
        var user = await _userService.CreateUserAsync(request);
        user.VerifyAccount();

        await _unitOfWork.BeginTransactionAsync();
        try
        {
            user = await _userRepository.AddAsync(user);
            await _organizationInvitationService.JoinOrganizationAsync(invitation, user);
            await _unitOfWork.CommitAsync();
        }
        catch
        {
            await _unitOfWork.RollbackAsync();
            throw;
        }
    }

    public async Task RegisterUserAsync(RegisterUserDto request)
    {
        var user = await _userService.CreateUserAsync(request);

        Invitation invitation;


        await _unitOfWork.BeginTransactionAsync();

        try
        {
            user = await _userRepository.AddAsync(user);


            invitation = new Invitation(user.Id);

            invitation = await _invitationRepository.AddAsync(invitation);

            var invitationUrl = new UriBuilder(_siteOptions.Url);
            var existingQuery = invitationUrl.Query.TrimStart('?');
            invitationUrl.Query = (existingQuery.Length > 0 ? existingQuery + "&" : "")
                + $"invitationId={invitation.Id:D}";
            // Queued with the account, so the email exists exactly when the registration does.
            _emailOutbox.Enqueue(user.Email, "Welcome to Forgebase",
                $"Hi {user.FirstName},\n\nOpen this link to accept your invitation and continue your registration:\n" +
                $"{invitationUrl.Uri.AbsoluteUri}\n\n" +
                $"This invitation expires at {invitation.ExpiresAt:yyyy-MM-dd HH:mm:ss} UTC.\n\n" +
                "The Forgebase team");

            await _unitOfWork.CommitAsync();
        }
        catch
        {
            await _unitOfWork.RollbackAsync();
            throw;
        }
    }

    public async Task CompleteRegistrationAsync(RegisterOrganizationDto request)
    {
        var invitation = await _invitationRepository.GetByIdAsync(request.InvitationId)
            ?? throw new BadRequestException(AuthenticationErrorCodes.InvitationNotFound, "Invitation Not Found");

        if (invitation.IsUsed)
        {
            throw new BadRequestException(AuthenticationErrorCodes.InvitationUsed, "Invitation Used");
        }

        var now = DateTime.UtcNow;

        if (now > invitation.ExpiresAt)
        {
            throw new BadRequestException(AuthenticationErrorCodes.InvitationIsExpired, "Invitation Expired. Contact Admin");

        }

        var user = await _userRepository.GetByIdAsync(invitation.UserId)
            ?? throw new BadRequestException(AuthenticationErrorCodes.UserNotFound, "User Not Found");

        user.VerifyAccount();
        user.UpdatedAt = DateTime.UtcNow;

        await _unitOfWork.BeginTransactionAsync();

        try
        {

            await _userRepository.UpdateAsync(user);

            invitation.IsUsed = true;
            invitation.UpdatedAt = DateTime.UtcNow;

            await _invitationRepository.UpdateAsync(invitation);

            var organization = new Organization
            {
                Name = request.OrganizationName,
                Description = request.Description,
            };

            organization = await _organizationRepository.AddAsync(organization);

            var membership = new OrganizationMembership
            {
                OrganizationId = organization.Id,
                OrgUserId = user.Id,
                IsOwner = true,
            };

            await _organizationMembershipRepository.AddAsync(membership);
            await _roleRepository.SetAdminAsync(organization.Id, user.Id, true);

            await _unitOfWork.CommitAsync();
        }
        catch
        {
            await _unitOfWork.RollbackAsync();
            throw;
        }
    }


    public async Task<object> LoginAsync(LoginDto request)
    {
        var fixedEmail = StringHelper.TrimRequired(request.Email, true);
        // Checked before the account lookup, so unknown and real addresses are limited alike.
        if (!_loginThrottle.TryAcquire(fixedEmail, out var retryAfter))
            throw new TooManyRequestsException(AuthenticationErrorCodes.TooManyLoginAttempts,
                $"Too many sign-in attempts. Try again in {Math.Max(1, (int)Math.Ceiling(retryAfter.TotalMinutes))} minutes.", retryAfter);
        var user = await _userRepository.GetUserByEmailAsync(fixedEmail)
         ?? throw new BadRequestException(AuthenticationErrorCodes.WrongCredintials, "Wrong Credintials");

        if (!user.IsVerified)
        {
            throw new BadRequestException(AuthenticationErrorCodes.UserNotVerified, "User Not Verified");
        }

        var PasswordVerified = VerifyPassword(request.Password, user.PasswordHash);

        if (!PasswordVerified)
        {
            throw new BadRequestException(AuthenticationErrorCodes.WrongCredintials, "Wrong Credintials");
        }
        _loginThrottle.Reset(fixedEmail);


        var organizations = await _organizationMembershipRepository.GetActiveOrganizationsByUserIdAsync(user.Id);
        var organizationId = request.OrganizationId;
        if (!organizationId.HasValue)
        {
            if (organizations.Count > 1)
                return organizations;
            organizationId = organizations.Count == 1 ? organizations[0].Id : null;
        }
        else if (!organizations.Any(organization => organization.Id == organizationId))
        {
            throw InvalidOrganizationSelection();
        }


        OtpResult otpResult;
        await _unitOfWork.BeginTransactionAsync();
        try
        {
            otpResult = await _otpService.ProcessAsync(user.Id, fixedEmail, request.Otp,
                verify: !string.IsNullOrWhiteSpace(request.Otp));
            // Persist failed attempts as well as successful consumption.
            await _unitOfWork.CommitAsync();
        }
        catch
        {
            await _unitOfWork.RollbackAsync();
            throw;
        }
        if (otpResult.Failure is { } failure)
            throw new BadRequestException(failure.Code, failure.Message);
        if (otpResult.Challenge is not null)
            return otpResult.Challenge;

        await _unitOfWork.BeginTransactionAsync();

        try
        {


            var sessionId = Guid.NewGuid();

            var accessToken = _tokenService.CreateAccessToken(
                user.Id,
                sessionId);

            var refreshToken = _tokenService.CreateRefreshToken();

            var refreshTokenHash = _tokenService.HashRefreshToken(
                refreshToken);

            await _sessionRepository.AddAsync(new Session
            {
                Id = sessionId,
                OrganizationId = organizationId,
                UserId = user.Id,
                RefreshTokenHash = refreshTokenHash,
                ExpiresAtUtc = DateTime.UtcNow.AddDays(_sessionOptions.LifetimeDays)
            });


            await _unitOfWork.CommitAsync();


            return new
            {
                AccessToken = accessToken.Token,
                AccessTokenExpiresAtUtc = accessToken.ExpiresAtUtc,
                RefreshToken = refreshToken
            };
        }
        catch
        {
            await _unitOfWork.RollbackAsync();
            throw;

        }

    }

    public async Task<object> ForgetPasswordAsync(ForgetPasswordDto request)
    {
        var email = StringHelper.TrimRequired(request.Email, true);
        var user = await _userRepository.GetUserByEmailAsync(email);
        var starting = request.RecoveryId is null && string.IsNullOrWhiteSpace(request.Otp)
            && request.Password is null && request.ConfirmPassword is null;
        if (starting)
        {
            await _unitOfWork.BeginTransactionAsync();
            try
            {
                var result = await _otpService.ProcessAsync(
                    user is { IsVerified: true, IsDeleted: false } ? user.Id : null,
                    email, null, verify: false, passwordRecovery: true);
                await _unitOfWork.CommitAsync();
                return result.Challenge ?? new { Message = "If the account is eligible, a recovery email has been sent." };
            }
            catch
            {
                await _unitOfWork.RollbackAsync();
                throw;
            }
        }

        if (user is null || !user.IsVerified || user.IsDeleted)
            throw new BadRequestException(AuthenticationErrorCodes.InvalidOtp, "Invalid recovery request");

        ValidateNewPassword(request.Password, request.ConfirmPassword);
        OtpFailure? failure;
        await _unitOfWork.BeginTransactionAsync();
        try
        {
            failure = (await _otpService.ProcessAsync(user.Id, email, request.Otp,
                verify: true, passwordRecovery: true, recoveryId: request.RecoveryId)).Failure;
            if (failure is null)
                await UpdatePassword(user, request.Password!);
            // Failed attempts must persist even though the request returns an error.
            await _unitOfWork.CommitAsync();
        }
        catch
        {
            await _unitOfWork.RollbackAsync();
            throw;
        }
        if (failure is not null)
            throw new BadRequestException(failure.Code, failure.Message);
        return new { Message = "Password reset successfully." };
    }

    public async Task ResetPasswordAsync(Guid userId, ResetPasswordDto request)
    {
        ValidateNewPassword(request.Password, request.ConfirmPassword);
        var user = await _userRepository.GetByIdAsync(userId);
        if (user is null || user.IsDeleted)
            throw new BadRequestException(AuthenticationErrorCodes.UserNotFound, "User Not Found");
        // A valid access token alone (for example a stolen one) must not be enough to take over the account.
        if (string.IsNullOrEmpty(request.CurrentPassword) || !VerifyPassword(request.CurrentPassword, user.PasswordHash))
            throw new BadRequestException(AuthenticationErrorCodes.CurrentPasswordIncorrect, "Current password is incorrect");

        await _unitOfWork.BeginTransactionAsync();
        try
        {
            await UpdatePassword(user, request.Password);
            await _unitOfWork.CommitAsync();
        }
        catch
        {
            await _unitOfWork.RollbackAsync();
            throw;
        }
    }

    private static void ValidateNewPassword(string? password, string? confirmation)
    {
        if (password != confirmation)
            throw new BadRequestException(AuthenticationErrorCodes.PasswordMissmatch, "Password Missmatch");
        if (string.IsNullOrWhiteSpace(password) || password.Length > 20 || !PasswordValidator.IsValid(password))
            throw new BadRequestException(AuthenticationErrorCodes.WeakPassword, "Weak Password");
    }

    private async Task UpdatePassword(User user, string password)
    {
        user.ChangePassword(HashPassword(password));
        user.UpdatedAt = DateTime.UtcNow;
        await _userRepository.UpdateAsync(user);
        await _sessionRepository.RevokeActiveSessionsByUserIdAsync(user.Id);
    }

    public async Task LogoutAsync(Guid userId, Guid sId)
    {
        var session = await _sessionRepository.GetByIdAsync(sId) ?? throw new BadRequestException(AuthenticationErrorCodes.SessionNotFound, "Session Not Found");

        if (session.UserId != userId)
        {
            throw new BadRequestException(AuthenticationErrorCodes.NotSessionOwner, "Not Session Owner");
        }

        session.RevokedAtUtc = DateTime.UtcNow;

        await _sessionRepository.UpdateAsync(session);
    }


    public async Task<string> LogoutAllAsync(Guid userId)
    {
        var num = await _sessionRepository.RevokeActiveSessionsByUserIdAsync(userId);
        return $"{num} Sessions have been Terminated";
    }

    public async Task<TokenResponse?> RefreshAsync(
    RefreshTokenDto request)
    {
        if (string.IsNullOrWhiteSpace(request.RefreshToken))
            return null;

        var oldHash = _tokenService.HashRefreshToken(
            request.RefreshToken);

        var session = await _sessionRepository.GetByRefreshTokenHashAsync(
            oldHash);

        if (session is null)
            return null;

        var newRefreshToken = _tokenService.CreateRefreshToken();

        var newHash = _tokenService.HashRefreshToken(newRefreshToken);

        var accessToken = _tokenService.CreateAccessToken(
            session.UserId,
            session.Id);

        var rotated = await _sessionRepository.TryRotateRefreshTokenAsync(
            session.Id,
            oldHash,
            newHash,
            DateTime.UtcNow);

        if (!rotated)
            return null;

        return new TokenResponse(
            accessToken.Token,
            accessToken.ExpiresAtUtc,
            newRefreshToken);
    }

    public async Task<MeDto> GetMeInfo(Guid userId, Guid sessionId)
    {
        var user = await _userRepository.GetByIdAsync(userId)
         ?? throw new NotFoundException(AuthenticationErrorCodes.UserNotFound, "user not found");

        var session = await _sessionRepository.GetByIdAsync(sessionId)
         ?? throw new BadRequestException(AuthenticationErrorCodes.SessionNotFound, "Session Not Found");

        if (session.UserId != userId)
            throw new BadRequestException(AuthenticationErrorCodes.NotSessionOwner, "Not Session Owner");

        var organizations = await _organizationMembershipRepository.GetActiveOrganizationsByUserIdAsync(userId);
        var activeOrganization = organizations.SingleOrDefault(organization => organization.Id == session.OrganizationId);

        var response = new MeDto
        {
            Id = user.Id,
            FirstName = user.FirstName,
            LastName = user.LastName,
            Email = user.Email,
            IsAdmin = activeOrganization is not null && await _organizationMembershipRepository.IsAdminAsync(userId, activeOrganization.Id),
            Permissions = activeOrganization is null ? Array.Empty<string>()
                : await _organizationMembershipRepository.GetEffectivePermissionsAsync(userId, activeOrganization.Id),
            ActiveOrganization = activeOrganization
        };

        return response;
    }


    public async Task<List<UserOrganizationDto>> GetSwitchOrganizationsAsync(Guid userId, Guid sessionId)
    {
        var session = await _sessionRepository.GetByIdAsync(sessionId)
            ?? throw new BadRequestException(AuthenticationErrorCodes.SessionNotFound, "Session Not Found");

        if (session.UserId != userId)
            throw new BadRequestException(AuthenticationErrorCodes.NotSessionOwner, "Not Session Owner");

        var organizations = await _organizationMembershipRepository.GetActiveOrganizationsByUserIdAsync(userId);
        return organizations.Where(organization => organization.Id != session.OrganizationId).ToList();
    }

    public async Task<MeDto> SwitchAccount(Guid userId, Guid sessionId, Guid organizationId)
    {
        var user = await _userRepository.GetByIdAsync(userId)
       ?? throw new NotFoundException(AuthenticationErrorCodes.UserNotFound, "user not found");

        var session = await _sessionRepository.GetByIdAsync(sessionId)
         ?? throw new BadRequestException(AuthenticationErrorCodes.SessionNotFound, "Session Not Found");

        if (session.UserId != userId)
            throw new BadRequestException(AuthenticationErrorCodes.NotSessionOwner, "Not Session Owner");

        var organizations = await _organizationMembershipRepository.GetActiveOrganizationsByUserIdAsync(userId);
        var organization = organizations.SingleOrDefault(candidate => candidate.Id == organizationId)
            ?? throw InvalidOrganizationSelection();

        session.OrganizationId = organizationId;

        await _sessionRepository.UpdateAsync(session);

        var response = new MeDto
        {
            Id = user.Id,
            FirstName = user.FirstName,
            LastName = user.LastName,
            Email = user.Email,
            IsAdmin = await _organizationMembershipRepository.IsAdminAsync(userId, organization.Id),
            Permissions = await _organizationMembershipRepository.GetEffectivePermissionsAsync(userId, organization.Id),
            ActiveOrganization = organization
        };

        return response;
    }




    private static BadRequestException InvalidOrganizationSelection() =>
        new(AuthenticationErrorCodes.MembershipNotFound, "Organization is not available.");

    //Helpers=========================================================================================

    private static string HashPassword(string password) => BCrypt.Net.BCrypt.HashPassword(password);

    private static bool VerifyPassword(string password, string hash) => BCrypt.Net.BCrypt.Verify(password, hash);

}
