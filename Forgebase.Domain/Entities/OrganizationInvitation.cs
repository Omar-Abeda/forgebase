using Forgebase.Domain.Entities;

public class OrganizationInvitation : BaseEntity
{
    public Guid OrganizationId { get; set; }
    public required string Email { get; set; }
    public required string TokenHash { get; set; }

    public Guid InvitedByUserId { get; set; }

    public InvitationStatusEnum Status { get; set; }
        = InvitationStatusEnum.Pending;

    public DateTime ExpiresAtUtc { get; set; }
    public DateTime LastSentAtUtc { get; set; }
    public DateTime? RespondedAtUtc { get; set; }
    public Guid? AcceptedByUserId { get; set; }

}