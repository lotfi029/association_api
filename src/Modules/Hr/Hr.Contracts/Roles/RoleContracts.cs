using BuildingBlocks.Messaging;

namespace Hr.Contracts.Roles;

/// <summary>RR: <paramref name="IsDefault"/> - one of the 15 default roles. <paramref name="Area"/> (a <see cref="RoleAreas"/>
/// value) and <paramref name="MatchesDefault"/> (it still allows exactly what its default permissions allow, implied ones
/// counted) are null for any other role.
/// <paramref name="PermissionCount"/> counts what the role can do: its permissions and those they imply.
/// <paramref name="MayGive"/>: the reader may give this role to a person and take it from one - the answer of the guard those
/// two routes run on the role. Without <c>Identity.Roles.AssignPermissions</c> it is true only for a default role whose
/// permissions the reader all holds, never for a role the association added. Whether that person may be given one is
/// <c>EmployeeDetail.MayManage</c> and <c>CanHoldRoles</c>, and nobody changes their own roles.</summary>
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
    int PermissionCount,
    bool MayGive);

/// <summary><paramref name="Permissions"/> is what the role was given; <paramref name="EffectivePermissions"/> adds the ones
/// those imply. <paramref name="DefaultPermissions"/>: for a default role, the list <see cref="RestoreRoleDefaultsCommand"/>
/// sets, as given; null for a role the association added. <paramref name="Version"/>: an opaque text, never empty, that changes
/// with the name, the description and the permissions. A save sends it back in <c>If-Match</c>
/// (<see cref="SetRolePermissionsCommand"/>).</summary>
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
    IReadOnlyList<string> EffectivePermissions,
    IReadOnlyList<string>? DefaultPermissions,
    string Version);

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

/// <summary>What a role changes for one person, by what they can really do now: implied permissions, their other roles and
/// their exceptions counted. <paramref name="IsHeld"/>: <paramref name="Permissions"/> is what removing the role takes away;
/// otherwise it is what giving the role adds. Empty: nothing changes.</summary>
public sealed record RoleEffect(bool IsHeld, IReadOnlyList<RoleEffectPermission> Permissions);

public sealed record RoleEffectPermission(string Permission, string Module, string LabelAr);

/// <summary>Gated on <c>HR.Employees.AssignRoles</c>, like <see cref="GetEmployeeRolesQuery"/>.</summary>
public sealed record GetRoleEffectQuery(Guid EmployeeId, Guid RoleId) : IQuery<RoleEffect>;

/// <summary>FR-ROL-002: a created role always starts with an empty permission set - permissions
/// are attached afterward via <see cref="SetRolePermissionsCommand"/>. Matches the source
/// exactly, not the FR text's looser phrasing (CLAUDE.md: code wins).</summary>
public sealed record CreateRoleCommand(string Name, string? NameAr, string? Description) : ICommand<CreatedRole>;

/// <summary><paramref name="Version"/>: the new role's <see cref="RoleDetail.Version"/>, so the first save can name it without
/// reading the role, and a change made in between is not replaced (association_docs#275).</summary>
public sealed record CreatedRole(Guid Id, string Version);

/// <summary><paramref name="ExpectedVersion"/> and the answer: as in <see cref="SetRolePermissionsCommand"/>.</summary>
public sealed record UpdateRoleCommand(
    Guid RoleId, string Name, string? NameAr, string? Description, string? ExpectedVersion = null) : ICommand<string>;

public sealed record DeleteRoleCommand(Guid RoleId) : ICommand;

/// <summary><paramref name="Permissions"/> replaces the role's whole set. <paramref name="ExpectedVersion"/>
/// (association_docs#265): the <see cref="RoleDetail.Version"/> the save was made from. If the role changed since, 409
/// <c>Role.Stale</c> and nothing is saved. Null: no check, the save replaces whatever is there, as it did before #265 - kept
/// because this API can be live a little before the web that sends the version, which then always does. Answers the version after
/// the save.</summary>
public sealed record SetRolePermissionsCommand(
    Guid RoleId, IReadOnlyList<string> Permissions, string? ExpectedVersion = null) : ICommand<string>;

/// <summary>RR: puts a default role's permissions back to its definition. 404 for a role that is not a default one.
/// <paramref name="ExpectedVersion"/> and the answer: as in <see cref="SetRolePermissionsCommand"/>.</summary>
public sealed record RestoreRoleDefaultsCommand(Guid RoleId, string? ExpectedVersion = null) : ICommand<string>;

public sealed record AssignRoleCommand(Guid EmployeeId, Guid RoleId) : ICommand;

public sealed record RemoveRoleCommand(Guid EmployeeId, Guid RoleId) : ICommand;
