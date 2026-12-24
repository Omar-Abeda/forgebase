using Forgebase.API.ErrorHandling;
using Forgebase.API.RateLimiting;
using Forgebase.Infrastructure;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);
builder.Configuration
    .AddJsonFile("appsettings.Smtp.Local.json", optional: true, reloadOnChange: true)
    .AddEnvironmentVariables()
    .AddCommandLine(args);

// --- Register services (the DI container) ---
//builder.Services.AddApplication();                          // from Application layer
builder.Services.AddInfrastructure(builder.Configuration); // from Infrastructure layer (DbContext, repos)

builder.Services.AddOpenApi(); // native OpenAPI doc generation (.NET 10)

builder.Services.AddControllers()
    .AddJsonOptions(options =>
        options.JsonSerializerOptions.Converters.Add(
            new System.Text.Json.Serialization.JsonStringEnumConverter()));
builder.Services.AddApiErrorHandling();
builder.Services.AddApiRateLimiting();

var jwtOptions = builder.Configuration
.GetSection("Jwt")
.Get<JwtOptions>()
?? throw new InvalidOperationException(
"JWT configuration is missing.");

if (string.IsNullOrWhiteSpace(jwtOptions.Issuer) ||
    string.IsNullOrWhiteSpace(jwtOptions.Audience) ||
    string.IsNullOrWhiteSpace(jwtOptions.SigningKeyBase64))
{
    throw new InvalidOperationException(
        "JWT issuer, audience, and signing key are required.");
}

var signingKeyBytes = Convert.FromBase64String(
    jwtOptions.SigningKeyBase64);

if (signingKeyBytes.Length < 32)
{
    throw new InvalidOperationException(
        "JWT signing key must contain at least 32 bytes.");
}

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.MapInboundClaims = false;

        options.EventsType = typeof(SessionJwtBearerEvents);

        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwtOptions.Issuer,

            ValidateAudience = true,
            ValidAudience = jwtOptions.Audience,

            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(signingKeyBytes),

            RequireSignedTokens = true,
            ValidAlgorithms = new[] { SecurityAlgorithms.HmacSha256 },

            ValidateLifetime = true,
            RequireExpirationTime = true,
            ClockSkew = TimeSpan.Zero,

            NameClaimType = "sub"
        };
    });

builder.Services.AddAuthorization(options =>
{
    options.FallbackPolicy = new AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .Build();
});


builder.Services
    .AddOptions<JwtOptions>()
    .BindConfiguration("Jwt")
    .Validate(
        options => options.AccessTokenMinutes > 0,
        "Access token lifetime must be positive.")
    .ValidateOnStart();

builder.Services.AddScoped<ITokenService, TokenService>();
builder.Services.AddScoped<ISessionValidator, SessionValidator>();
builder.Services.AddScoped<SessionJwtBearerEvents>();

builder.Services.AddHostedService<Forgebase.Infrastructure.BackgroundJobs.InvitationExpirationJob>();

var app = builder.Build();

app.UseApiErrorHandling();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi().AllowAnonymous();
}

app.UseHttpsRedirection();

app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapControllers();

app.Run();