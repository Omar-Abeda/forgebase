using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Forgebase.Infrastructure.BackgroundJobs;

public sealed class InvitationExpirationJob(
    IServiceScopeFactory scopeFactory,
    ILogger<InvitationExpirationJob> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(10));
        try
        {
            // Catch up after downtime, then sweep every ten minutes.
            do
            {
                try
                {
                    await using var scope = scopeFactory.CreateAsyncScope();
                    var repository = scope.ServiceProvider.GetRequiredService<IOrganizationInvitationRepository>();
                    var count = await repository.ExpirePendingAsync(DateTime.UtcNow, stoppingToken);
                    logger.LogInformation("Expired {Count} pending organization invitations.", count);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception exception)
                {
                    logger.LogError(exception, "Invitation expiration failed; retrying on the next scheduled run.");
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal host shutdown.
        }
    }
}
