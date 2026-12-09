using Forgebase.Application.Common.Queries;
using Forgebase.Application.Interfaces.Repositories;
using Forgebase.Domain.Entities;

public interface IOrganizationInvitationRepository : IRepository<OrganizationInvitation>
{
    Task<PageResult<MyOrganizationInvitation>> ListForEmailAsync(string email, int page, int pageSize, CancellationToken cancellationToken = default);
    Task<bool> TryDeclineAsync(Guid id, string email, DateTime now);
    Task<IReadOnlyList<string>> GetOwnerEmailsAsync(Guid organizationId);
    Task<PageResult<OrganizationInvitationListItem>> ListAsync(Guid organizationId, int page, int pageSize, CancellationToken cancellationToken = default);
    Task<OrganizationInvitation?> GetByTokenHashAsync(string tokenHash);
    Task<bool> TryAcceptAsync(Guid id, string tokenHash, Guid userId, DateTime now);
    Task<int> ExpirePendingAsync(DateTime now, CancellationToken cancellationToken = default);
}
