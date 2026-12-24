using Forgebase.Application.Common.Interfaces;
using Forgebase.Application.Common.Configuration;
using Forgebase.Infrastructure.Email;
using Forgebase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Forgebase.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton(new SiteOptions
        {
            Url = configuration["Site:Url"] ?? "http://localhost:3000"
        });

        services.AddOptions<SmtpOptions>()
            .Configure(options =>
            {
                var smtp = configuration.GetSection(SmtpOptions.SectionName);
                options.Host = smtp["Host"] ?? options.Host;
                options.Port = smtp["Port"] is { } port ? int.Parse(port) : options.Port;
                options.Username = smtp["Username"] ?? options.Username;
                options.Password = smtp["Password"] ?? options.Password;
                options.FromAddress = smtp["FromAddress"] ?? options.FromAddress;
                options.FromName = smtp["FromName"] ?? options.FromName;
                options.EnableSsl = smtp["EnableSsl"] is not { } enableSsl || bool.Parse(enableSsl);
            })
            .Validate(options => !string.IsNullOrWhiteSpace(options.Host)
                && options.Port is > 0 and <= 65535
                && !string.IsNullOrWhiteSpace(options.Username)
                && !string.IsNullOrWhiteSpace(options.Password)
                && System.Net.Mail.MailAddress.TryCreate(options.FromAddress, out _),
                "Configure Smtp Host, Port, Username, Password and FromAddress in appsettings.Smtp.Local.json or environment variables.");
        services.AddTransient<IEmailSender, SmtpEmailSender>();
        services.AddScoped<IEmailOutbox, Forgebase.Infrastructure.Email.EmailOutbox>();
        services.AddHostedService<Forgebase.Infrastructure.BackgroundJobs.EmailOutboxJob>();

        services.AddDbContext<ForgebaseDbContext>(options =>
            options.UseNpgsql(configuration.GetConnectionString("DefaultConnection")));

        services.AddScoped<Forgebase.Infrastructure.Persistence.Seeding.AccessControlSeeder>();
        services.AddHostedService<Forgebase.Infrastructure.Persistence.Seeding.AccessControlSeedJob>();

        //EF
        services.AddScoped<IUnitOfWork, EfUnitOfWork>();

        services.AddScoped<IAuthService, AuthService>();
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<ILoginThrottle, LoginThrottle>();

        services.AddScoped<IRoleRepository, RoleRepository>();
        services.AddScoped<IPermissionRepository, PermissionRepository>();
        services.AddScoped<IRoleService, RoleService>();
        services.AddScoped<IPermissionService, PermissionService>();
        services.AddScoped<IAccessGuardService, AccessGuardService>();

        services.AddScoped<IOrganizationMemberService, OrganizationMemberService>();
        services.AddScoped<IMembershipLifecycleRepository, MembershipLifecycleRepository>();
        services.AddHostedService<Forgebase.Infrastructure.BackgroundJobs.MembershipRevocationJob>();

        //User
        services.AddScoped<IUserService, UserService>();
        services.AddScoped<IUserRepository, UserRepository>();

        services.AddScoped<IInvitationRepository, InvitationRepository>();
        services.AddScoped<IOrganizationRepository, OrganizationRepository>();
        services.AddScoped<IOrganizationMembershipRepository, OrganizationMembershipRepository>();

        services.AddScoped<ISessionRepository, SessionRepository>();
        services.AddOptions<Forgebase.Application.Common.Options.SessionOptions>()
            .Configure(options => options.LifetimeDays =
                configuration["Session:LifetimeDays"] is { } days ? int.Parse(days) : 30)
            .Validate(options => options.LifetimeDays > 0, "Session lifetime must be positive.")
            .ValidateOnStart();

        services.AddSingleton(provider => provider.GetRequiredService<Microsoft.Extensions.Options.IOptions<Forgebase.Application.Common.Options.SessionOptions>>().Value);

        services.AddOptions<Forgebase.Application.Common.Options.OtpOptions>()
            .Configure(options => options.RequireForLogin =
                configuration["Otp:RequireForLogin"] is { } required ? bool.Parse(required) : true)
            .ValidateOnStart();
        services.AddSingleton(provider => provider.GetRequiredService<Microsoft.Extensions.Options.IOptions<Forgebase.Application.Common.Options.OtpOptions>>().Value);

        //Otp
        services.AddScoped<IOtpRepository, OtpRepository>();
        services.AddScoped<IOtpService, OtpService>();


        services.AddOptions<InvitationOptions>()
            .Configure(options => options.LifetimeDays =
                configuration["Invitation:LifetimeDays"] is { } days ? int.Parse(days) : 0)
            .Validate(options => options.LifetimeDays is > 0 and <= 36500,
                "Invitation:LifetimeDays must be between 1 and 36500.")
            .ValidateOnStart();
        services.AddSingleton(provider =>
            provider.GetRequiredService<Microsoft.Extensions.Options.IOptions<InvitationOptions>>().Value);

        //OrganizationInvtation
        services.AddScoped<IOrganizationInvitationRepository, OrganizationInvitationRepository>();
        services.AddScoped<IInvitationTokenGenerator, InvitationTokenGenerator>();
        services.AddScoped<IOrrganizationInvitationService, OrganizationInvitationService>();

        //Teams
        services.AddScoped<ITeamRepository, TeamRepository>();
        services.AddScoped<ITeamMembershipRepository, TeamMembershipRepository>();
        services.AddScoped<ITeamService, TeamService>();
        services.AddScoped<IProjectRepository, ProjectRepository>();
        services.AddScoped<IIssueRepository, IssueRepository>();
        services.AddScoped<IProjectService, ProjectService>();


        return services;
    }

}
