using Forgebase.Application.Common.Interfaces;
using Forgebase.Domain.Entities;
using Forgebase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Forgebase.Infrastructure.BackgroundJobs;

/// <summary>
/// Delivers <see cref="EmailOutboxMessage"/> rows. Each attempt first claims its row with a conditional
/// update, so concurrent workers and app instances never send the same attempt twice. A claim is a lease:
/// if the worker dies mid-send the row becomes due again, which makes delivery at-least-once.
/// Failed rows back off exponentially and stop after <see cref="MaxAttempts"/>; reset Attempts to 0 and
/// NextAttemptAtUtc to now to retry one by hand.
/// </summary>
public class EmailOutboxJob : BackgroundService
{
    public const int MaxAttempts = 10;
    private const int BatchSize = 50;
    private static readonly TimeSpan Lease = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(5);

    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<EmailOutboxJob> _logger;

    public EmailOutboxJob(IServiceScopeFactory scopes, ILogger<EmailOutboxJob> logger)
    {
        _scopes = scopes;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(PollInterval);
        do
        {
            try { await DispatchAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception exception)
            {
                _logger.LogError("Email outbox dispatch failed ({ExceptionType}); queued emails will be retried.", exception.GetType().Name);
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    /// <summary>Sends every email that is due now. Returns how many were sent.</summary>
    public async Task<int> DispatchAsync(CancellationToken cancellationToken)
    {
        List<DueMessage> due;
        await using (var scope = _scopes.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ForgebaseDbContext>();
            var now = DateTime.UtcNow;
            due = await db.EmailOutbox
                .Where(m => m.DeliveredAtUtc == null && m.Attempts < MaxAttempts && m.NextAttemptAtUtc <= now)
                .OrderBy(m => m.NextAttemptAtUtc).Take(BatchSize)
                .Select(m => new DueMessage(m.Id, m.Attempts))
                .ToListAsync(cancellationToken);
        }

        var sent = 0;
        foreach (var message in due)
            if (await TryDeliverAsync(message, cancellationToken)) sent++;
        return sent;
    }

    private async Task<bool> TryDeliverAsync(DueMessage due, CancellationToken cancellationToken)
    {
        // A scope per message keeps one failure's tracked changes out of the next delivery.
        await using var scope = _scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ForgebaseDbContext>();

        var claimed = await db.EmailOutbox
            .Where(m => m.Id == due.Id && m.DeliveredAtUtc == null && m.Attempts == due.Attempts)
            .ExecuteUpdateAsync(set => set
                .SetProperty(m => m.Attempts, m => m.Attempts + 1)
                .SetProperty(m => m.NextAttemptAtUtc, DateTime.UtcNow + Lease), cancellationToken);
        if (claimed == 0) return false; // Another worker has it.

        var message = await db.EmailOutbox.AsNoTracking().SingleAsync(m => m.Id == due.Id, cancellationToken);
        try
        {
            var email = message.Kind switch
            {
                EmailKind.OrganizationInvitation => await scope.ServiceProvider.GetRequiredService<IOrrganizationInvitationService>()
                    .IssueInvitationEmailAsync(message.OrganizationInvitationId!.Value, cancellationToken),
                _ => new EmailContent(message.Recipient, message.Subject!, message.Body!),
            };
            // No content means the email is no longer needed, for example the invitation was cancelled.
            if (email is not null)
                await scope.ServiceProvider.GetRequiredService<IEmailSender>().SendAsync(email.Recipient, email.Subject, email.Body, cancellationToken);

            var deliveredAt = DateTime.UtcNow;
            await db.EmailOutbox.Where(m => m.Id == due.Id).ExecuteUpdateAsync(set => set
                .SetProperty(m => m.DeliveredAtUtc, deliveredAt)
                .SetProperty(m => m.Body, (string?)null)
                .SetProperty(m => m.LastError, (string?)null), CancellationToken.None);
            EmailOutboxMetrics.Delivered.Add(1);
            EmailOutboxMetrics.DeliveryLag.Record((deliveredAt - message.OccurredAtUtc).TotalSeconds);
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw; // Shutting down: the lease expires and the email is retried.
        }
        catch (Exception exception)
        {
            EmailOutboxMetrics.Failed.Add(1);
            var retryAt = DateTime.UtcNow.AddSeconds(Math.Min(3600, Math.Pow(2, message.Attempts)));
            await db.EmailOutbox.Where(m => m.Id == due.Id).ExecuteUpdateAsync(set => set
                .SetProperty(m => m.NextAttemptAtUtc, retryAt)
                .SetProperty(m => m.LastError, "Email delivery failed"), CancellationToken.None);
            // Never log recipients or bodies: they carry personal data and invitation links.
            _logger.LogWarning("Email {MessageId} could not be sent on attempt {Attempt} ({ExceptionType}).",
                due.Id, message.Attempts, exception.GetType().Name);
            return false;
        }
    }

    private sealed record DueMessage(Guid Id, int Attempts);
}
