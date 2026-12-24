using Forgebase.Domain.Entities;
using Forgebase.Application.Common.Queries;
public interface IOrrganizationInvitationService
{
    Task<PageResult<MyOrganizationInvitation>> ListMineAsync(Guid userId, int page, int pageSize, CancellationToken cancellationToken = default);
    Task RespondAsync(Guid invitationId, Guid userId, string decision);
    Task<AcceptOrganizationInvitationResult> AcceptAsync(AcceptOrganizationInvitationDto request);
    Task<OrganizationInvitation> ValidateInvitationAsync(string email, string token);
    // Participates in the caller's transaction so invited account creation, membership and the
    // welcome email are atomic.
    Task JoinOrganizationAsync(OrganizationInvitation invitation, User user);
    // Called by the email outbox when an invitation email is due: issues a fresh token and returns the
    // email to send, or null when the invitation no longer needs one.
    Task<Forgebase.Application.Common.Interfaces.EmailContent?> IssueInvitationEmailAsync(Guid invitationId, CancellationToken cancellationToken = default);
    Task<PageResult<OrganizationInvitationListItem>> ListAsync(Guid organizationId, Guid userId, int page, int pageSize, CancellationToken cancellationToken = default);
    Task CancelAsync(Guid invitationId, Guid userId);
    Task ReinviteAsync(Guid invitationId, Guid userId);
    Task CreateAndSendInvitationAsync(InviteToOrgDto request, Guid userId);
}