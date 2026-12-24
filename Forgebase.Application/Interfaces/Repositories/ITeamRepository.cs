using Forgebase.Application.Common.Queries;
using Forgebase.Application.Interfaces.Repositories;
using Forgebase.Domain.Entities;

public interface ITeamRepository : IRepository<Team>
{
    Task<Team?> GetInOrganizationAsync(Guid organizationId, Guid teamId);

    Task<bool> ActiveNameExistsAsync(Guid organizationId, string normalizedName);

    // memberId limits the page to teams where that user is currently on the roster.
    Task<PageResult<Team>> ListAsync(Guid organizationId, Guid? memberId, int page, int pageSize);

    // Saves the team, its roster and events. Throws ConflictException when an active team has the name.
    Task CreateAsync(Team team, IEnumerable<TeamMembership> memberships, IEnumerable<TeamMembershipEvent> events);
}
