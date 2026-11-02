namespace Forgebase.Domain.Entities;

public class Invitation : BaseEntity
{
    public Guid UserId { get; private set; }

    public User User { get; set; } = null!;

    public DateTime ExpiresAt { get; private set; }

    public bool IsUsed {get; set;} = false;

    public Invitation(Guid userId)
    {
        UserId = userId;
        ExpiresAt = CreatedAt.AddHours(24);
    }
}
