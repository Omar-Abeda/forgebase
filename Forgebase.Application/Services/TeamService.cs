using System.Data;
using Forgebase.Application.Common.Errors;
using Forgebase.Application.Common.Exceptions;
using Forgebase.Application.Common.Interfaces;
using Forgebase.Application.Common.Queries;
using Forgebase.Domain.Entities;

// Admins and holders of teams.members.manage manage the whole roster, including leads.
// A current team lead may add and remove ordinary members only. Leads are never granted
// organization roles or permissions through a team.
public class TeamService : ITeamService
{
    private const int MaxBatch = 100;

    private readonly IAccessGuardService _access;
    private readonly ITeamRepository _teams;
    private readonly ITeamMembershipRepository _roster;
    private readonly IOrganizationMembershipRepository _members;
    private readonly IUnitOfWork _unitOfWork;

    public TeamService(IAccessGuardService access, ITeamRepository teams, ITeamMembershipRepository roster,
        IOrganizationMembershipRepository members, IUnitOfWork unitOfWork)
    {
        _access = access;
        _teams = teams;
        _roster = roster;
        _members = members;
        _unitOfWork = unitOfWork;
    }

    public async Task<TeamDetailsDto> CreateAsync(Guid actor, Guid session, Guid organization, CreateTeamDto request)
    {
        if (await _access.RequireAccessAsync(actor, session, "Admin", PermissionNames.TeamsCreate) != organization)
            throw new ForbiddenException();
        var name = request.Name?.Trim() ?? string.Empty;
        if (name.Length is 0 or > 100)
            throw new BadRequestException(TeamErrorCodes.InvalidName, "Team name must be between 1 and 100 characters.");
        var description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();
        if (request.LeadUserId == Guid.Empty)
            throw new BadRequestException(TeamErrorCodes.LeadRequired, "A team lead is required.");
        var userIds = (request.MemberUserIds ?? []).Append(request.LeadUserId).Distinct().ToArray();
        if (userIds.Length > MaxBatch)
            throw new BadRequestException(TeamErrorCodes.InvalidMembers, $"At most {MaxBatch} members can be added at once.");

        return await InTransactionAsync(async () =>
        {
            await RequireActiveMembersAsync(organization, userIds);
            var normalized = name.ToUpperInvariant();
            if (await _teams.ActiveNameExistsAsync(organization, normalized))
                throw new ConflictException(TeamErrorCodes.NameTaken, "An active team with this name already exists.");

            var team = new Team
            {
                Id = Guid.NewGuid(), OrganizationId = organization, Name = name, NormalizedName = normalized,
                Description = description, CreatedById = actor
            };
            var memberships = userIds.Select(id => new TeamMembership
            {
                Id = Guid.NewGuid(), TeamId = team.Id, MemberId = id, IsLeader = id == request.LeadUserId, AddedById = actor
            }).ToArray();
            var events = memberships.Select(m => Event(team, m.MemberId, actor, TeamMembershipEventType.MemberAdded))
                .Append(Event(team, request.LeadUserId, actor, TeamMembershipEventType.LeadAssigned));
            await _teams.CreateAsync(team, memberships, events);
            return team;
        }, team => DetailsAsync(team, actor, canManageAll: true));
    }

    public async Task<PageResult<TeamSummaryDto>> ListAsync(Guid actor, Guid session, Guid organization, int page, int pageSize)
    {
        await RequireOrganizationAsync(actor, session, organization);
        // Without teams.read, a member sees only the teams they are currently on.
        var readAll = await _access.HasRoleOrPermissionAsync(organization, actor, "Admin", PermissionNames.TeamsRead);
        var result = await _teams.ListAsync(organization, readAll ? null : actor, page, pageSize);
        var roster = await _roster.GetCurrentForTeamsAsync(result.Data.Select(t => t.Id).ToArray());
        return new PageResult<TeamSummaryDto>
        {
            Page = result.Page, PageSize = result.PageSize, TotalCount = result.TotalCount,
            Data = result.Data.Select(team =>
            {
                var members = roster.Where(m => m.TeamId == team.Id).ToArray();
                return new TeamSummaryDto(team.Id, team.Name, team.Description, members.Length,
                    members.Where(m => m.IsLeader).Select(ToDto).OrderBy(m => m.FirstName).ThenBy(m => m.LastName).ToArray());
            }).ToArray()
        };
    }

    public async Task<TeamDetailsDto> GetAsync(Guid actor, Guid session, Guid organization, Guid teamId)
    {
        await RequireOrganizationAsync(actor, session, organization);
        var team = await RequireTeamAsync(organization, teamId);
        var canManageAll = await CanManageAllAsync(organization, actor);
        if (!canManageAll && !await _access.HasRoleOrPermissionAsync(organization, actor, null, PermissionNames.TeamsRead)
            && await _roster.GetCurrentAsync(team.Id, actor) is null)
            // Do not disclose teams the caller cannot see.
            throw new NotFoundException(TeamErrorCodes.TeamNotFound, "Team not found.");
        return await DetailsAsync(team, actor, canManageAll);
    }

