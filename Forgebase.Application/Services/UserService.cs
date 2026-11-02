using Forgebase.Application.Common.Exceptions;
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
            OrganizationId = user.OrganizationId,
            CreatedAt = user.CreatedAt,
            UpdatedAt = user.UpdatedAt
        };
    }

}
