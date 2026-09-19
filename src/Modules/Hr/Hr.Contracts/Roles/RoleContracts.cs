using BuildingBlocks.Messaging;

namespace Hr.Contracts.Roles;

public sealed record RoleSummary(Guid Id, string Name, string? NameAr, string? Description, bool IsSystemRole);

public sealed record RoleDetail(
    Guid Id,
    string Name,
    string? NameAr,
    string? Description,
    bool IsSystemRole,
    IReadOnlyList<string> Permissions);

/// <summary>Employment status is spelled out as a string, not the domain enum - <c>Hr.Domain</c>
/// is internal and this contract is public.</summary>
public sealed record RoleMember(
    Guid EmployeeId,
    string EmployeeNumber,
    string FirstNameAr,
    string LastNameAr,
    string? FirstNameEn,
    string? LastNameEn,
    string EmploymentStatus,
    bool HasSystemAccess);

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

public sealed record AssignRoleCommand(Guid EmployeeId, Guid RoleId) : ICommand;

public sealed record RemoveRoleCommand(Guid EmployeeId, Guid RoleId) : ICommand;