    public async Task<TeamDetailsDto> AddMembersAsync(Guid actor, Guid session, Guid organization, Guid teamId, AddTeamMembersDto request)
    {
        await RequireOrganizationAsync(actor, session, organization);
        var userIds = request.UserIds.Distinct().ToArray();
        if (userIds.Length is 0 or > MaxBatch)
            throw new BadRequestException(TeamErrorCodes.InvalidMembers, $"Provide between 1 and {MaxBatch} members.");
        var canManageAll = await CanManageAllAsync(organization, actor);

        return await InTransactionAsync(async () =>
        {
            var team = await RequireTeamAsync(organization, teamId);
            await RequireMemberManagerAsync(team, actor, canManageAll);
            // The whole batch fails, without roster changes, if any user is not an active member here.
            await RequireActiveMembersAsync(organization, userIds);
            var current = (await _roster.GetCurrentAsync(team.Id)).Select(m => m.MemberId).ToHashSet();
            foreach (var id in userIds.Where(id => !current.Contains(id)))
            {
                _roster.Add(new TeamMembership { Id = Guid.NewGuid(), TeamId = team.Id, MemberId = id, AddedById = actor });
                _roster.Record(Event(team, id, actor, TeamMembershipEventType.MemberAdded));
            }
            return team;
        }, team => DetailsAsync(team, actor, canManageAll));
    }

    public async Task<TeamDetailsDto> RemoveMemberAsync(Guid actor, Guid session, Guid organization, Guid teamId, Guid userId,
        Guid? replacementLead)
    {
        await RequireOrganizationAsync(actor, session, organization);
        var canManageAll = await CanManageAllAsync(organization, actor);

        return await InTransactionAsync(async () =>
        {
            var team = await RequireTeamAsync(organization, teamId);
            await RequireMemberManagerAsync(team, actor, canManageAll);
            var roster = await _roster.GetCurrentAsync(team.Id);
            var target = roster.SingleOrDefault(m => m.MemberId == userId)
                ?? throw new NotFoundException(TeamErrorCodes.MemberNotFound, "This user is not on the team.");
            // Leads can manage ordinary members only; replacing or removing a lead needs lead management.
            if ((target.IsLeader || replacementLead is not null) && !canManageAll) throw new ForbiddenException();
            if (replacementLead is not null && !target.IsLeader)
                throw new BadRequestException(TeamErrorCodes.ReplacementNotApplicable, "A replacement lead applies only when removing a lead.");

            var now = DateTime.UtcNow;
            if (target.IsLeader && replacementLead is Guid replacement)
                await PromoteAsync(team, roster, replacement, userId, actor, now);
            else if (target.IsLeader && !roster.Any(m => m.IsLeader && m.MemberId != userId))
                throw new BadRequestException(TeamErrorCodes.ReplacementLeadRequired,
                    "Removing the sole lead requires a replacement lead in the same request.");

            if (target.IsLeader) _roster.Record(Event(team, userId, actor, TeamMembershipEventType.LeadRevoked));
            target.RemovedAtUtc = now;
            target.RemovedById = actor;
            target.UpdatedAt = now;
            _roster.Record(Event(team, userId, actor, TeamMembershipEventType.MemberRemoved));
            return team;
        }, team => DetailsAsync(team, actor, canManageAll));
    }

    public async Task<PageResult<TeamCandidateDto>> ListCandidatesAsync(Guid actor, Guid session, Guid organization, Guid? teamId,
        string? search, int page, int pageSize)
    {
        await RequireOrganizationAsync(actor, session, organization);
        if (teamId is Guid id)
            await RequireMemberManagerAsync(await RequireTeamAsync(organization, id), actor, await CanManageAllAsync(organization, actor));
        else if (!await _access.HasRoleOrPermissionAsync(organization, actor, "Admin", PermissionNames.TeamsCreate))
            throw new ForbiddenException();
        var result = await _members.ListActiveAsync(organization, teamId, search, page, pageSize);
        return new PageResult<TeamCandidateDto>
        {
            Page = result.Page, PageSize = result.PageSize, TotalCount = result.TotalCount,
            Data = result.Data.Select(m => new TeamCandidateDto(m.OrgUserId, m.OrgUser.FirstName, m.OrgUser.LastName, m.OrgUser.Email)).ToArray()
        };
    }

