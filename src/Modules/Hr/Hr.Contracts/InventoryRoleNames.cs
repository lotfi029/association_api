namespace Hr.Contracts;

/// <summary>The two non-system, freely-editable Inventory starting-point roles (FR-PER-INV-003,
/// N9's seeder) - declared in <c>Hr.Contracts</c> alongside <see cref="SystemRoleNames"/> because
/// role naming/creation is Identity's own concern (Association's D4: one module owns both HR and
/// Identity), not because Inventory has any dependency here - Inventory never references these
/// constants, only <c>Hr.Infrastructure.Seeding.RoleSeeder</c>/<c>RoleClaimSeeder</c> do.</summary>
public static class InventoryRoleNames
{
    public const string Storekeeper = "Storekeeper";
    public const string InventoryManager = "InventoryManager";
}
