namespace Forgebase.Domain.Entities;

// Durable FG-003 outbox record. Consumers must use Id as their idempotency key.
public class MembershipRevokedEvent
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OrganizationId { get; set; }
    public Guid UserId { get; set; }
    public Guid ActorId { get; set; }
    public OrganizationMembershipStatusEnum Status { get; set; }
    public DateTime OccurredAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? DeliveredAtUtc { get; set; }
    public int Attempts { get; set; }
    public DateTime NextAttemptAtUtc { get; set; } = DateTime.UtcNow;
    public string? LastError { get; set; }
}

// Resource features must check both this grant and current active membership.
public enum MembershipGrantScope { Team, Project, PrivateChannel, GroupChat }
public class MembershipScopedGrant
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OrganizationId { get; set; }
    public Guid UserId { get; set; }
    public Guid ResourceId { get; set; }
    public MembershipGrantScope Scope { get; set; }
    public DateTime? RevokedAtUtc { get; set; }
}
