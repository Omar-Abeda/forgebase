using Forgebase.Domain.Entities;

public class OrganizationMembership: BaseEntity
{
    public Guid OrganizationId {get; set;}

    public Organization Organization {get; set;} = null!;

    public Guid OrgUserId {get; set;}

    public User OrgUser {get; set;} = null!;

    public bool IsOwner {get; set;}

    public OrganizationMembershipStatusEnum Status {get; set;}

    public DateTime? SuspendedAt {get; set;}
}