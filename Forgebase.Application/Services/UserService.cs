using Forgebase.Application.Common.Exceptions;
using Forgebase.Application.Common.Text;
using Forgebase.Application.Common.Configuration;
using Forgebase.Application.Common.Interfaces;
using Forgebase.Domain.Entities;

public class UserService: IUserService
{
    private readonly IUserRepository _userRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IInvitationRepository _invitationRepository;
    private readonly IEmailSender _emailSender;
    private readonly SiteOptions _siteOptions;

    public UserService(IUserRepository userRepository,
     IUnitOfWork unitOfWork,
     IInvitationRepository invitationRepository,
     IEmailSender emailSender,
     SiteOptions siteOptions)
    {
        _userRepository = userRepository;
        _unitOfWork = unitOfWork;
        _invitationRepository = invitationRepository;
        _emailSender = emailSender;
        _siteOptions = siteOptions;
    }




    // Builds a validated user; the caller owns persistence and the transaction.
    public async Task<User> CreateUserAsync(RegisterUserDto request)
    {
        var email = StringHelper.TrimRequired(request.Email, true);
        if (request.Password != request.ConfirmPassword)
        {
            throw new BadRequestException(AuthenticationErrorCodes.PasswordMissmatch, "Password Missmatch");
        }

        if (!PasswordValidator.IsValid(request.Password))
        {
            throw new BadRequestException(AuthenticationErrorCodes.WeakPassword, "Weak Password");
        }

        var passwordHash = BCrypt.Net.BCrypt.HashPassword(request.Password);

        var emailCheck = await _userRepository.ExistByEmailAsync(email);

        if (emailCheck)
        {
            throw new BadRequestException(AuthenticationErrorCodes.EmailAlreadyExist, "Email Already Exists");
        }

        var user = new User(
            email: email,
            passwordHash: passwordHash,
            isVerified: false,
            firstName: request.FirstName,
            lastName: request.LastName);

        return user;
    }

    //Private Functions
    private static UserResponseDto MapToDto(User user)
    {
        return new UserResponseDto
        {
            Id = user.Id,
            Email = user.Email,
            FirstName = user.FirstName,
            LastName = user.LastName,
            IsVerified = user.IsVerified,
            CreatedAt = user.CreatedAt,
            UpdatedAt = user.UpdatedAt
        };
    }

}
