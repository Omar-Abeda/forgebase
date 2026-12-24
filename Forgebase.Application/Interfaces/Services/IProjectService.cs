using Forgebase.Domain.Entities;
using Forgebase.Application.Common.Queries;

public interface IProjectService
{
    Task<ProjectDto> CreateAsync(Guid actor, Guid session, Guid organization, CreateProjectDto request);
    // Active members who can be given access to a new project. Requires Admin or projects.create.
    Task<PageResult<ProjectPersonDto>> ListCandidatesAsync(Guid actor, Guid session, Guid organization, string? search,
        int page, int pageSize);
    // Admins see every project; everyone else sees the projects they have access to.
    Task<PageResult<ProjectDto>> ListAsync(Guid actor, Guid session, Guid organization, int page, int pageSize);
    Task<IssueDto> CreateIssueAsync(Guid actor, Guid session, Guid organization, Guid project, CreateIssueDto request);
    // Anyone with access to the project can move its issues between Open, InProgress and Done.
    Task<IssueDto> ChangeIssueStatusAsync(Guid actor, Guid session, Guid organization, Guid project, Guid issue, IssueStatus status);
    Task<PageResult<IssueDto>> ListIssuesAsync(Guid actor, Guid session, Guid organization, Guid project, int page, int pageSize);
}
