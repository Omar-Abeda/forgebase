namespace Forgebase.Domain.Entities;

public enum EmailKind
{
    // Subject and body were final when the email was queued.
    Prerendered,
    // Rendered when sent, with a freshly issued token, so no usable invitation token is ever stored.
    OrganizationInvitation,
}

// Durable email outbox row, written in the same transaction as the change the email reports.
// Delivered at least once by EmailOutboxJob; Body is cleared once the email has been sent.
public class EmailOutboxMessage
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public EmailKind Kind { get; set; }
    public string Recipient { get; set; } = string.Empty;
    public string? Subject { get; set; }
    public string? Body { get; set; }
    public Guid? OrganizationInvitationId { get; set; }
    public DateTime OccurredAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? DeliveredAtUtc { get; set; }
    public int Attempts { get; set; }
    public DateTime NextAttemptAtUtc { get; set; } = DateTime.UtcNow;
    public string? LastError { get; set; }
}
