using Forgebase.Domain.Entities;
using Forgebase.Application.Common.Queries;
using Forgebase.Application.Common.Configuration;
using Forgebase.Application.Common.Exceptions;
using Forgebase.Application.Common.Interfaces;
using Forgebase.Application.Common.Text;

public class OrganizationInvitationService : IOrrganizationInvitationService
{

    private readonly IUserRepository _userRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IInvitationTokenGenerator _invitationTokenGenerator;
    private readonly IOrganizationMembershipRepository _organizationMembershipRepository;
    private readonly IOrganizationInvitationRepository _organizationInvitationRepository;
    private readonly IEmailOutbox _emailOutbox;
    private readonly SiteOptions _siteOptions;
    private readonly InvitationOptions _invitationOptions;
    private readonly IOrganizationRepository _organizationRepository;

    public OrganizationInvitationService(IInvitationTokenGenerator invitationTokenGenerator,
    IOrganizationMembershipRepository organizationMembershipRepository,
    IOrganizationInvitationRepository organizationInvitationRepository,
    IOrganizationRepository organizationRepository,
    IEmailOutbox emailOutbox,
     SiteOptions siteOptions, InvitationOptions invitationOptions,
    IUserRepository userRepository, IUnitOfWork unitOfWork)
    {
        _userRepository = userRepository;
        _unitOfWork = unitOfWork;
        _invitationTokenGenerator = invitationTokenGenerator;
        _organizationMembershipRepository = organizationMembershipRepository;
        _organizationInvitationRepository = organizationInvitationRepository;
        _organizationRepository = organizationRepository;
        _emailOutbox = emailOutbox;
        _siteOptions = siteOptions;
        _invitationOptions = invitationOptions;
    }


    private async Task<User> GetRecipientAsync(Guid userId)
    {
        var user = await _userRepository.GetByIdAsync(userId);
        if (user is null || user.IsDeleted)
            throw new BadRequestException(AuthenticationErrorCodes.UserNotFound, "User not found");
        if (!user.IsVerified)
            throw new BadRequestException(AuthenticationErrorCodes.UserNotVerified, "Verify your email before responding to invitations");
        return user;
    }

    public async Task<PageResult<MyOrganizationInvitation>> ListMineAsync(
        Guid userId, int page, int pageSize, CancellationToken cancellationToken = default)
    {
        var user = await GetRecipientAsync(userId);
        return await _organizationInvitationRepository.ListForEmailAsync(user.Email, page, pageSize, cancellationToken);
    }

    public async Task RespondAsync(Guid invitationId, Guid userId, string decision)
    {
        if (decision != "accept" && decision != "decline")
            throw new BadRequestException(InvitationsErrorCodes.InvitationNotPending, "Choose accept or decline");
        var user = await GetRecipientAsync(userId);
        var invitation = await _organizationInvitationRepository.GetByIdAsync(invitationId);
        if (invitation is null || invitation.IsDeleted ||
            !string.Equals(invitation.Email, user.Email, StringComparison.OrdinalIgnoreCase))
            throw new BadRequestException(InvitationsErrorCodes.InvitationNotFound, "Invitation not found");
        EnsurePending(invitation, DateTime.UtcNow);
        var organization = await GetOrganizationAsync(invitation);
        var owners = await _organizationInvitationRepository.GetOwnerEmailsAsync(organization.Id);
        await _unitOfWork.BeginTransactionAsync();
        try
        {
            if (decision == "accept")
                await JoinOrganizationAsync(invitation, user);
            else if (!await _organizationInvitationRepository.TryDeclineAsync(invitation.Id, user.Email, DateTime.UtcNow))
                throw new BadRequestException(InvitationsErrorCodes.InvitationNotPending, "Invitation is no longer available");

            // Queued with the decision, so owners hear about exactly the decisions that were saved.
            var outcome = decision == "accept" ? "accepted" : "declined";
            foreach (var email in owners)
                _emailOutbox.Enqueue(email, $"Invitation {outcome} — {organization.Name}",
                    $"{user.FirstName} {user.LastName} ({user.Email}) has {outcome} the invitation to join {organization.Name}.");
            await _unitOfWork.CommitAsync();
        }
        catch
        {
            await _unitOfWork.RollbackAsync();
            throw;
        }
    }

