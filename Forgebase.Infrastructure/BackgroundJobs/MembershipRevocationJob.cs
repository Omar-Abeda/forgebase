using Forgebase.Domain.Entities;
using Forgebase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Forgebase.Infrastructure.BackgroundJobs;

public class MembershipRevocationJob : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<MembershipRevocationJob> _logger;
    public MembershipRevocationJob(IServiceScopeFactory scopes, ILogger<MembershipRevocationJob> logger)
    { _scopes = scopes; _logger = logger; }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try { await DispatchAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception) { _logger.LogError("Membership revocation dispatch failed; durable events will be retried."); }
        }
    }

    public async Task DispatchAsync(CancellationToken cancellationToken)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var consumers = scope.ServiceProvider.GetServices<IMembershipRevokedConsumer>().ToArray();
        // Keep events pending until a realtime consumer is installed.
        if (consumers.Length == 0) return;
        var db = scope.ServiceProvider.GetRequiredService<ForgebaseDbContext>();
        var events = await db.Set<MembershipRevokedEvent>().Where(e => e.DeliveredAtUtc == null && e.Attempts < 10 && e.NextAttemptAtUtc <= DateTime.UtcNow)
            .OrderBy(e => e.OccurredAtUtc).Take(100).ToListAsync(cancellationToken);
        foreach (var item in events)
        {
            try
            {
                foreach (var consumer in consumers) await consumer.ConsumeAsync(item, cancellationToken);
                item.DeliveredAtUtc = DateTime.UtcNow;
                item.LastError = null;
                MembershipRevocationMetrics.Delivered.Add(1);
                MembershipRevocationMetrics.DeliveryLag.Record((item.DeliveredAtUtc.Value - item.OccurredAtUtc).TotalSeconds);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (Exception)
            {
                MembershipRevocationMetrics.Failed.Add(1);
                item.LastError = "Consumer delivery failed";
                item.NextAttemptAtUtc = DateTime.UtcNow.AddSeconds(Math.Min(3600, Math.Pow(2, item.Attempts + 1)));
            }
            item.Attempts++;
            await db.SaveChangesAsync(cancellationToken);
        }
    }
}
