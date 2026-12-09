using Forgebase.Application.Interfaces.Repositories;
using Forgebase.Domain.Entities;

public interface IOrganizationMembershipRepository : IRepository<OrganizationMembership>
{

    Task<IReadOnlyList<string>> GetEffectivePermissionsAsync(Guid userId, Guid organizationId);

    Task<List<UserOrganizationDto>> GetActiveOrganizationsByUserIdAsync(
    Guid userId,
    CancellationToken cancellationToken = default);

    Task<OrganizationMembership?> GetMembershipAsync(
    Guid userId,
    Guid organizationId,
    CancellationToken cancellationToken = default);
}
