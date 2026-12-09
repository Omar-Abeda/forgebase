using System.ComponentModel.DataAnnotations;

public sealed class AcceptOrganizationInvitationDto
{
    [Required, EmailAddress]
    public required string Email { get; set; }

    [Required, MaxLength(256)]
    public required string Token { get; set; }
}

public sealed record AcceptOrganizationInvitationResult(bool Completed, string? TemporaryToken);
