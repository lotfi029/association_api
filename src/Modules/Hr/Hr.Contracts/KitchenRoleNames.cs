namespace Hr.Contracts;

/// <summary>The two Kitchen roles (D-KIT-13/plan §4) - declared in <c>Hr.Contracts</c> alongside
/// <see cref="SystemRoleNames"/>/<see cref="InventoryRoleNames"/>, for the identical reason: role
/// naming/creation is Identity's own concern (Association's D4), not because Kitchen has any
/// dependency here. Kitchen never references these constants, only
/// <c>Hr.Infrastructure.Seeding.KitchenRoleSeeder</c> does.</summary>
public static class KitchenRoleNames
{
    public const string KitchenManager = "KitchenManager";
    public const string Cook = "Cook";
}
