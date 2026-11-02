using System.Text.RegularExpressions;

public static class PasswordValidator
{
    private static readonly Regex PasswordRegex =
    new(@"^(?=.*[a-z])(?=.*[0-9])(?=.*[^a-zA-Z0-9]).{12,}$");

    public static bool IsValid(string password)
    {
        if(string.IsNullOrWhiteSpace(password))
            return false;
        
        return PasswordRegex.IsMatch(password);
    }
}