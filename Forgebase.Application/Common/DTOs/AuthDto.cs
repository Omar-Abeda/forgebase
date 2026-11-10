using System.ComponentModel.DataAnnotations;

public class RegisterUserDto
{
    [MaxLength(50)]
    [Required]
    public required string FirstName { get; set; }

    [MaxLength(50)]
    [Required]
    public required string LastName { get; set; }

    [EmailAddress]
    [Required]
    public required string Email { get; set; }

    [MaxLength(20)]
    [Required]
    public required string Password { get; set; }

    [MaxLength(20)]
    [Required]
    public required string ConfirmPassword { get; set; }

}


public class RegisterOrganizationDto
{
    [Required]
    public Guid InvitationId { get; set; }

    [Required]
    [MaxLength(50)]
    public required string OrganizationName { get; set; }

    [MaxLength(500)]
    public string? Description { get; set; }
}


public class LoginDto
{
    [EmailAddress]
    [Required]
    public required string Email { get; set; }


    [MaxLength(20)]
    [Required]
    public required string Password { get; set; }

    [MaxLength(6)]
    public string? Otp { get; set; }
}



public sealed class RefreshTokenDto
{
    public string RefreshToken { get; set; } = "";
}

public sealed record TokenResponse(
    string AccessToken,
    DateTime AccessTokenExpiresAtUtc,
    string RefreshToken);


public sealed record OtpFailure(string Code, string Message);