using Forgebase.Application.Common.Configuration;
using Forgebase.Application.Common.Exceptions;
using Forgebase.Application.Common.Interfaces;
using Forgebase.Application.Common.Text;

public class OrganizationInvitationService: IOrrganizationInvitationService
{

    private readonly IInvitationTokenGenerator _invitationTokenGenerator;
    private readonly IOrganizationMembershipRepository _organizationMembershipRepository;
    private readonly IOrganizationInvitationRepository _organizationInvitationRepository;
    private readonly IEmailSender _emailSender;
    private readonly SiteOptions _siteOptions;
    private readonly IOrganizationRepository _organizationRepository;

    public OrganizationInvitationService(IInvitationTokenGenerator invitationTokenGenerator,
    IOrganizationMembershipRepository organizationMembershipRepository,
    IOrganizationInvitationRepository organizationInvitationRepository,
    IOrganizationRepository organizationRepository,
    IEmailSender emailSender,
     SiteOptions siteOptions)
    {
        _invitationTokenGenerator = invitationTokenGenerator;
        _organizationMembershipRepository = organizationMembershipRepository;
        _organizationInvitationRepository = organizationInvitationRepository;
        _organizationRepository = organizationRepository;
        _emailSender = emailSender;
        _siteOptions = siteOptions;
    }


    public async Task CreateAndSendInvitationAsync(InviteToOrgDto request, Guid userId)
    {
        var membership = await _organizationMembershipRepository.GetMembershipAsync(userId, request.OrganizationId)
         ?? throw new BadRequestException(AuthenticationErrorCodes.MembershipNotFound, "membership not found");

        if (!membership.IsOwner)
        {
            throw new BadRequestException(InvitationsErrorCodes.NotPermittedToSendInvites, "Not Permitted To Send Invites");
        }

        var orgName = await _organizationRepository.GetOrgNameByIdAsync(request.OrganizationId)
         ?? throw new BadRequestException(AuthenticationErrorCodes.OrganizationNotFound, "Organization Not Found");


        var fixedEmail = StringHelper.TrimRequired(request.Email, true);
        var now = DateTime.UtcNow;



        var token = _invitationTokenGenerator.Generate();
        var hash = _invitationTokenGenerator.Hash(token);

        var invitation = new OrganizationInvitation
        {
            OrganizationId = request.OrganizationId,
            Email = fixedEmail,
            TokenHash = hash,
            InvitedByUserId = userId,
            ExpiresAtUtc = now.AddDays(7),
            LastSentAtUtc = now,
        };

        invitation = await _organizationInvitationRepository.AddAsync(invitation);


        try
        {
            var invitationUrl = new UriBuilder(_siteOptions.Url);
            var existingQuery = invitationUrl.Query.TrimStart('?');
            invitationUrl.Query = (existingQuery.Length > 0 ? existingQuery + "&" : "")
                + $"invitationId={invitation.Id:D}";

            await _emailSender.SendAsync(
                fixedEmail,
                $"You're invited to join {orgName} on Forgebase",
                "Hi,\n\n" +
                $"You've been invited to join {orgName} on Forgebase.\n\n" +
                "Open this link to accept your invitation. If you don't have an account, " +
                "you'll be able to register:\n" +
                $"{invitationUrl.Uri.AbsoluteUri}\n\n" +
                $"This invitation expires at {invitation.ExpiresAtUtc:yyyy-MM-dd HH:mm:ss} UTC.\n\n" +
                "The Forgebase team");
        }
        catch (Exception)
        {
            System.Diagnostics.Trace.TraceWarning("Invitation email could not be sent for user {0}.", fixedEmail);
            throw new BadRequestException(InvitationsErrorCodes.EmailFailed, "Invitation Failed To Send, Please Resend");
        }


    }

}
