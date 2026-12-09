using Forgebase.Domain.Entities;
using Forgebase.Application.Common.Queries;
public interface IOrrganizationInvitationService
{
    Task<PageResult<MyOrganizationInvitation>> ListMineAsync(Guid userId, int page, int pageSize, CancellationToken cancellationToken = default);
    Task RespondAsync(Guid invitationId, Guid userId, string decision);
    Task<AcceptOrganizationInvitationResult> AcceptAsync(AcceptOrganizationInvitationDto request);
    Task<OrganizationInvitation> ValidateInvitationAsync(string email, string token);
    // Participates in the caller's transaction so invited account creation and membership are atomic.
    Task JoinOrganizationAsync(OrganizationInvitation invitation, User user);
    Task SendWelcomeAsync(User user, OrganizationInvitation invitation);
    Task<PageResult<OrganizationInvitationListItem>> ListAsync(Guid organizationId, Guid userId, int page, int pageSize, CancellationToken cancellationToken = default);
    Task CancelAsync(Guid invitationId, Guid userId);
    Task ReinviteAsync(Guid invitationId, Guid userId);
    Task CreateAndSendInvitationAsync(InviteToOrgDto request, Guid userId);
}