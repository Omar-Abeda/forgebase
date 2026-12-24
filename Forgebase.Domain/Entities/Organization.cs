namespace Forgebase.Domain.Entities;

public class Organization : BaseEntity
{
    public required string Name { get; set; }

    public string? Description { get; set; }

    public ICollection<OrganizationMembership> OrganizationMemberships { get; set; }
        = new List<OrganizationMembership>();


    public ICollection<Team> Teams { get; set; } = new List<Team>();
}
