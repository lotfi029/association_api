using Finance.Domain.Categories;
using Finance.Domain.Enums;
using Finance.Domain.Funds;
using Finance.Domain.Settings;
using Microsoft.EntityFrameworkCore;

namespace Finance.Infrastructure.Seeding;

/// <summary>
/// F1: the two system funds (D-FIN-7), the system categories (keyed by their immutable code), two starter categories,
/// and the <c>fin.Settings</c> keys (O3, O4, O9, D-FIN-23). Runs on every boot and is idempotent: each row is added only
/// if it is missing, so a second boot changes nothing and an admin's later edits are never overwritten.
/// </summary>
internal static class FinanceSeeder
{
    private const string SettingsCategory = "Finance";

    public static async Task SeedAsync(FinanceDbContext db, CancellationToken ct)
    {
        if (!await db.Funds.AnyAsync(f => f.Kind == FundKind.General, ct))
        {
            db.Funds.Add(Fund.SeedSystem(FundKind.General, "GEN", "صندوق الخير العام", "General Charity Fund"));
        }

        if (!await db.Funds.AnyAsync(f => f.Kind == FundKind.Kitchen, ct))
        {
            db.Funds.Add(Fund.SeedSystem(FundKind.Kitchen, "KIT", "صندوق المطبخ", "Kitchen Fund"));
        }

        (string Code, string NameAr, string NameEn, CategoryDirection Direction, CategoryAppliesTo AppliesTo, bool IsSystem)[] categories =
        [
            (TransactionCategory.SystemCodes.Sponsorships, "كفالات", "Sponsorships", CategoryDirection.Income, CategoryAppliesTo.AnyFund, true),
            (TransactionCategory.SystemCodes.KitchenPurchases, "مشتريات المطبخ", "Kitchen purchases", CategoryDirection.Expense, CategoryAppliesTo.Kitchen, true),
            (TransactionCategory.SystemCodes.StorePurchases, "مشتريات المخزن", "Warehouse purchases", CategoryDirection.Expense, CategoryAppliesTo.General, true),
            (TransactionCategory.SystemCodes.ReconciliationGain, "فروق تسوية", "Reconciliation differences", CategoryDirection.Income, CategoryAppliesTo.AnyFund, true),
            (TransactionCategory.SystemCodes.ReconciliationLoss, "فروق تسوية", "Reconciliation differences", CategoryDirection.Expense, CategoryAppliesTo.AnyFund, true),
            ("DONATIONS", "تبرعات نقدية", "Money donations", CategoryDirection.Income, CategoryAppliesTo.AnyFund, false),
            ("GENERAL-EXP", "مصروفات عامة", "General expenses", CategoryDirection.Expense, CategoryAppliesTo.AnyFund, false),
        ];

        foreach ((string code, string nameAr, string nameEn, CategoryDirection direction, CategoryAppliesTo appliesTo, bool isSystem) in categories)
        {
            if (!await db.TransactionCategories.AnyAsync(c => c.Code == code, ct))
            {
                db.TransactionCategories.Add(TransactionCategory.Seed(code, nameAr, nameEn, direction, appliesTo, isSystem));
            }
        }

        (string Key, string Value, string Description)[] settings =
        [
            (FinanceSettingKeys.RequireDifferentApprover, "false",
                "O3: false lets a creator who holds the approve permission approve their own document; true requires a different approver."),
            (FinanceSettingKeys.SponsorshipGraceDays, "7",
                "D-FIN-17: days after the due date before an unpaid installment is overdue (a sponsor can override it)."),
            (FinanceSettingKeys.SponsorshipOverpaymentPolicy, "Reject",
                "O4: Reject or Credit - what happens to a payment above the remaining total (a sponsor can override it)."),
            (FinanceSettingKeys.CashDenominations, "200,100,50,20,10,5,1,0.5,0.25",
                "Cash-count denominations, comma-separated."),
            (FinanceSettingKeys.AttachmentMaxMb, "10",
                "D-FIN-23: the largest transaction attachment, in MB (Hr's contract default)."),
            (FinanceSettingKeys.AttachmentAllowedExtensions, ".pdf,.jpg,.jpeg,.png",
                "D-FIN-23: the attachment extensions allowed, comma-separated."),
        ];

        foreach ((string key, string value, string description) in settings)
        {
            if (!await db.Settings.AnyAsync(s => s.Key == key, ct))
            {
                db.Settings.Add(Setting.Seed(key, value, SettingsCategory, description));
            }
        }

        await db.SaveChangesAsync(ct);
    }
}
