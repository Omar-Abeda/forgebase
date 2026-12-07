using System.ComponentModel.DataAnnotations;

public class InviteToOrgDto
{
    [EmailAddress]
    [Required]
    public required string Email {get; set;}

    public Guid OrganizationId {get; set;}
}