    public async Task<PageResult<OrganizationInvitationListItem>> ListAsync(
        Guid organizationId, Guid userId, int page, int pageSize, CancellationToken cancellationToken = default)
    {
        await EnsureInvitationAccessAsync(organizationId, userId);
        return await _organizationInvitationRepository.ListAsync(organizationId, page, pageSize, cancellationToken);
    }

    public async Task CreateAndSendInvitationAsync(InviteToOrgDto request, Guid userId)
    {
        await EnsureInvitationAccessAsync(request.OrganizationId, userId);

        var orgName = await _organizationRepository.GetOrgNameByIdAsync(request.OrganizationId)
         ?? throw new BadRequestException(AuthenticationErrorCodes.OrganizationNotFound, "Organization Not Found");


        var fixedEmail = StringHelper.TrimRequired(request.Email, true);
        var now = DateTime.UtcNow;

        // The emailed token is issued when the email is sent; this one is never shared.
        var hash = _invitationTokenGenerator.Hash(_invitationTokenGenerator.Generate());

        var invitation = new OrganizationInvitation
        {
            OrganizationId = request.OrganizationId,
            Email = fixedEmail,
            TokenHash = hash,
            InvitedByUserId = userId,
            ExpiresAtUtc = now.AddDays(_invitationOptions.LifetimeDays),
            LastSentAtUtc = now,
        };

        await _unitOfWork.BeginTransactionAsync();
        try
        {
            invitation = await _organizationInvitationRepository.AddAsync(invitation);
            await _emailOutbox.EnqueueOrganizationInvitationAsync(invitation.Id);
            await _unitOfWork.CommitAsync();
        }
        catch
        {
            await _unitOfWork.RollbackAsync();
            throw;
        }
    }

    public async Task ReinviteAsync(Guid invitationId, Guid userId)
    {
        var invitation = await _organizationInvitationRepository.GetByIdAsync(invitationId);
        if (invitation is null || invitation.IsDeleted)
            throw new BadRequestException(InvitationsErrorCodes.InvitationNotFound, "Invitation not found");

        await EnsureInvitationAccessAsync(invitation.OrganizationId, userId);
        var now = DateTime.UtcNow;
        EnsurePending(invitation, now);

        _ = await _organizationRepository.GetOrgNameByIdAsync(invitation.OrganizationId)
            ?? throw new BadRequestException(AuthenticationErrorCodes.OrganizationNotFound, "Organization Not Found");

        // The previous link stops working now; the new one is issued when the email is sent.
        invitation.TokenHash = _invitationTokenGenerator.Hash(_invitationTokenGenerator.Generate());
        invitation.ExpiresAtUtc = now.AddDays(_invitationOptions.LifetimeDays);
        invitation.LastSentAtUtc = now;
        invitation.UpdatedAt = now;
        await _unitOfWork.BeginTransactionAsync();
        try
        {
            await _organizationInvitationRepository.UpdateAsync(invitation);
            await _emailOutbox.EnqueueOrganizationInvitationAsync(invitation.Id);
            await _unitOfWork.CommitAsync();
        }
        catch
        {
            await _unitOfWork.RollbackAsync();
            throw;
        }
    }

