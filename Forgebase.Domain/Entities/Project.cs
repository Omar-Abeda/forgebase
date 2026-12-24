namespace Forgebase.Domain.Entities;

// Access to a project is a MembershipScopedGrant (Scope = Project), revoked with the membership.
public class Project : BaseEntity
{
    public Guid OrganizationId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string NormalizedName { get; set; } = string.Empty;
    // Uppercase prefix for issue references, such as PLAT in PLAT-12.
    public string Key { get; set; } = string.Empty;
    public string? Description { get; set; }
    public Guid CreatedById { get; set; }
    // The number the next issue receives. Claimed with an atomic increment, so numbers never repeat.
    public int NextIssueNumber { get; set; } = 1;
    public Organization Organization { get; set; } = null!;
}

public enum IssueStatus { Open, InProgress, Done }

// Reporter and assignee stay on the issue when a membership ends. That history never grants access.
public class Issue : BaseEntity
{
    public Guid OrganizationId { get; set; }
    public Guid ProjectId { get; set; }
    public int Number { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public IssueStatus Status { get; set; } = IssueStatus.Open;
    public Guid ReporterId { get; set; }
    public Guid? AssigneeId { get; set; }
    public Project Project { get; set; } = null!;
    public User Reporter { get; set; } = null!;
    public User? Assignee { get; set; }
}
