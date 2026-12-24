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

    public Guid? OrganizationId { get; set; }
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
public sealed class ForgetPasswordDto
{
    [Required, EmailAddress]
    public required string Email { get; set; }
    public Guid? RecoveryId { get; set; }
    [StringLength(6, MinimumLength = 6)]
    public string? Otp { get; set; }
    [MaxLength(20)]
    public string? Password { get; set; }
    [MaxLength(20)]
    public string? ConfirmPassword { get; set; }
}

public sealed class ResetPasswordDto
{
    [Required, MaxLength(128)]
    public required string CurrentPassword { get; set; }
    [Required, MaxLength(20)]
    public required string Password { get; set; }
    [Required, MaxLength(20)]
    public required string ConfirmPassword { get; set; }
}


public sealed record UserOrganizationDto(Guid Id, string Name, bool IsOwner);

public class MeDto
{
    public bool IsAdmin { get; set; }
    public IReadOnlyList<string> Permissions { get; set; } = Array.Empty<string>();
    public Guid Id { get; set; }
    public required string FirstName { get; set; }
    public required string LastName { get; set; }
    public required string Email { get; set; }
    public UserOrganizationDto? ActiveOrganization { get; set; }
}
