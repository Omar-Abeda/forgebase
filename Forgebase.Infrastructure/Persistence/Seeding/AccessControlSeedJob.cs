using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Forgebase.Infrastructure.Persistence.Seeding;

// StartAsync is awaited before the web server starts accepting requests.
public class AccessControlSeedJob : IHostedService
{
    private readonly IServiceScopeFactory _scopeFactory;

    public AccessControlSeedJob(IServiceScopeFactory scopeFactory)
    {
        _scopeFactory = scopeFactory;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<AccessControlSeeder>().SeedAsync(cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
