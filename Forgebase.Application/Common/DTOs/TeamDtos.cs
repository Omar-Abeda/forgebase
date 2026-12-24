using System.ComponentModel.DataAnnotations;

public class CreateTeamDto
{
    [Required, StringLength(100)]
    public string Name { get; set; } = string.Empty;
    [StringLength(500)]
    public string? Description { get; set; }
    [Required]
    public Guid LeadUserId { get; set; }
    // Ordinary members. The lead is always included and need not be repeated.
    [MaxLength(100)]
    public List<Guid> MemberUserIds { get; set; } = new();
}

public class AddTeamMembersDto
{
    [Required, MinLength(1), MaxLength(100)]
    public List<Guid> UserIds { get; set; } = new();
}

public class SetTeamLeadDto
{
    public bool IsLead { get; set; }
}

public record TeamMemberDto(Guid UserId, string FirstName, string LastName, string Email, bool IsLead, DateTime AddedAtUtc);

public record TeamSummaryDto(Guid Id, string Name, string? Description, int MemberCount, IReadOnlyList<TeamMemberDto> Leads);

// CanManageMembers: the caller may add/remove ordinary members (admin, teams.members.manage or a lead).
// CanManageLeads: the caller may nominate, demote or remove leads (admin or teams.members.manage).
public record TeamDetailsDto(Guid Id, string Name, string? Description, DateTime CreatedAtUtc,
    bool CanManageMembers, bool CanManageLeads, IReadOnlyList<TeamMemberDto> Members);

public record TeamCandidateDto(Guid UserId, string FirstName, string LastName, string Email);
