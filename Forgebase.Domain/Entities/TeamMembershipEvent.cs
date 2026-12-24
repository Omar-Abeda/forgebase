namespace Forgebase.Domain.Entities;

public enum TeamMembershipEventType { MemberAdded, MemberRemoved, LeadAssigned, LeadRevoked }

// Append-only roster change log for consumers that derive access from team membership
// (for example project access inherited through a team). Written in the same transaction
// as the roster change. Consumers must use Id as their idempotency key and re-check the
// current roster before acting on a delayed event.
public class TeamMembershipEvent
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OrganizationId { get; set; }
    public Guid TeamId { get; set; }
    public Guid UserId { get; set; }
    public Guid ActorId { get; set; }
    public TeamMembershipEventType Type { get; set; }
    public DateTime OccurredAtUtc { get; set; } = DateTime.UtcNow;
}
