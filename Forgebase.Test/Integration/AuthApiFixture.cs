using System.Collections.Concurrent;
using System.Data;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Forgebase.API.Controllers;
using Forgebase.Application.Common.Interfaces;
using Forgebase.Domain.Entities;
using Forgebase.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace Forgebase.Test.Integration;

// A fresh host and relational database per test keep sessions and single-use OTPs isolated.
// By default the database is SQLite; pass a PostgreSQL connection string (see PostgresDatabase)
// to run the same API against the real migrations, isolation levels and constraints.
internal sealed class AuthApiFixture : WebApplicationFactory<AuthController>
{
    private readonly string database = Path.Combine(Path.GetTempPath(), $"forgebase-auth-{Guid.NewGuid():N}.db");
    private readonly string? postgres;

    internal AuthApiFixture(string? postgresConnectionString = null)
    {
        postgres = postgresConnectionString;
    }

    internal const string Password = "Test-password123!";
    internal User Main { get; } = new("main@example.test", BCrypt.Net.BCrypt.HashPassword(Password), true, "Main", "User");
    internal User Other { get; } = new("other@example.test", BCrypt.Net.BCrypt.HashPassword(Password), true, "Other", "User");
    internal Organization A { get; } = new() { Name = "Org A" };
    internal Organization B { get; } = new() { Name = "Org B" };
    internal Organization Suspended { get; } = new() { Name = "Suspended private org" };
    internal Organization Unrelated { get; } = new() { Name = "Other user's private org" };
    private readonly Mailbox mailbox = new();
    internal HttpClient Client { get; private set; } = null!;

