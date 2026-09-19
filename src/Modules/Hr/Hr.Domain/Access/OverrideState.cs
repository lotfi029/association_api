namespace Hr.Domain.Access;

/// <summary>Where a permission's current answer for one employee comes from. Ported from
/// Association's own <c>Hr.Application.Access.OverrideState</c> into <c>Hr.Domain</c> instead -
/// this port has no equivalent "Application-layer enum with no DbContext dependency" seam; it
/// belongs with <see cref="PermissionEvaluator"/>, the other pure evaluation type that reasons
/// about it.</summary>
internal enum OverrideState
{
    Inherited,
    Granted,
    Denied,
}
