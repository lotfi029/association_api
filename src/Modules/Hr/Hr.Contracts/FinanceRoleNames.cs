namespace Hr.Contracts;

/// <summary>The two Finance roles (D-FIN-24) - declared in <c>Hr.Contracts</c> alongside <see cref="KitchenRoleNames"/>
/// for the same reason: role naming and creation are Identity's concern (Association's D4). Only
/// <c>Hr.Infrastructure.Seeding.FinanceRoleSeeder</c> uses them.</summary>
public static class FinanceRoleNames
{
    public const string Accountant = "Accountant";
    public const string FinanceManager = "FinanceManager";
}