    protected override IHost CreateHost(IHostBuilder builder)
    {
        // Host configuration is forwarded as startup arguments before Program reads JWT settings.
        builder.ConfigureHostConfiguration(config => config.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Invitation:LifetimeDays"] = "7",
            ["Jwt:Issuer"] = "integration-tests", ["Jwt:Audience"] = "integration-tests",
            ["Jwt:SigningKeyBase64"] = Convert.ToBase64String(new byte[32]), ["Jwt:AccessTokenMinutes"] = "30"
        }));
        return base.CreateHost(builder);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        // These tests exercise the real OTP login flow, whatever a developer's local appsettings.json says.
        builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Otp:RequireForLogin"] = "true"
        }));
        builder.ConfigureServices(services =>
        {
            services.AddControllers().AddApplicationPart(typeof(GuardProbeController).Assembly);
            // These API tests create their database after host startup. Seeder startup is tested separately.
            var seedJob = services.Single(d => d.ServiceType == typeof(IHostedService)
                && d.ImplementationType == typeof(Forgebase.Infrastructure.Persistence.Seeding.AccessControlSeedJob));
            services.Remove(seedJob);
            // Tests deliver queued emails explicitly (EmailBody) instead of waiting for the job's timer.
            services.Remove(services.Single(d => d.ServiceType == typeof(IHostedService)
                && d.ImplementationType == typeof(Forgebase.Infrastructure.BackgroundJobs.EmailOutboxJob)));
            services.RemoveAll<ForgebaseDbContext>();
            services.RemoveAll<DbContextOptions<ForgebaseDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<ForgebaseDbContext>>();
            services.RemoveAll<IEmailSender>();
            services.AddSingleton<IEmailSender>(mailbox);
            if (postgres is not null)
            {
                services.AddDbContext<ForgebaseDbContext>(o => o.UseNpgsql(postgres));
                return;
            }
            services.AddDbContext<ForgebaseDbContext>(o => o.UseSqlite($"Data Source={database}"));
            // SQLite supports Serializable, not PostgreSQL's default ReadCommitted.
            // Delegate everything else to the real unit of work, including commit/rollback.
            services.AddScoped<EfUnitOfWork>();
            services.AddScoped<IUnitOfWork, SqliteUnitOfWork>();
        });
    }

    internal async Task Initialize(int activeMemberships = 2)
    {
        Client = CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        await Db(async db =>
        {
            if (postgres is null) await db.Database.EnsureCreatedAsync();
            else await db.Database.MigrateAsync();
            db.AddRange(Main, Other, A, B, Suspended, Unrelated);
            if (activeMemberships > 0) db.Add(Membership(Main, A, true));
            if (activeMemberships > 1) db.Add(Membership(Main, B, false));
            var suspended = Membership(Main, Suspended, false);
            suspended.Status = OrganizationMembershipStatusEnum.Suspended;
            db.Add(suspended);
            db.Add(Membership(Other, Unrelated, true));
            await db.SaveChangesAsync();
            await new Forgebase.Infrastructure.Persistence.Seeding.AccessControlSeeder(db).SeedAsync();
        });
    }

    private static OrganizationMembership Membership(User user, Organization org, bool owner) => new()
    { OrgUserId = user.Id, OrganizationId = org.Id, IsOwner = owner, Status = OrganizationMembershipStatusEnum.Active };

    internal async Task Db(Func<ForgebaseDbContext, Task> action)
    {
        await using var scope = Services.CreateAsyncScope();
        await action(scope.ServiceProvider.GetRequiredService<ForgebaseDbContext>());
    }

    internal async Task<T> Db<T>(Func<ForgebaseDbContext, Task<T>> query)
    {
        await using var scope = Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<ForgebaseDbContext>());
    }

    internal async Task<HttpResponseMessage> Login(Guid? organizationId, User? user = null)
    {
        user ??= Main;
        var request = new LoginDto { Email = user.Email, Password = Password, OrganizationId = organizationId };
        var challenge = await Client.PostAsJsonAsync("/api/auth/login", request);
        Assert.Equal(System.Net.HttpStatusCode.OK, challenge.StatusCode);
        var body = await challenge.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Otp Sent", body.GetProperty("message").GetString());
        await Db(async db => Assert.False(await db.Sessions.AnyAsync(s => s.UserId == user.Id)));
        request.Otp = Regex.Match(mailbox.Messages[user.Email], @"\b\d{6}\b").Value;
        Assert.Equal(6, request.Otp.Length);
        return await Client.PostAsJsonAsync("/api/auth/login", request);
    }

    internal async Task<string> Authenticate(Guid organizationId, User? user = null)
    {
        var response = await Login(organizationId, user);
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("accessToken").GetString()!;
    }

    internal Task<HttpResponseMessage> Get(string path, string? token)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return Client.SendAsync(request);
    }

    // Sends everything waiting in the email outbox, then returns the latest email to this address.
    internal async Task<string?> EmailBody(string email)
    {
        await DeliverEmails();
        return mailbox.Messages.GetValueOrDefault(email);
    }

    internal Task<int> DeliverEmails() =>
        new Forgebase.Infrastructure.BackgroundJobs.EmailOutboxJob(Services.GetRequiredService<IServiceScopeFactory>(),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<Forgebase.Infrastructure.BackgroundJobs.EmailOutboxJob>.Instance)
            .DispatchAsync(CancellationToken.None);

    internal string Sign(Guid user, Guid session)
    {
        using var scope = Services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<ITokenService>().CreateAccessToken(user, session).Token;
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        if (postgres is not null) return;
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        foreach (var suffix in new[] { "", "-wal", "-shm" }) File.Delete(database + suffix);
    }

    private sealed class Mailbox : IEmailSender
    {
        internal ConcurrentDictionary<string, string> Messages { get; } = new();
        public Task SendAsync(string recipient, string subject, string body, CancellationToken cancellationToken = default)
        { Messages[recipient] = body; return Task.CompletedTask; }
    }

    private sealed class SqliteUnitOfWork(EfUnitOfWork inner) : IUnitOfWork
    {
        public Task BeginTransactionAsync(IsolationLevel isolationLevel = IsolationLevel.ReadCommitted, CancellationToken cancellationToken = default) =>
            inner.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        public Task CommitAsync(CancellationToken cancellationToken = default) => inner.CommitAsync(cancellationToken);
        public Task RollbackAsync(CancellationToken cancellationToken = default) => inner.RollbackAsync(cancellationToken);
        public void ClearTrackedChanges() => inner.ClearTrackedChanges();
        public bool HasChanges() => inner.HasChanges();
    }
}