    public async Task<TeamDetailsDto> SetLeadAsync(Guid actor, Guid session, Guid organization, Guid teamId, Guid userId, bool isLead)
    {
        await RequireOrganizationAsync(actor, session, organization);
        if (!await CanManageAllAsync(organization, actor)) throw new ForbiddenException();

        return await InTransactionAsync(async () =>
        {
            var team = await RequireTeamAsync(organization, teamId);
            var roster = await _roster.GetCurrentAsync(team.Id);
            var target = roster.SingleOrDefault(m => m.MemberId == userId)
                ?? throw new NotFoundException(TeamErrorCodes.MemberNotFound, "This user is not on the team.");
            if (target.IsLeader == isLead) return team;
            var now = DateTime.UtcNow;
            if (isLead)
                await PromoteAsync(team, roster, userId, null, actor, now);
            else
            {
                if (!roster.Any(m => m.IsLeader && m.MemberId != userId))
                    throw new BadRequestException(TeamErrorCodes.LeadRequired,
                        "A team must keep at least one lead. Nominate another lead first.");
                target.IsLeader = false;
                target.UpdatedAt = now;
                _roster.Record(Event(team, userId, actor, TeamMembershipEventType.LeadRevoked));
            }
            return team;
        }, team => DetailsAsync(team, actor, canManageAll: true));
    }

    private async Task PromoteAsync(Team team, IReadOnlyList<TeamMembership> roster, Guid userId, Guid? removing, Guid actor, DateTime now)
    {
        if (userId == removing)
            throw new BadRequestException(TeamErrorCodes.InvalidMembers, "The replacement lead must be a different member.");
        // A lead must be a current active organization member, even if already on the roster.
        await RequireActiveMembersAsync(team.OrganizationId, [userId]);
        var membership = roster.SingleOrDefault(m => m.MemberId == userId);
        if (membership is null)
        {
            _roster.Add(new TeamMembership { Id = Guid.NewGuid(), TeamId = team.Id, MemberId = userId, IsLeader = true, AddedById = actor });
            _roster.Record(Event(team, userId, actor, TeamMembershipEventType.MemberAdded));
        }
        else
        {
            if (membership.IsLeader) return;
            membership.IsLeader = true;
            membership.UpdatedAt = now;
        }
        _roster.Record(Event(team, userId, actor, TeamMembershipEventType.LeadAssigned));
    }

    private async Task RequireOrganizationAsync(Guid actor, Guid session, Guid organization)
    {
        // Validates the current session organization and active membership; a JWT alone is not access.
        if (await _access.RequireMembershipAsync(actor, session) != organization) throw new ForbiddenException();
    }

    private Task<bool> CanManageAllAsync(Guid organization, Guid actor) =>
        _access.HasRoleOrPermissionAsync(organization, actor, "Admin", PermissionNames.TeamsMembersManage);

    private async Task RequireMemberManagerAsync(Team team, Guid actor, bool canManageAll)
    {
        if (canManageAll) return;
        if (await _roster.GetCurrentAsync(team.Id, actor) is not { IsLeader: true }) throw new ForbiddenException();
    }

    private async Task<Team> RequireTeamAsync(Guid organization, Guid teamId) =>
        await _teams.GetInOrganizationAsync(organization, teamId)
        ?? throw new NotFoundException(TeamErrorCodes.TeamNotFound, "Team not found.");

    private async Task RequireActiveMembersAsync(Guid organization, IReadOnlyCollection<Guid> userIds)
    {
        var active = await _members.GetActiveMemberIdsAsync(organization, userIds);
        if (userIds.Any(id => !active.Contains(id)))
            // Same response for other-organization, inactive, removed and unknown users.
            throw new BadRequestException(TeamErrorCodes.InvalidMembers,
                "Every team member must be an active member of this organization.");
    }

    private async Task<TeamDetailsDto> DetailsAsync(Team team, Guid actor, bool canManageAll)
    {
        var roster = await _roster.GetCurrentAsync(team.Id);
        var isLead = roster.Any(m => m.MemberId == actor && m.IsLeader);
        return new TeamDetailsDto(team.Id, team.Name, team.Description, team.CreatedAt, canManageAll || isLead, canManageAll,
            roster.Select(ToDto).OrderByDescending(m => m.IsLead).ThenBy(m => m.FirstName).ThenBy(m => m.LastName).ToArray());
    }

    private async Task<TeamDetailsDto> InTransactionAsync(Func<Task<Team>> work, Func<Team, Task<TeamDetailsDto>> result)
    {
        Team team;
        // Serializable keeps the sole-lead and active-membership checks consistent with the write.
        await _unitOfWork.BeginTransactionAsync(IsolationLevel.Serializable);
        try
        {
            team = await work();
            await _unitOfWork.CommitAsync();
        }
        catch
        {
            await _unitOfWork.RollbackAsync();
            throw;
        }
        return await result(team);
    }

    private static TeamMemberDto ToDto(TeamMembership m) =>
        new(m.MemberId, m.Member.FirstName, m.Member.LastName, m.Member.Email, m.IsLeader, m.CreatedAt);

    private static TeamMembershipEvent Event(Team team, Guid user, Guid actor, TeamMembershipEventType type) =>
        new() { OrganizationId = team.OrganizationId, TeamId = team.Id, UserId = user, ActorId = actor, Type = type };
}
