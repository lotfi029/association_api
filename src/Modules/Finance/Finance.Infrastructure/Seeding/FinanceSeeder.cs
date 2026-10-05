using Finance.Domain.Assets;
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

        // Rev. 2 (D-R2-8): the one interest-free loan fund.
        if (!await db.Funds.AnyAsync(f => f.Kind == FundKind.Loan, ct))
        {
            db.Funds.Add(Fund.SeedSystem(FundKind.Loan, "LOAN", "صندوق القرض الحسن", "Interest-free Loan Fund"));
        }

        (string Code, string NameAr, string NameEn, CategoryDirection Direction, CategoryAppliesTo AppliesTo, bool IsSystem, CategoryKind Kind)[] categories =
        [
            (TransactionCategory.SystemCodes.Sponsorships, "كفالات", "Sponsorships", CategoryDirection.Income, CategoryAppliesTo.AnyFund, true, CategoryKind.Normal),
            (TransactionCategory.SystemCodes.KitchenPurchases, "مشتريات المطبخ", "Kitchen purchases", CategoryDirection.Expense, CategoryAppliesTo.Kitchen, true, CategoryKind.Normal),
            (TransactionCategory.SystemCodes.StorePurchases, "مشتريات المخزن", "Warehouse purchases", CategoryDirection.Expense, CategoryAppliesTo.General, true, CategoryKind.Normal),
            (TransactionCategory.SystemCodes.ReconciliationGain, "فروق تسوية", "Reconciliation differences", CategoryDirection.Income, CategoryAppliesTo.AnyFund, true, CategoryKind.Normal),
            (TransactionCategory.SystemCodes.ReconciliationLoss, "فروق تسوية", "Reconciliation differences", CategoryDirection.Expense, CategoryAppliesTo.AnyFund, true, CategoryKind.Normal),
            ("DONATIONS", "تبرعات نقدية", "Money donations", CategoryDirection.Income, CategoryAppliesTo.AnyFund, false, CategoryKind.Normal),
            ("GENERAL-EXP", "مصروفات عامة", "General expenses", CategoryDirection.Expense, CategoryAppliesTo.AnyFund, false, CategoryKind.Normal),

            // Rev. 2 (D-R2-9).
            (TransactionCategory.SystemCodes.LoanPayout, "صرف قرض حسن", "Interest-free loan payout", CategoryDirection.Expense, CategoryAppliesTo.Loan, true, CategoryKind.LoanPayout),
            (TransactionCategory.SystemCodes.LoanRepayment, "سداد قرض حسن", "Interest-free loan repayment", CategoryDirection.Income, CategoryAppliesTo.Loan, true, CategoryKind.LoanRepayment),
            (TransactionCategory.SystemCodes.LoanDonations, "تبرعات للقرض الحسن", "Donations to the loan fund", CategoryDirection.Income, CategoryAppliesTo.Loan, true, CategoryKind.Normal),
            (TransactionCategory.SystemCodes.AssetPurchase, "شراء أصل", "Asset purchase", CategoryDirection.Expense, CategoryAppliesTo.AnyFund, true, CategoryKind.AssetPurchase),
            (TransactionCategory.SystemCodes.AssetSale, "بيع أصول", "Asset sale", CategoryDirection.Income, CategoryAppliesTo.AnyFund, true, CategoryKind.Normal),
            (TransactionCategory.SystemCodes.Payroll, "الرواتب والأجور", "Salaries and wages", CategoryDirection.Expense, CategoryAppliesTo.AnyFund, true, CategoryKind.Payroll),
            (TransactionCategory.SystemCodes.PayrollInsurance, "حصة الجمعية في التأمينات", "Employer insurance share", CategoryDirection.Expense, CategoryAppliesTo.AnyFund, true, CategoryKind.Payroll),
            (TransactionCategory.SystemCodes.SettlePay, "سداد مستحقات", "Payment of amounts owed", CategoryDirection.Expense, CategoryAppliesTo.AnyFund, true, CategoryKind.Settlement),
            (TransactionCategory.SystemCodes.SettleCollect, "تحصيل مستحقات", "Collection of amounts owed to us", CategoryDirection.Income, CategoryAppliesTo.AnyFund, true, CategoryKind.Settlement),
            (TransactionCategory.SystemCodes.WriteOff, "إعفاءات وديون معدومة", "Write-offs and bad debts", CategoryDirection.Expense, CategoryAppliesTo.AnyFund, true, CategoryKind.Normal),
        ];

        foreach ((string code, string nameAr, string nameEn, CategoryDirection direction, CategoryAppliesTo appliesTo, bool isSystem, CategoryKind kind) in categories)
        {
            if (await db.TransactionCategories.AnyAsync(c => c.Code == code, ct))
            {
                continue;
            }

            // Rev. 2: a hand-made category with the same name and direction (e.g. «الرواتب والأجور») is adopted, never
            // duplicated - the (Direction, NameAr) index would refuse a second row anyway.
            TransactionCategory? sameName = await db.TransactionCategories
                .FirstOrDefaultAsync(c => c.Direction == direction && c.NameAr == nameAr && !c.IsSystem, ct);
            if (sameName is not null)
            {
                sameName.AdoptAsSystem(code, appliesTo, kind);
                continue;
            }

            db.TransactionCategories.Add(TransactionCategory.Seed(code, nameAr, nameEn, direction, appliesTo, isSystem, kind));
        }

        // Rev. 2 (SR-7.1, Q-A1): asset categories with their default useful life (0 = never depreciated).
        (string NameAr, int Life)[] assetCategories =
        [
            ("أجهزة كمبيوتر", 3), ("أثاث", 5), ("أجهزة ومعدات", 5), ("معدات مطبخ", 5), ("سيارات", 5), ("مبانٍ", 20), ("أراضٍ", 0),
        ];

        foreach ((string nameAr, int life) in assetCategories)
        {
            if (!await db.AssetCategories.AnyAsync(c => c.NameAr == nameAr, ct))
            {
                db.AssetCategories.Add(AssetCategory.Create(nameAr, life));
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
            (FinanceSettingKeys.LoansDaysToExecution, "0",
                "Rev. 2 (SR-5.1): days from registration to the execution date of a new loan."),
            (FinanceSettingKeys.LoansLateGraceDays, "5",
                "Rev. 2 (SR-5.1): grace days before a loan installment counts as late (applies to every loan on read)."),
            (FinanceSettingKeys.AssetsMinValue, "5000",
                "Rev. 2 (SR-7.3): the smallest cost of a fixed asset; anything cheaper is an ordinary expense."),
            (FinanceSettingKeys.EntriesOpeningBalancesUntil, FinanceSettingKeys.NoDate,
                "Rev. 2: the last date an opening-balance entry (E4) may carry; (none) refuses every E4."),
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
