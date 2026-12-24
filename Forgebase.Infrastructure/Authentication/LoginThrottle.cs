using Forgebase.Application.Common.Interfaces;
using Microsoft.Extensions.Caching.Memory;

/// <summary>
/// Allows <see cref="MaxAttempts"/> sign-in attempts per email address in a <see cref="Window"/>.
/// Each attempt is counted before the password is checked, so parallel guesses can't overshoot the
/// limit, and a correct password clears the count. State is per API instance and in memory.
/// </summary>
public sealed class LoginThrottle : ILoginThrottle, IDisposable
{
    public const int MaxAttempts = 5;
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(15);

    // Bounded, so a flood of made-up addresses can't grow it without limit.
    private readonly MemoryCache _attempts = new(new MemoryCacheOptions { SizeLimit = 100_000 });
    private readonly TimeProvider _time;

    public LoginThrottle(TimeProvider time)
    {
        _time = time;
    }

    public bool TryAcquire(string email, out TimeSpan retryAfter)
    {
        var now = _time.GetUtcNow();
        var entry = _attempts.GetOrCreate(Key(email), item =>
        {
            item.Size = 1;
            item.AbsoluteExpirationRelativeToNow = Window;
            return new Attempts { WindowEndsAt = now + Window };
        })!;
        lock (entry)
        {
            if (entry.WindowEndsAt <= now)
            {
                entry.Count = 0;
                entry.WindowEndsAt = now + Window;
            }
            if (entry.Count >= MaxAttempts)
            {
                retryAfter = entry.WindowEndsAt - now;
                return false;
            }
            entry.Count++;
            retryAfter = TimeSpan.Zero;
            return true;
        }
    }

    public void Reset(string email) => _attempts.Remove(Key(email));

    public void Dispose() => _attempts.Dispose();

    private static string Key(string email) => email.Trim().ToLowerInvariant();

    private sealed class Attempts
    {
        public int Count;
        public DateTimeOffset WindowEndsAt;
    }
}
