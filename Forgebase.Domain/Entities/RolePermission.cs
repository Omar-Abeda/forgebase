namespace Forgebase.Domain.Entities;

public class RolePermission
{
    public Guid Id { get; set; }
    public Guid? OrganizationId { get; set; }
    public Guid RoleId { get; set; }
    public Role Role { get; set; } = null!;
    public Guid PermissionId { get; set; }
    public Permission Permission { get; set; } = null!;
}