    public async Task CancelAsync(Guid invitationId, Guid userId)
    {
        var invitation = await _organizationInvitationRepository.GetByIdAsync(invitationId);
        if (invitation is null || invitation.IsDeleted)
            throw new BadRequestException(InvitationsErrorCodes.InvitationNotFound, "Invitation not found");

        await EnsureInvitationAccessAsync(invitation.OrganizationId, userId);
        var now = DateTime.UtcNow;
        EnsurePending(invitation, now);

        invitation.Status = InvitationStatusEnum.Revoked;
        invitation.UpdatedAt = now;
        await _organizationInvitationRepository.UpdateAsync(invitation);
    }

    private async Task EnsureInvitationAccessAsync(Guid organizationId, Guid userId)
    {
        var membership = await _organizationMembershipRepository.GetMembershipAsync(userId, organizationId)
            ?? throw new BadRequestException(AuthenticationErrorCodes.MembershipNotFound, "membership not found");

        if (membership.IsDeleted || membership.Status != OrganizationMembershipStatusEnum.Active)
            throw new BadRequestException(InvitationsErrorCodes.NotPermittedToSendInvites, "Invitation access is required");
        var permissions = await _organizationMembershipRepository.GetEffectivePermissionsAsync(userId, organizationId);
        if (!await _organizationMembershipRepository.IsAdminAsync(userId, organizationId) && !permissions.Contains(PermissionNames.InvitationsManage))
            throw new BadRequestException(InvitationsErrorCodes.NotPermittedToSendInvites, "Invitation access is required");
    }

    private static void EnsurePending(OrganizationInvitation invitation, DateTime now)
    {
        if (invitation.Status == InvitationStatusEnum.Expired ||
            (invitation.Status == InvitationStatusEnum.Pending && invitation.ExpiresAtUtc <= now))
            throw new BadRequestException(InvitationsErrorCodes.InvitationExpired, "Invitation has expired. Please create a new invitation");

        if (invitation.Status != InvitationStatusEnum.Pending)
            throw new BadRequestException(InvitationsErrorCodes.InvitationNotPending, "Only pending invitations can be managed");
    }

    public async Task<EmailContent?> IssueInvitationEmailAsync(Guid invitationId, CancellationToken cancellationToken = default)
    {
        var invitation = await _organizationInvitationRepository.GetByIdAsync(invitationId);
        if (invitation is null) return null;
        var orgName = await _organizationRepository.GetOrgNameByIdAsync(invitation.OrganizationId);
        if (orgName is null) return null;

        // Saved before the email leaves: a link is only ever sent for a token that works. Retries issue
        // a new token, so only the most recent email's link is valid.
        var token = _invitationTokenGenerator.Generate();
        if (!await _organizationInvitationRepository.TryIssueTokenAsync(invitation.Id,
                _invitationTokenGenerator.Hash(token), DateTime.UtcNow, cancellationToken))
            return null; // Accepted, declined, cancelled or expired: no email needed.

        var invitationUrl = new UriBuilder(_siteOptions.Url);
        var existingQuery = invitationUrl.Query.TrimStart('?');
        invitationUrl.Query = (existingQuery.Length > 0 ? existingQuery + "&" : "")
            + $"invitationId={invitation.Id:D}&email={Uri.EscapeDataString(invitation.Email)}&token={Uri.EscapeDataString(token)}";

        return new EmailContent(
            invitation.Email,
            $"You're invited to join {orgName} on Forgebase",
            "Hi,\n\n" +
            $"You've been invited to join {orgName} on Forgebase.\n\n" +
            "Open this link to accept your invitation. If you don't have an account, " +
            "you'll be able to register:\n" +
            $"{invitationUrl.Uri.AbsoluteUri}\n\n" +
            $"This invitation expires at {invitation.ExpiresAtUtc:yyyy-MM-dd HH:mm:ss} UTC.\n\n" +
            "The Forgebase team");
    }

