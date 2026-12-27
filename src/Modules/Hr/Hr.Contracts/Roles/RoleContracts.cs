using BuildingBlocks.Messaging;

namespace Hr.Contracts.Roles;

/// <summary>RR: <paramref name="IsDefault"/> - one of the 15 default roles. <paramref name="Area"/> (a <see cref="RoleAreas"/>
/// value) and <paramref name="MatchesDefault"/> (it still holds exactly its default permissions) are null for any other role.
/// <paramref name="PermissionCount"/> counts what the role can do: its permissions and those they imply.</summary>
public sealed record RoleSummary(
    Guid Id,
    string Name,
    string? NameAr,
    string? Description,
    bool IsSystemRole,
    string? Area,
    bool IsDefault,
    bool? MatchesDefault,
    int MemberCount,
    int PermissionCount);

/// <summary><paramref name="Permissions"/> is what the role was given; <paramref name="EffectivePermissions"/> adds the ones
/// those imply.</summary>
public sealed record RoleDetail(
    Guid Id,
    string Name,
    string? NameAr,
    string? Description,
    bool IsSystemRole,
    IReadOnlyList<string> Permissions,
    string? Area,
    bool IsDefault,
    bool? MatchesDefault,
    IReadOnlyList<string> EffectivePermissions);

/// <summary>Employment status is spelled out as a string, not the domain enum - <c>Hr.Domain</c>
/// is internal and this contract is public. <paramref name="MayOpen"/>: the reader may open the person's file
/// (<c>GET /api/employees/{id}</c> answers them) - a role's members are org-wide, a person's file is not.</summary>
public sealed record RoleMember(
    Guid EmployeeId,
    string EmployeeNumber,
    string FirstNameAr,
    string LastNameAr,
    string EmploymentStatus,
    bool HasSystemAccess,
    string DepartmentNameAr,
    bool MayOpen);

public sealed record GetRolesQuery : IQuery<IReadOnlyList<RoleSummary>>;

public sealed record GetRoleQuery(Guid RoleId) : IQuery<RoleDetail>;

public sealed record GetRoleMembersQuery(Guid RoleId) : IQuery<IReadOnlyList<RoleMember>>;

/// <summary>The inverse of <see cref="GetRoleMembersQuery"/> - gated on
/// <c>HR.Employees.AssignRoles</c>, not <c>Identity.Roles.View</c>, matching the source: this is
/// part of the employee-detail role-assignment surface, not the roles-administration screen.</summary>
public sealed record GetEmployeeRolesQuery(Guid EmployeeId) : IQuery<IReadOnlyList<RoleSummary>>;

/// <summary>FR-ROL-002: a created role always starts with an empty permission set - permissions
/// are attached afterward via <see cref="SetRolePermissionsCommand"/>. Matches the source
/// exactly, not the FR text's looser phrasing (CLAUDE.md: code wins).</summary>
public sealed record CreateRoleCommand(string Name, string? NameAr, string? Description) : ICommand<Guid>;

public sealed record UpdateRoleCommand(Guid RoleId, string Name, string? NameAr, string? Description) : ICommand;

public sealed record DeleteRoleCommand(Guid RoleId) : ICommand;

public sealed record SetRolePermissionsCommand(Guid RoleId, IReadOnlyList<string> Permissions) : ICommand;

/// <summary>RR: puts a default role's permissions back to its definition. 404 for a role that is not a default one.</summary>
public sealed record RestoreRoleDefaultsCommand(Guid RoleId) : ICommand;

public sealed record AssignRoleCommand(Guid EmployeeId, Guid RoleId) : ICommand;

public sealed record RemoveRoleCommand(Guid EmployeeId, Guid RoleId) : ICommand;
