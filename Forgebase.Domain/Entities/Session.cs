namespace Forgebase.Domain.Entities;

public class Session : BaseEntity
{
    public Guid UserId { get; set; }
    public Guid? OrganizationId {get; set;}
    public User User { get; set; } = null!;
    public required string RefreshTokenHash { get; set; }
    public DateTime ExpiresAtUtc { get; set; }
    public DateTime? RevokedAtUtc { get; set; }
    public DateTime LastSeenAtUtc { get; set; } = DateTime.UtcNow;
}
