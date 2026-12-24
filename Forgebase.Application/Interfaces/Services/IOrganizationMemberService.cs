using Forgebase.Application.Common.Queries;
using Forgebase.Domain.Entities;

public record MemberDetailsDto(Guid UserId, string FirstName, string LastName, string Email,
    bool IsOwner, bool IsAdmin, OrganizationMembershipStatusEnum Status, IReadOnlyList<Guid> RoleIds);

public interface IOrganizationMemberService
{
    Task<PageResult<MemberDetailsDto>> ListAsync(Guid actor, Guid session, Guid organization, int page, int pageSize);
    Task ChangeRoleAsync(Guid actor, Guid session, Guid organization, Guid user, AssignRolesDto request);
    Task ChangeStatusAsync(Guid actor, Guid session, Guid organization, Guid user, OrganizationMembershipStatusEnum status);
}

public interface IMembershipLifecycleRepository
{
    Task<PageResult<MemberDetailsDto>> ListAsync(Guid organization, int page, int pageSize);
    Task ChangeStatusAsync(Guid organization, Guid user, Guid actor, OrganizationMembershipStatusEnum status);
}

// Register a consumer when realtime subscriptions exist. Disconnect must be idempotent by event ID.
// Failures are retried; never acknowledge before the side effect succeeds.
public interface IMembershipRevokedConsumer
{
    Task ConsumeAsync(MembershipRevokedEvent notification, CancellationToken cancellationToken);
}
