using Forgebase.Application.Common.Queries;
using Forgebase.Application.Interfaces.Repositories;
using Forgebase.Domain.Entities;

public interface IOrganizationMembershipRepository : IRepository<OrganizationMembership>
{

    Task<bool> IsAdminAsync(Guid userId, Guid organizationId);

    Task<IReadOnlyList<string>> GetEffectivePermissionsAsync(Guid userId, Guid organizationId);

    Task<List<UserOrganizationDto>> GetActiveOrganizationsByUserIdAsync(
    Guid userId,
    CancellationToken cancellationToken = default);

    Task<OrganizationMembership?> GetMembershipAsync(
    Guid userId,
    Guid organizationId,
    CancellationToken cancellationToken = default);

    // The subset of userIds that are active, non-deleted members of the organization.
    Task<IReadOnlyList<Guid>> GetActiveMemberIdsAsync(
    Guid organizationId,
    IReadOnlyCollection<Guid> userIds,
    CancellationToken cancellationToken = default);

    // Active members with users loaded, optionally excluding a team's current roster and
    // filtered by a case-insensitive name/email search.
    Task<PageResult<OrganizationMembership>> ListActiveAsync(
    Guid organizationId,
    Guid? excludingTeamId,
    string? search,
    int page,
    int pageSize);
}
