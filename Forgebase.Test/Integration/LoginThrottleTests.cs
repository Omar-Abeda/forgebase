using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace Forgebase.Test.Integration;

public class LoginThrottleTests
{
    [Fact]
    public async Task FailedSignIns_AreLimitedPerEmail_EvenForUnknownAddresses()
    {
        await using var f = new AuthApiFixture();
        await f.Initialize();

        for (var i = 0; i < LoginThrottle.MaxAttempts; i++)
            Assert.Equal("1008", await Code(await Login(f, f.Main.Email, "Wrong-password1!")));

        // Once the limit is reached even the right password is refused until the window ends.
        var limited = await Login(f, f.Main.Email.ToUpperInvariant(), AuthApiFixture.Password);
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.Equal("1018", await Code(limited));
        Assert.InRange(int.Parse(limited.Headers.GetValues("Retry-After").Single()), 1, 15 * 60);

        // An address with no account is limited the same way, so the limit reveals nothing.
        for (var i = 0; i < LoginThrottle.MaxAttempts; i++)
            Assert.Equal("1008", await Code(await Login(f, "nobody@example.test", "Wrong-password1!")));
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Login(f, "nobody@example.test", "Wrong-password1!")).StatusCode);

        // Other accounts are unaffected.
        Assert.Equal(HttpStatusCode.OK, (await Login(f, f.Other.Email, AuthApiFixture.Password)).StatusCode);
    }

    [Fact]
    public void ACorrectPasswordClearsTheCount_AndTheLimitEndsWithTheWindow()
    {
        var time = new ManualTime();
        using var throttle = new LoginThrottle(time);
        for (var i = 0; i < LoginThrottle.MaxAttempts - 1; i++) Assert.True(throttle.TryAcquire("a@example.test", out _));
        throttle.Reset("A@example.test");
        for (var i = 0; i < LoginThrottle.MaxAttempts; i++) Assert.True(throttle.TryAcquire("a@example.test", out _));

        Assert.False(throttle.TryAcquire("a@example.test", out var retryAfter));
        Assert.Equal(LoginThrottle.Window, retryAfter);
        time.Now += LoginThrottle.Window - TimeSpan.FromSeconds(1);
        Assert.False(throttle.TryAcquire("a@example.test", out retryAfter));
        Assert.Equal(TimeSpan.FromSeconds(1), retryAfter);
        time.Now += TimeSpan.FromSeconds(1);
        Assert.True(throttle.TryAcquire("a@example.test", out _));
    }

    private static Task<HttpResponseMessage> Login(AuthApiFixture f, string email, string password) =>
        f.Client.PostAsJsonAsync("/api/auth/login", new { email, password });

    private static async Task<string?> Code(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString();

    private sealed class ManualTime : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
