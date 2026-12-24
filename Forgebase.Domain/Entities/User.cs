// ReSharper disable PropertyCanBeMadeInitOnly.Global
namespace Forgebase.Domain.Entities;

public class User : BaseEntity
{
    public string Email { get; private set; }

    public string PasswordHash { get; private set; }

    public bool IsVerified { get; private set; } = false;

    public string FirstName { get; set; }

    public string LastName { get; set; }

    public ICollection<UserRole> UserRoles { get; set; } = new List<UserRole>();
    public ICollection<UserPermission> UserPermissions { get; set; } = new List<UserPermission>();

    public ICollection<OrganizationMembership> OrganizationMemberships { get; set; }
        = new List<OrganizationMembership>();

    public ICollection<TeamMembership> TeamMemberships { get; set; }
        = new List<TeamMembership>();

    public User(string email, string passwordHash, bool isVerified, string firstName, string lastName)
    {
        Email = email;
        PasswordHash = passwordHash;
        IsVerified = isVerified;
        FirstName = firstName;
        LastName = lastName;
    }

    //Auth===========================================================================================

    public void VerifyAccount()
    {
        IsVerified = true;
    }

    public void ChangePassword(string passwordHash)
    {
        PasswordHash = passwordHash;
    }


    //Email===========================================================================================
    public void ChangeEmail(string newEmail)
    {
        var email = ValidateEmail(newEmail);

        if (Email == email)
            return;

        Email = email;
    }

    private static string ValidateEmail(string email)
    {
        if (string.IsNullOrWhiteSpace(email))
            throw new ArgumentException("Email cannot be empty.");

        return email.Trim();
    }

}



