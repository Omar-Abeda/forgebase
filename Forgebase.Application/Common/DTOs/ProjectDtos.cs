using System.ComponentModel.DataAnnotations;
using Forgebase.Domain.Entities;

public class CreateProjectDto
{
    [Required, StringLength(100)]
    public string Name { get; set; } = string.Empty;
    // 2 to 10 letters or digits, starting with a letter. Stored in uppercase.
    [Required, StringLength(10)]
    public string Key { get; set; } = string.Empty;
    [StringLength(500)]
    public string? Description { get; set; }
    // Members who get access besides the creator. Admins can always see every project.
    [MaxLength(100)]
    public List<Guid> MemberUserIds { get; set; } = new();
}

public class CreateIssueDto
{
    [Required, StringLength(200)]
    public string Title { get; set; } = string.Empty;
    [StringLength(5000)]
    public string? Description { get; set; }
    public Guid? AssigneeUserId { get; set; }
}

public class ChangeIssueStatusDto
{
    // Open, InProgress or Done.
    [Required]
    public IssueStatus? Status { get; set; }
}

public record ProjectDto(Guid Id, string Name, string Key, string? Description, DateTime CreatedAtUtc, int MemberCount);

// An issue's reporter or assignee, or an active member who can be added to a new project.
public record ProjectPersonDto(Guid UserId, string FirstName, string LastName, string Email);

// Reference is the project key and number, such as PLAT-12.
public record IssueDto(Guid Id, int Number, string Reference, string Title, string? Description, IssueStatus Status,
    ProjectPersonDto Reporter, ProjectPersonDto? Assignee, DateTime CreatedAtUtc);
