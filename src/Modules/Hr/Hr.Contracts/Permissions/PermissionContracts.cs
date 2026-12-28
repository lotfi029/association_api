using BuildingBlocks.Messaging;

namespace Hr.Contracts.Permissions;

public sealed record PermissionCatalogEntry(
    string Permission,
    string Module,
    string Entity,
    string Action,
    string LabelAr,
    bool IsDangerous,
    string? ImpliedBy);

/// <summary><paramref name="IsGranted"/> is the effective answer; <paramref name="OverrideState"/>
/// (a string - "Inherited"/"Granted"/"Denied", <c>Hr.Domain</c>'s enum is internal) plus
/// <paramref name="GrantingRoles"/>/<paramref name="ExpiresAt"/>/<paramref name="IsLapsed"/> is how
/// it got there - together, the same fields Association's AM.11 screen combines into its six
/// displayed states (inherited-granted, inherited-none, explicit grant, explicit grant-temporary,
/// explicit deny, lapsed). There is no single six-member enum in the source either; the display
/// state is derived from these fields, not stored as one.
/// <para><paramref name="Reason"/> and <paramref name="MadeByNameAr"/> (association_docs#180) are the exception's own: why
/// it was made, and the Arabic name of who made it or last changed it. Null when there is no exception ("Inherited"); one
/// that has ended (<paramref name="IsLapsed"/>) keeps both.</para>
/// <para><paramref name="GrantingRoleNamesAr"/> (association_docs#181) are the Arabic names of
/// <paramref name="GrantingRoles"/>, in the same order; a role without one keeps its name.</para></summary>
public sealed record PermissionSource(
    string Permission,
    bool IsGranted,
    string OverrideState,
    IReadOnlyList<string> GrantingRoles,
    DateTimeOffset? ExpiresAt,
    bool IsLapsed,
    string? Reason,
    string? MadeByNameAr,
    IReadOnlyList<string> GrantingRoleNamesAr);

public sealed record PermissionMap(Guid EmployeeId, IReadOnlyList<PermissionSource> Permissions);

/// <summary><paramref name="ExplanationKey"/> is a resource/localization key ("why" tooltip text),
/// not pre-localized text - matches this project's own Arabic-first convention
/// (<c>Error.Code</c>), and matches the source's own reasoning exactly (its comment: the layer
/// that computes this cannot reach a localizer).</summary>
public sealed record PermissionExplanation(
    string Permission,
    bool IsGranted,
    string OverrideState,
    bool IsLapsed,
    IReadOnlyList<string> GrantingRoles,
    string ExplanationKey);

public sealed record EmployeePickerEntry(
    Guid EmployeeId, string EmployeeNumber, string FirstNameAr, string LastNameAr);

/// <summary><paramref name="EmployeeNameAr"/> is whose exception it is and <paramref name="Reason"/> why it was made
/// (association_docs#180), so the notice needs no second read.</summary>
public sealed record ExpiringOverride(
    Guid EmployeeId, string Permission, bool IsGranted, DateTimeOffset ExpiresAt, string EmployeeNameAr, string? Reason);

public sealed record GetPermissionCatalogQuery : IQuery<IReadOnlyList<PermissionCatalogEntry>>;

public sealed record GetPermissionMapQuery(Guid EmployeeId) : IQuery<PermissionMap>;

public sealed record ExplainPermissionQuery(Guid EmployeeId, string Permission) : IQuery<PermissionExplanation>;

/// <summary>"Minimal read-only employee name list for the target picker" (source's own words) -
/// gated the same as every other Permissions operation, not a general employee-listing feature
/// (that is H11's `GetList`, which does not exist yet).</summary>
public sealed record GetEmployeePermissionPickerQuery : IQuery<IReadOnlyList<EmployeePickerEntry>>;

public sealed record GetExpiringOverridesQuery : IQuery<IReadOnlyList<ExpiringOverride>>;

public sealed record GrantOverrideCommand(Guid EmployeeId, string Permission, string Reason, DateTimeOffset? ExpiresAt) : ICommand;

public sealed record DenyOverrideCommand(Guid EmployeeId, string Permission, string Reason, DateTimeOffset? ExpiresAt) : ICommand;

public sealed record ResetOverrideCommand(Guid EmployeeId, string Permission) : ICommand;

/// <summary><paramref name="State"/> is "Granted", "Denied", or "Reset" (back to inherited).</summary>
public sealed record OverrideBatchItem(string Permission, string State, DateTimeOffset? ExpiresAt);

/// <summary>One screenful of changes, one transaction, one reason (FR-ROL-008: even an all-reset
/// batch is a change and needs one) - matches the source exactly, not a reason per item.</summary>
public sealed record ApplyOverrideBatchCommand(Guid EmployeeId, string Reason, IReadOnlyList<OverrideBatchItem> Items) : ICommand;
