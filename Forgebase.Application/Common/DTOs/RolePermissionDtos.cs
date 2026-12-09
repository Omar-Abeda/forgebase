using System.ComponentModel.DataAnnotations;

public class SaveRoleDto
{
    [Required, StringLength(100)]
    public string Name { get; set; } = string.Empty;
    [StringLength(500)]
    public string? Description { get; set; }
    [Required, MaxLength(100)]
    public List<Guid> PermissionIds { get; set; } = new();
}

public class AssignRolesDto
{
    [Required, MaxLength(100)]
    public List<Guid> RoleIds { get; set; } = new();
}

public class AssignPermissionsDto
{
    [Required, MaxLength(100)]
    public List<Guid> PermissionIds { get; set; } = new();
}

public record RoleDto(Guid Id, Guid? OrganizationId, string Name, string? Description, IReadOnlyList<Guid> PermissionIds);
public record PermissionDto(Guid Id, string Name, string Description);

public record OrganizationMemberDto(Guid Id, string FirstName, string LastName, string Email, bool IsOwner);
