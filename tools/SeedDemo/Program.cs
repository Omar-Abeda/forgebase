using System.Net.Mail;
using System.Text.Json;
using Forgebase.Domain.Entities;
using Forgebase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

if (args.Length != 1 || !MailAddress.TryCreate(args[0], out var address))
{
    Console.Error.WriteLine("Usage: dotnet run --project tools/SeedDemo -- you@example.com");
    return 1;
}

try
{
    var email = address.Address.Trim().ToLowerInvariant();
    var connection = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
    if (string.IsNullOrWhiteSpace(connection))
    {
        var settings = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,
            "../../../../../Forgebase.API/appsettings.json"));
        using var config = JsonDocument.Parse(await File.ReadAllTextAsync(settings));
        connection = config.RootElement.GetProperty("ConnectionStrings")
            .GetProperty("DefaultConnection").GetString();
    }
    var builder = new Npgsql.NpgsqlConnectionStringBuilder(connection);
    if (builder.Host is not ("localhost" or "127.0.0.1" or "::1"))
        throw new InvalidOperationException("Demo seeding is restricted to local PostgreSQL.");

    var options = new DbContextOptionsBuilder<ForgebaseDbContext>().UseNpgsql(connection).Options;
    await using var db = new ForgebaseDbContext(options);
    if ((await db.Database.GetPendingMigrationsAsync()).Any())
        throw new InvalidOperationException("Apply the backend migrations before seeding.");

    await using var transaction = await db.Database.BeginTransactionAsync();
    var user = await db.Users.SingleOrDefaultAsync(u => u.Email == email);
    var created = user is null;
    var password = "Demo-" + Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(6)).ToLowerInvariant() + "!";
    if (user is null)
    {
        user = new User(email, BCrypt.Net.BCrypt.HashPassword(password), true, "Demo", "Tester")
        {
            Id = Guid.NewGuid()
        };
        db.Users.Add(user);
    }
    else if (user.IsDeleted || !user.IsVerified)
        throw new InvalidOperationException("Existing user must be verified and active. Complete registration first.");

    var fixtures = new[]
    {
        (Id: Guid.Parse("d3000000-0000-4000-8000-000000000001"), Name: "Demo · Atlas Studio", Owner: true, Status: OrganizationMembershipStatusEnum.Active),
        (Id: Guid.Parse("d3000000-0000-4000-8000-000000000002"), Name: "Demo · Beacon Labs", Owner: false, Status: OrganizationMembershipStatusEnum.Active),
        (Id: Guid.Parse("d3000000-0000-4000-8000-000000000003"), Name: "Demo · Suspended Workspace", Owner: false, Status: OrganizationMembershipStatusEnum.Suspended),
    };
    // Registration makes a new organization's owner an Admin. Do the same here: the API's startup
    // backfill gives owners the Admin role only once, so it misses owners seeded after the first start.
    // Before the API has ever started there is no Admin role yet, and that first start assigns it.
    var adminRole = await db.Roles.SingleOrDefaultAsync(
        r => r.OrganizationId == null && r.NormalizedName == "ADMIN" && !r.IsDeleted);
    foreach (var fixture in fixtures)
    {
        var organization = await db.Organizations.SingleOrDefaultAsync(o => o.Id == fixture.Id);
        if (organization is null)
            db.Organizations.Add(new Organization
            {
                Id = fixture.Id, Name = fixture.Name, Description = "Local authentication demo fixture."
            });
        else if (organization.Name != fixture.Name || organization.IsDeleted)
            throw new InvalidOperationException("A demo organization ID conflicts with existing data.");

        var membership = await db.OrganizationMemberships.SingleOrDefaultAsync(
            m => m.OrgUserId == user.Id && m.OrganizationId == fixture.Id);
        if (membership is null)
            db.OrganizationMemberships.Add(new OrganizationMembership
            {
                Id = Guid.NewGuid(), OrgUserId = user.Id, OrganizationId = fixture.Id,
                IsOwner = fixture.Owner, Status = fixture.Status,
                SuspendedAt = fixture.Status == OrganizationMembershipStatusEnum.Suspended ? DateTime.UtcNow : null
            });
        else if (membership.IsDeleted || membership.Status != fixture.Status || membership.IsOwner != fixture.Owner)
            throw new InvalidOperationException("Existing demo membership was changed; no data was overwritten.");

        if (fixture.Owner && adminRole is not null && !await db.UserRoles.AnyAsync(
                r => r.OrganizationId == fixture.Id && r.UserId == user.Id && r.RoleId == adminRole.Id))
            db.UserRoles.Add(new UserRole { OrganizationId = fixture.Id, UserId = user.Id, RoleId = adminRole.Id });
    }
    await db.SaveChangesAsync();
    await transaction.CommitAsync();
    Console.WriteLine($"Demo data ready for {email}");
    Console.WriteLine(created ? $"Password: {password}" : "Password: use your existing password (unchanged).");
    Console.WriteLine("Sign in, select Atlas Studio (owner) or Beacon Labs (member), then enter the emailed OTP.");
    Console.WriteLine("Switch between the two organizations in the workspace. Suspended Workspace must not appear.");
    return 0;
}
catch (Exception exception)
{
    Console.Error.WriteLine($"Seeding failed ({exception.GetType().Name}): {exception.Message}");
    return 1;
}
