using Forgebase.Application.Common.Configuration;
using Forgebase.Application.Common.Exceptions;
using Forgebase.Application.Common.Interfaces;
using Forgebase.Domain.Entities;

public class AuthService : IAuthService
{
    private readonly IInvitationRepository _invitationRepository;
    private readonly IUserRepository _userRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IEmailSender _emailSender;
    private readonly SiteOptions _siteOptions;
    private readonly IOrganizationRepository _organizationRepository;

   public AuthService(IUserRepository userRepository,
     IUnitOfWork unitOfWork,
     IInvitationRepository invitationRepository,
     IEmailSender emailSender,
     SiteOptions siteOptions,
     IOrganizationRepository organizationRepository)
    {
        _userRepository = userRepository;
        _unitOfWork = unitOfWork;
        _invitationRepository = invitationRepository;
        _emailSender = emailSender;
        _siteOptions = siteOptions;
        _organizationRepository = organizationRepository;
    }

    public async Task RegisterUserAsync(RegisterUserDto request)
    {
        if(request.Password != request.ConfirmPassword)
        {
            throw new BadRequestException(RegistrationErrorCodes.PasswordMissmatch, "Password Missmatch");
        }

        if (!PasswordValidator.IsValid(request.Password))
        {
            throw new BadRequestException(RegistrationErrorCodes.WeakPassword, "Weak Password");
        }

        request.Password = HashPassword(request.Password);

        var emailCheck = await _userRepository.ExistByEmailAsync(request.Email);

        if (emailCheck)
        {
            throw new BadRequestException(RegistrationErrorCodes.EmailAlreadyExist, "Email Already Exists");
        }

        var user = new User(
            email: request.Email,
            passwordHash: request.Password,
            isVerified: false,
            firstName: request.FirstName,
            lastName: request.LastName);

        Invitation invitation;


        await _unitOfWork.BeginTransactionAsync();

        try
        {
            user = await _userRepository.AddAsync(user);


            invitation = new Invitation(user.Id);

            invitation =  await _invitationRepository.AddAsync(invitation);


            await _unitOfWork.CommitAsync();
        }
        catch
        {
            await _unitOfWork.RollbackAsync();
            throw;
        }

        try
        {
            var invitationUrl = new UriBuilder(_siteOptions.Url);
            var existingQuery = invitationUrl.Query.TrimStart('?');
            invitationUrl.Query = (existingQuery.Length > 0 ? existingQuery + "&" : "")
                + $"invitationId={invitation.Id:D}";

            await _emailSender.SendAsync(user.Email, "Welcome to Forgebase",
                $"Hi {user.FirstName},\n\nOpen this link to accept your invitation and continue your registration:\n" +
                $"{invitationUrl.Uri.AbsoluteUri}\n\n" +
                $"This invitation expires at {invitation.ExpiresAt:yyyy-MM-dd HH:mm:ss} UTC.\n\n" +
                "The Forgebase team");
        }
        catch (Exception)
        {
            System.Diagnostics.Trace.TraceWarning("Invitation email could not be sent for user {0}.", user.Id);
        }

     
    }

    public async Task CompleteRegistrationAsync(RegisterOrganizationDto request)
    {
        var invitation = await _invitationRepository.GetByIdAsync(request.InvitationId) 
            ?? throw new BadRequestException(RegistrationErrorCodes.InvitationNotFound, "Invitation Not Found");

        if (invitation.IsUsed)
        {
            throw new BadRequestException(RegistrationErrorCodes.InvitationUsed, "Invitation Used");
        }

        var now = DateTime.UtcNow;

        if(now > invitation.ExpiresAt)
        {
            throw new BadRequestException(RegistrationErrorCodes.InvitationIsExpired, "Invitation Expired. Contact Admin");

        }

        var user = await _userRepository.GetByIdAsync(invitation.UserId)
            ?? throw new BadRequestException(RegistrationErrorCodes.UserNotFound, "User Not Found");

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
                OwnerId = user.Id
            };

            organization = await _organizationRepository.AddAsync(organization);

        
            await _unitOfWork.CommitAsync();
        }
        catch
        {
            await _unitOfWork.RollbackAsync();
            throw;
        }






    }




    //Helpers=========================================================================================

    private static string HashPassword(string password) => BCrypt.Net.BCrypt.HashPassword(password);

    private static bool VerifyPassword(string password, string hash) => BCrypt.Net.BCrypt.Verify(password, hash);
}
