namespace Forgebase.Application.Common.Interfaces;

/// <summary>
/// Limits password guesses per email address. Keyed by the address, not the account, so a guess
/// for an unknown email is limited and answered exactly like one for a real account.
/// </summary>
public interface ILoginThrottle
{
    // Counts one sign-in attempt. Returns false, with the time left, once the limit is reached.
    bool TryAcquire(string email, out TimeSpan retryAfter);

    // Clears the count after a correct password.
    void Reset(string email);
}
