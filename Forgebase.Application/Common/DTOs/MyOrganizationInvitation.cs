using System.ComponentModel.DataAnnotations;

public record MyOrganizationInvitation(Guid Id, Guid OrganizationId, string OrganizationName,
    string Status, DateTime CreatedAtUtc, DateTime ExpiresAtUtc, DateTime? RespondedAtUtc);

public class RespondToInvitationDto
{
    [Required]
    [RegularExpression("^(accept|decline)$")]
    public required string Decision { get; init; }
}
