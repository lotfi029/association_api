namespace Kitchen.Contracts;

/// <summary>
/// The signed-in employee's kitchen scope, as seen by a handler. KST (owner, 2026-12-03): kitchen staff were removed -
/// whoever holds a kitchen permission works in EVERY kitchen, so this scope is always "all kitchens". The type is kept
/// so the scope gates (<c>ApplyKitchenScope</c>, <c>KitchenScopeGuard</c>) keep one shape and AMS0002 still sees them;
/// the route permission is the only access check. Implemented as <c>KitchenContext</c> in <c>Kitchen.Infrastructure</c>.
/// </summary>
public interface IKitchenContext
{
}
