using Forgebase.Application.Interfaces.Repositories;
using Forgebase.Domain.Entities;

public interface IOrganizationRepository : IRepository<Organization>
{
    Task<string?> GetOrgNameByIdAsync(
   Guid orgId,
   CancellationToken cancellationToken = default);
}
