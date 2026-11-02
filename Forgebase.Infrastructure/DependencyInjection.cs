using Forgebase.Application.Common.Interfaces;
using Forgebase.Application.Common.Configuration;
using Forgebase.Infrastructure.Email;
using Forgebase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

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
            })
            .Validate(options => !string.IsNullOrWhiteSpace(options.Host)
                && options.Port is > 0 and <= 65535
                && !string.IsNullOrWhiteSpace(options.Username)
                && !string.IsNullOrWhiteSpace(options.Password)
                && System.Net.Mail.MailAddress.TryCreate(options.FromAddress, out _),
                "Configure Smtp Host, Port, Username, Password and FromAddress in appsettings.Smtp.Local.json or environment variables.");
        services.AddTransient<IEmailSender, SmtpEmailSender>();

        services.AddDbContext<ForgebaseDbContext>(options =>
            options.UseNpgsql(configuration.GetConnectionString("DefaultConnection")));

        //EF
        services.AddScoped<IUnitOfWork, EfUnitOfWork>();

        services.AddScoped<IAuthService, AuthService>();

        //User
        services.AddScoped<IUserService, UserService>();
        services.AddScoped<IUserRepository, UserRepository>();




        services.AddScoped<IInvitationRepository, InvitationRepository>();
        services.AddScoped<IOrganizationRepository, OrganizationRepository>();

        return services;
    }

}
