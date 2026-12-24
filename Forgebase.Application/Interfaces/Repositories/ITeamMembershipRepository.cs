using Forgebase.Application.Interfaces.Repositories;
using Forgebase.Domain.Entities;

public interface ITeamMembershipRepository : IRepository<TeamMembership>
{
    // Current roster rows (RemovedAtUtc is null), with the member's user loaded.
    Task<IReadOnlyList<TeamMembership>> GetCurrentAsync(Guid teamId);

    Task<TeamMembership?> GetCurrentAsync(Guid teamId, Guid userId);

    // Current roster rows for several teams, with users loaded.
    Task<IReadOnlyList<TeamMembership>> GetCurrentForTeamsAsync(IReadOnlyCollection<Guid> teamIds);

    // Staged; persisted when the unit of work commits.
    void Add(TeamMembership membership);

    void Record(TeamMembershipEvent membershipEvent);
}