    public async Task<AcceptOrganizationInvitationResult> AcceptAsync(AcceptOrganizationInvitationDto request)
    {
        var invitation = await ValidateInvitationAsync(request.Email, request.Token);
        var user = await _userRepository.GetUserByEmailAsync(invitation.Email.ToLowerInvariant());
        if (user is null)
            return new(false, request.Token);

        await _unitOfWork.BeginTransactionAsync();
        try
        {
            await JoinOrganizationAsync(invitation, user);
            await _unitOfWork.CommitAsync();
        }
        catch
        {
            await _unitOfWork.RollbackAsync();
            throw;
        }

        return new(true, null);
    }

    public async Task<OrganizationInvitation> ValidateInvitationAsync(string email, string token)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 256)
            throw InvalidToken();

        var invitation = await _organizationInvitationRepository.GetByTokenHashAsync(_invitationTokenGenerator.Hash(token));
        if (invitation is null || !string.Equals(invitation.Email,
                StringHelper.TrimRequired(email, true), StringComparison.OrdinalIgnoreCase))
            throw InvalidToken();

        if (invitation.Status == InvitationStatusEnum.Expired ||
            (invitation.Status == InvitationStatusEnum.Pending && invitation.ExpiresAtUtc <= DateTime.UtcNow))
            throw new BadRequestException(InvitationsErrorCodes.InvitationExpired, "Invitation has expired");

        if (invitation.Status != InvitationStatusEnum.Pending)
            throw new BadRequestException(InvitationsErrorCodes.InvitationNotPending, "Invitation is no longer pending");

        await GetOrganizationAsync(invitation);
        return invitation;
    }

    private async Task<Organization> GetOrganizationAsync(OrganizationInvitation invitation)
    {
        var organization = await _organizationRepository.GetByIdAsync(invitation.OrganizationId);
        if (organization is null || organization.IsDeleted)
            throw new BadRequestException(AuthenticationErrorCodes.OrganizationNotFound, "Organization not found");
        return organization;
    }

    public async Task JoinOrganizationAsync(OrganizationInvitation invitation, User user)
    {
        // Claim the invitation atomically, inside the same transaction as the membership.
        if (!await _organizationInvitationRepository.TryAcceptAsync(invitation.Id, invitation.TokenHash, user.Id, DateTime.UtcNow))
            throw new BadRequestException(InvitationsErrorCodes.InvitationNotPending, "Invitation is no longer available");

        var membership = await _organizationMembershipRepository.GetMembershipAsync(user.Id, invitation.OrganizationId);
        if (membership is null)
        {
            await _organizationMembershipRepository.AddAsync(new OrganizationMembership
            {
                OrganizationId = invitation.OrganizationId,
                OrgUserId = user.Id,
                IsOwner = false,
                Status = OrganizationMembershipStatusEnum.Active
            });
        }
        else if (!membership.IsDeleted && membership.Status == OrganizationMembershipStatusEnum.Removed)
        {
            if (membership.SuspendedAt is null || invitation.CreatedAt <= membership.SuspendedAt)
                throw new BadRequestException(InvitationsErrorCodes.MembershipUnavailable,
                    "A new invitation issued after removal is required.");
            membership.Status = OrganizationMembershipStatusEnum.Active;
            membership.SuspendedAt = null;
            membership.UpdatedAt = DateTime.UtcNow;
            await _organizationMembershipRepository.UpdateAsync(membership);
        }
        else if (membership.IsDeleted || membership.Status != OrganizationMembershipStatusEnum.Active)
        {
            throw new BadRequestException(InvitationsErrorCodes.MembershipUnavailable,
                "An inactive membership already exists. Contact the organization owner");
        }
        var organization = await GetOrganizationAsync(invitation);
        _emailOutbox.Enqueue(user.Email, $"Welcome to {organization.Name} on Forgebase",
            $"Hi {user.FirstName},\n\nWelcome to {organization.Name}! You can now log in to Forgebase to access your organization.\n\nThe Forgebase team");
    }

    private static BadRequestException InvalidToken() =>
        new(InvitationsErrorCodes.InvalidToken, "Invalid invitation token or email");
}
