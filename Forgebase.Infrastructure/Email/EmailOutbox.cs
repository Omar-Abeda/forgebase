using Forgebase.Application.Common.Interfaces;
using Forgebase.Domain.Entities;
using Forgebase.Infrastructure.BackgroundJobs;
using Forgebase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Forgebase.Infrastructure.Email;

// Adds rows to the request's DbContext; they are saved by the caller's unit of work.
public class EmailOutbox : IEmailOutbox
{
    private readonly ForgebaseDbContext _db;

    public EmailOutbox(ForgebaseDbContext db)
    {
        _db = db;
    }

    public void Enqueue(string recipient, string subject, string body) =>
        _db.EmailOutbox.Add(new EmailOutboxMessage
        {
            Kind = EmailKind.Prerendered,
            Recipient = recipient,
            Subject = subject,
            Body = body,
        });

    public async Task EnqueueOrganizationInvitationAsync(Guid invitationId, CancellationToken cancellationToken = default)
    {
        // Delivery issues a new token each time, so one waiting email is enough.
        var waiting = _db.EmailOutbox.Local.Any(m => m.OrganizationInvitationId == invitationId && m.DeliveredAtUtc == null)
            || await _db.EmailOutbox.AnyAsync(m => m.OrganizationInvitationId == invitationId
                && m.DeliveredAtUtc == null && m.Attempts < EmailOutboxJob.MaxAttempts, cancellationToken);
        if (waiting) return;

        var recipient = await _db.Set<OrganizationInvitation>().Where(i => i.Id == invitationId)
            .Select(i => i.Email).SingleAsync(cancellationToken);
        _db.EmailOutbox.Add(new EmailOutboxMessage
        {
            Kind = EmailKind.OrganizationInvitation,
            Recipient = recipient,
            OrganizationInvitationId = invitationId,
        });
    }
}
