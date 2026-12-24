using System.Data;
using Forgebase.Application.Common.Exceptions;
using Forgebase.Application.Common.Queries;
using Forgebase.Domain.Entities;
using Forgebase.Infrastructure.Persistence;
using Forgebase.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;

public class MembershipLifecycleRepository : Repository<OrganizationMembership>, IMembershipLifecycleRepository
{
    private readonly ForgebaseDbContext _db;
    public MembershipLifecycleRepository(ForgebaseDbContext db) : base(db) { _db = db; }

    public async Task<PageResult<MemberDetailsDto>> ListAsync(Guid organization, int page, int pageSize)
    {
        var result = await PaginateDataAsync(new QueryParameters
        {
            Page = page,
            PageSize = pageSize,
            SortDirection = SortDirection.Asc
        }, predicate: m => m.OrganizationId == organization && !m.OrgUser.IsDeleted,
            includes: m => m.OrgUser);
        var members = result.Data;
        var users = members.Select(m => m.OrgUserId).ToArray();
        var roles = await _db.UserRoles.Where(r => r.OrganizationId == organization && users.Contains(r.UserId) && !r.Role.IsDeleted)
            .Select(r => new { r.UserId, r.RoleId, IsAdmin = r.Role.OrganizationId == null && r.Role.NormalizedName == "ADMIN" })
            .ToListAsync();
        return new PageResult<MemberDetailsDto> { Page = result.Page, PageSize = result.PageSize, TotalCount = result.TotalCount,
            Data = members.Select(m => new MemberDetailsDto(m.OrgUserId, m.OrgUser.FirstName, m.OrgUser.LastName, m.OrgUser.Email,
                m.IsOwner, roles.Any(r => r.UserId == m.OrgUserId && r.IsAdmin), m.Status,
                roles.Where(r => r.UserId == m.OrgUserId).Select(r => r.RoleId).ToArray())).ToArray() };
    }

    public async Task ChangeStatusAsync(Guid organization, Guid user, Guid actor, OrganizationMembershipStatusEnum status)
    {
        await using var transaction = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var member = await _db.OrganizationMemberships.SingleOrDefaultAsync(m => m.OrganizationId == organization && m.OrgUserId == user && !m.IsDeleted);
        if (member is null) throw new NotFoundException("MemberNotFound", "Membership not found.");
        if (member.IsOwner) throw new BadRequestException("OwnerProtected", "The organization owner cannot be deactivated or removed.");
        if (member.Status == status) return;
        // Deactivating or removing an Admin is reserved for the organization owner.
        if (status != OrganizationMembershipStatusEnum.Active && await IsAdminAsync(organization, user)
            && !await _db.OrganizationMemberships.AnyAsync(m => m.OrganizationId == organization && m.OrgUserId == actor
                && m.IsOwner && !m.IsDeleted && m.Status == OrganizationMembershipStatusEnum.Active))
            throw new BadRequestException("AdminProtected", "Only the organization owner can deactivate or remove an admin.");
        if (status == OrganizationMembershipStatusEnum.Active && member.Status != OrganizationMembershipStatusEnum.Suspended)
            throw new BadRequestException("InvalidTransition", "Only a deactivated membership can be reactivated; removed members must be invited again.");
        if (status == OrganizationMembershipStatusEnum.Suspended && member.Status != OrganizationMembershipStatusEnum.Active)
            throw new BadRequestException("InvalidTransition", "Only active members can be deactivated.");
        member.Status = status;
        member.UpdatedAt = DateTime.UtcNow;
        member.SuspendedAt = status == OrganizationMembershipStatusEnum.Active ? null : member.UpdatedAt;
        if (status != OrganizationMembershipStatusEnum.Active)
        {
            await _db.Set<MembershipScopedGrant>().Where(g => g.OrganizationId == organization && g.UserId == user && g.RevokedAtUtc == null)
                .ExecuteUpdateAsync(s => s.SetProperty(g => g.RevokedAtUtc, member.UpdatedAt));
            // Team rosters are a scoped grant table of their own: end current rows (history is kept)
            // and record events for inherited-access consumers. A team may be left without a lead;
            // an admin nominates a new one.
            var teamRows = await _db.TeamMemberships.Include(t => t.Team)
                .Where(t => t.MemberId == user && t.RemovedAtUtc == null && t.Team.OrganizationId == organization)
                .ToListAsync();
            foreach (var row in teamRows)
            {
                row.RemovedAtUtc = member.UpdatedAt;
                row.RemovedById = actor;
                row.UpdatedAt = member.UpdatedAt;
                if (row.IsLeader)
                    _db.TeamMembershipEvents.Add(new TeamMembershipEvent { OrganizationId = organization, TeamId = row.TeamId,
                        UserId = user, ActorId = actor, Type = TeamMembershipEventType.LeadRevoked });
                _db.TeamMembershipEvents.Add(new TeamMembershipEvent { OrganizationId = organization, TeamId = row.TeamId,
                    UserId = user, ActorId = actor, Type = TeamMembershipEventType.MemberRemoved });
            }
            // Reactivation restores membership only, never prior roles or direct permissions.
            await _db.UserRoles.Where(r => r.OrganizationId == organization && r.UserId == user).ExecuteDeleteAsync();
            await _db.UserPermissions.Where(p => p.OrganizationId == organization && p.UserId == user).ExecuteDeleteAsync();
            _db.Add(new MembershipRevokedEvent { OrganizationId = organization, UserId = user, ActorId = actor, Status = status });
        }
        await _db.SaveChangesAsync();
        await transaction.CommitAsync();
    }

    private Task<bool> IsAdminAsync(Guid organization, Guid user) =>
        _db.UserRoles.AnyAsync(r => r.OrganizationId == organization && r.UserId == user
            && !r.Role.IsDeleted && r.Role.OrganizationId == null && r.Role.NormalizedName == "ADMIN");
}
