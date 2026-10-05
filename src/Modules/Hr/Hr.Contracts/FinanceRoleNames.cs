namespace Hr.Contracts;

/// <summary>The Finance roles (D-FIN-24, and rev. 2's LoansOfficer) - declared in <c>Hr.Contracts</c> alongside <see cref="KitchenRoleNames"/>
/// for the same reason: role naming and creation are Identity's concern (Association's D4). Only
/// <c>Hr.Infrastructure.Seeding.FinanceRoleSeeder</c> uses them.</summary>
public static class FinanceRoleNames
{
    public const string Accountant = "Accountant";
    public const string FinanceManager = "FinanceManager";

    /// <summary>Rev. 2 (D-R2-17): «مسؤول القروض» - Loans View/Manage/Collect only. No AllFunds: the Finance Manager
    /// grants FundAccess to the loan fund.</summary>
    public const string LoansOfficer = "LoansOfficer";
}
