// ReSharper disable PropertyCanBeMadeInitOnly.Global
namespace Forgebase.Domain.Entities;

public class User: BaseEntity
{
    public string Email { get; private set; }
    
    public string PasswordHash { get; private set; }

    public bool IsVerified { get; private set; } = false;
    
    public required string FirstName { get; set; }
    
    public required string LastName { get; set; }
    
    public Guid? OrganizationId { get; private set; }

    public Organization? Organization { get; set; }
    
    
    public Organization? OwnedOrganization { get; set; }
    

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



 