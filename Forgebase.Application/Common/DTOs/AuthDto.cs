using System.ComponentModel.DataAnnotations;

public class RegisterUserDto
{
    [MaxLength(50)]
    [Required]
    public required string FirstName {get; set;}

    [MaxLength(50)]
    [Required]
    public required string LastName {get; set;}

    [EmailAddress]
    [Required]
    public required string Email {get; set;}

    [MaxLength(20)]
    [Required]
    public required string Password {get; set;}

    [MaxLength(20)]
    [Required]
    public required string ConfirmPassword {get; set;}

}


public class RegisterOrganizationDto
{
    [Required]
    public Guid InvitationId {get; set;}
    
    [Required]
    [MaxLength(50)]
    public required string OrganizationName {get; set;}

    [MaxLength(500)]
    public string? Description {get; set;}
}