namespace Forgebase.Domain.Entities;

// Roster rows are retained for history. A row is current while RemovedAtUtc is null;
// a historical row is never access authorization.
public class TeamMembership : BaseEntity
{
    public Guid TeamId { get; set; }

    public Team Team { get; set; } = null!;

    public Guid MemberId { get; set; }

    public User Member { get; set; } = null!;

    public bool IsLeader { get; set; }

    public Guid AddedById { get; set; }

    public DateTime? RemovedAtUtc { get; set; }

    public Guid? RemovedById { get; set; }
}
