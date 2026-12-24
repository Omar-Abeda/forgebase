using Forgebase.Application.Common.Queries;
using Microsoft.EntityFrameworkCore;
using Forgebase.Infrastructure.Persistence;
using Forgebase.Infrastructure.Repositories;

public class OrganizationInvitationRepository : Repository<OrganizationInvitation>, IOrganizationInvitationRepository
{

    private readonly ForgebaseDbContext _context;

    public OrganizationInvitationRepository(ForgebaseDbContext dbContext) : base(dbContext)
    {
        _context = dbContext;
    }

    public async Task<PageResult<MyOrganizationInvitation>> ListForEmailAsync(
        string email, int page, int pageSize, CancellationToken cancellationToken = default)
    {
        var normalizedEmail = email.Trim().ToLowerInvariant();
        var result = await PaginateDataAsync(new QueryParameters
        {
            Page = page,
            PageSize = pageSize,
            SortBy = nameof(OrganizationInvitation.CreatedAt),
            SortDirection = SortDirection.Desc
        }, cancellationToken, i => i.Email.ToLower() == normalizedEmail
            && _context.Organizations.Any(o => o.Id == i.OrganizationId && !o.IsDeleted));
        var organizationIds = result.Data.Select(i => i.OrganizationId).Distinct().ToArray();
        var names = await _context.Organizations.AsNoTracking()
            .Where(o => organizationIds.Contains(o.Id))
            .ToDictionaryAsync(o => o.Id, o => o.Name, cancellationToken);
        var now = DateTime.UtcNow;
        return new PageResult<MyOrganizationInvitation>
        {
            Page = result.Page,
            PageSize = result.PageSize,
            TotalCount = result.TotalCount,
            Data = result.Data.Select(i => new MyOrganizationInvitation(i.Id, i.OrganizationId,
                names[i.OrganizationId], i.Status == InvitationStatusEnum.Pending && i.ExpiresAtUtc <= now
                    ? "Expired" : i.Status.ToString(),
                i.CreatedAt, i.ExpiresAtUtc, i.RespondedAtUtc)).ToArray()
        };
    }

    public async Task<bool> TryDeclineAsync(Guid id, string email, DateTime now) =>
        await _context.Set<OrganizationInvitation>()
            .Where(i => i.Id == id && i.Email.ToLower() == email.ToLower() && !i.IsDeleted
                && i.Status == InvitationStatusEnum.Pending && i.ExpiresAtUtc > now)
            .ExecuteUpdateAsync(setters => setters.SetProperty(i => i.Status, InvitationStatusEnum.Declined)
                .SetProperty(i => i.RespondedAtUtc, now).SetProperty(i => i.UpdatedAt, now)) == 1;

    public async Task<IReadOnlyList<string>> GetOwnerEmailsAsync(Guid organizationId) =>
        await (from membership in _context.Set<OrganizationMembership>()
               join user in _context.Set<Forgebase.Domain.Entities.User>() on membership.OrgUserId equals user.Id
               where membership.OrganizationId == organizationId && membership.IsOwner && !membership.IsDeleted
                   && membership.Status == OrganizationMembershipStatusEnum.Active && !user.IsDeleted
               select user.Email).Distinct().ToArrayAsync();

    public async Task<PageResult<OrganizationInvitationListItem>> ListAsync(
        Guid organizationId, int page, int pageSize, CancellationToken cancellationToken = default)
    {
        var invitations = await PaginateDataAsync(new QueryParameters
        {
            Page = page,
            PageSize = pageSize,
            SortBy = nameof(OrganizationInvitation.CreatedAt),
            SortDirection = SortDirection.Desc,
            Filters =
            [
                new FilterRule
                {
                    Field = nameof(OrganizationInvitation.OrganizationId),
                    Operation = FilterOperation.Eq,
                    Value = organizationId.ToString()
                }
            ]
        }, cancellationToken);

        var now = DateTime.UtcNow;
        return new PageResult<OrganizationInvitationListItem>
        {
            Data = invitations.Data.Select(i => new OrganizationInvitationListItem(
                i.Id, i.OrganizationId, i.Email,
                i.Status == InvitationStatusEnum.Pending && i.ExpiresAtUtc <= now
                    ? "Expired" : i.Status.ToString(),
                i.CreatedAt, i.ExpiresAtUtc, i.LastSentAtUtc, i.RespondedAtUtc)).ToArray(),
            Page = invitations.Page,
            PageSize = invitations.PageSize,
            TotalCount = invitations.TotalCount
        };
    }

    public Task<OrganizationInvitation?> GetByTokenHashAsync(string tokenHash) =>
        _context.Set<OrganizationInvitation>().AsNoTracking()
            .SingleOrDefaultAsync(i => i.TokenHash == tokenHash && !i.IsDeleted);

    public async Task<bool> TryAcceptAsync(Guid id, string tokenHash, Guid userId, DateTime now) =>
        await _context.Set<OrganizationInvitation>()
            .Where(i => i.Id == id && i.TokenHash == tokenHash && !i.IsDeleted
                && i.Status == InvitationStatusEnum.Pending && i.ExpiresAtUtc > now)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(i => i.Status, InvitationStatusEnum.Accepted)
                .SetProperty(i => i.AcceptedByUserId, userId)
                .SetProperty(i => i.RespondedAtUtc, now)
                .SetProperty(i => i.UpdatedAt, now)) == 1;

    public async Task<bool> TryIssueTokenAsync(Guid id, string tokenHash, DateTime now, CancellationToken cancellationToken = default) =>
        await _context.Set<OrganizationInvitation>()
            .Where(i => i.Id == id && !i.IsDeleted && i.Status == InvitationStatusEnum.Pending && i.ExpiresAtUtc > now)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(i => i.TokenHash, tokenHash)
                .SetProperty(i => i.UpdatedAt, now), cancellationToken) == 1;

    public Task<int> ExpirePendingAsync(DateTime now, CancellationToken cancellationToken = default)
    {
        return _context.Set<OrganizationInvitation>()
            .Where(invitation => !invitation.IsDeleted
                && invitation.Status == InvitationStatusEnum.Pending
                && invitation.ExpiresAtUtc <= now)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(invitation => invitation.Status, InvitationStatusEnum.Expired)
                .SetProperty(invitation => invitation.UpdatedAt, now), cancellationToken);
    }
}
