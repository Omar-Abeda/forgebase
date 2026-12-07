public interface IOrrganizationInvitationService
{
Task CreateAndSendInvitationAsync(InviteToOrgDto request, Guid userId);
}