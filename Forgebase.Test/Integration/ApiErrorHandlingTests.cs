using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Forgebase.Application.Common.Exceptions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Forgebase.Test.Integration;

[ApiController]
[AllowAnonymous]
[Route("test/errors")]
public class ErrorProbeController : ControllerBase
{
    [HttpGet("unexpected")]
    public IActionResult Unexpected() => throw new InvalidOperationException("Connection string Password=hunter2 leaked");
    [HttpGet("forbidden")]
    public IActionResult Forbidden() => throw new ForbiddenException();
    [HttpGet("not-found")]
    public IActionResult Missing() => throw new NotFoundException("ThingNotFound", "That thing does not exist.");
    [HttpGet("concurrent")]
    public IActionResult Concurrent() => throw new DbUpdateConcurrencyException("Row version changed");
}

// Every error response has the same body, whatever produced it: { code, message, traceId }.
public class ApiErrorHandlingTests
{
    [Fact]
    public async Task UnexpectedErrors_Return500WithTraceIdAndNoInternalDetails()
    {
        await using var f = new AuthApiFixture();
        await f.Initialize();
        var response = await f.Client.GetAsync("/test/errors/unexpected");
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        var text = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("hunter2", text);
        Assert.DoesNotContain("InvalidOperationException", text);
        var body = await Body(response, "InternalError");
        Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("traceId").GetString()));
    }

    [Theory]
    [InlineData("forbidden", HttpStatusCode.Forbidden, "Forbidden")]
    [InlineData("not-found", HttpStatusCode.NotFound, "ThingNotFound")]
    [InlineData("concurrent", HttpStatusCode.Conflict, "ConcurrentUpdate")]
    public async Task ApplicationExceptions_MapToTheirStatusAndCode(string probe, HttpStatusCode status, string code)
    {
        await using var f = new AuthApiFixture();
        await f.Initialize();
        var response = await f.Client.GetAsync($"/test/errors/{probe}");
        Assert.Equal(status, response.StatusCode);
        await Body(response, code);
    }

    [Fact]
    public async Task BodylessFailures_GetTheStandardBody()
    {
        await using var f = new AuthApiFixture();
        await f.Initialize();
        // Anonymous callers get 401 for unknown addresses too, so they can't map the API.
        var anonymous = await f.Client.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        await Body(anonymous, "Unauthorized");
        await Body(await f.Client.GetAsync("/api/does-not-exist"), "Unauthorized");

        var token = await f.Authenticate(f.A.Id, f.Main);
        var unknown = await f.Get("/api/does-not-exist", token);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        await Body(unknown, "NotFound");

        // Guard rejections are bodyless ForbidResults.
        await f.Db(async db =>
        {
            db.UserRoles.RemoveRange(db.UserRoles.Where(r => r.UserId == f.Main.Id));
            await db.SaveChangesAsync();
        });
        var forbidden = await f.Get($"/api/organizations/{f.A.Id}/members", token);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        await Body(forbidden, "Forbidden");
    }

    [Fact]
    public async Task ValidationFailures_ListEachFieldWithoutInternalTypeNames()
    {
        await using var f = new AuthApiFixture();
        await f.Initialize();
        var invalid = await f.Client.PostAsJsonAsync("/api/auth/login", new { email = "not-an-email", password = "x" });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        var body = await Body(invalid, "ValidationFailed");
        Assert.True(body.GetProperty("errors").TryGetProperty("Email", out _));
        Assert.Contains("e-mail", body.GetProperty("message").GetString());

        var malformed = await f.Client.PostAsync("/api/auth/login",
            new StringContent("{\"email\": 5}", System.Text.Encoding.UTF8, "application/json"));
        var text = await malformed.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.BadRequest, malformed.StatusCode);
        Assert.DoesNotContain("Forgebase.", text);
        await Body(malformed, "ValidationFailed");
    }

    [Fact]
    public async Task PasswordChange_IsRateLimitedPerAccount_SoATokenCannotBeUsedToGuessThePassword()
    {
        await using var f = new AuthApiFixture();
        await f.Initialize();
        var token = await f.Authenticate(f.A.Id, f.Main);
        for (var attempt = 0; attempt < 5; attempt++)
            await Body(await ChangePassword(f, token, "wrong-password"), AuthenticationErrorCodes.CurrentPasswordIncorrect);

        var limited = await ChangePassword(f, token, AuthApiFixture.Password);
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.NotNull(limited.Headers.RetryAfter);
        await Body(limited, "TooManyRequests");
        await f.Db(async db => Assert.True(BCrypt.Net.BCrypt.Verify(AuthApiFixture.Password,
            (await db.Users.SingleAsync(u => u.Id == f.Main.Id)).PasswordHash)));

        // Another account has its own allowance.
        var other = await f.Authenticate(f.Unrelated.Id, f.Other);
        await Body(await ChangePassword(f, other, "wrong-password"), AuthenticationErrorCodes.CurrentPasswordIncorrect);
    }

    private static Task<HttpResponseMessage> ChangePassword(AuthApiFixture f, string token, string currentPassword)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/reset-password")
        {
            Content = JsonContent.Create(new { currentPassword, password = "New-password12!", confirmPassword = "New-password12!" })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return f.Client.SendAsync(request);
    }

    private static async Task<JsonElement> Body(HttpResponseMessage response, string code)
    {
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(code, body.GetProperty("code").GetString());
        Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("message").GetString()));
        Assert.True(body.TryGetProperty("traceId", out _));
        return body;
    }
}
