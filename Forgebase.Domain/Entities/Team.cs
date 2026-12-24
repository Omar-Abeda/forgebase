namespace Forgebase.Domain.Entities;

// A team is a reusable people group. It is not a project (a work boundary), even when names match.
public class Team : BaseEntity
{
    public Guid OrganizationId { get; set; }

    public Organization Organization { get; set; } = null!;

    public required string Name { get; set; }

    // Upper-invariant trimmed name; unique among the organization's active (non-deleted) teams.
    public required string NormalizedName { get; set; }

    public string? Description { get; set; }

    public Guid CreatedById { get; set; }

    public ICollection<TeamMembership> TeamMemberships { get; set; }
        = new List<TeamMembership>();
}
