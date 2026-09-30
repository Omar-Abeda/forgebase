namespace Forgebase.Domain.Entities;

public class Organization: BaseEntity
{
    public required string Name { get; set; }
    
    public required string Slug { get; set; }
    
    public string? Description { get; set; }
    
    public Guid OwnerId { get; set; }

    public User Owner { get; set; } = null!;

    public ICollection<User> Users { get; set; } = new List<User>();
}