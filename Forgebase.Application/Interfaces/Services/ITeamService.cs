using Forgebase.Application.Common.Queries;

public interface ITeamService
{
    Task<TeamDetailsDto> CreateAsync(Guid actor, Guid session, Guid organization, CreateTeamDto request);
    Task<PageResult<TeamSummaryDto>> ListAsync(Guid actor, Guid session, Guid organization, int page, int pageSize);
    Task<TeamDetailsDto> GetAsync(Guid actor, Guid session, Guid organization, Guid team);
    Task<TeamDetailsDto> AddMembersAsync(Guid actor, Guid session, Guid organization, Guid team, AddTeamMembersDto request);
    Task<TeamDetailsDto> RemoveMemberAsync(Guid actor, Guid session, Guid organization, Guid team, Guid user, Guid? replacementLead);
    // Active organization members who can be put on a team: for creation (team null, needs teams.create)
    // or for an existing team, excluding its roster (needs roster management on that team).
    Task<PageResult<TeamCandidateDto>> ListCandidatesAsync(Guid actor, Guid session, Guid organization, Guid? team,
        string? search, int page, int pageSize);
    Task<TeamDetailsDto> SetLeadAsync(Guid actor, Guid session, Guid organization, Guid team, Guid user, bool isLead);
}
