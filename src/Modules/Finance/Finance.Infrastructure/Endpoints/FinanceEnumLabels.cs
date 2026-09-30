using System.Collections.Frozen;
using Finance.Domain.Enums;

namespace Finance.Infrastructure.Endpoints;

/// <summary>
/// CSV-1. The one Arabic label table for the Finance enum values a file shows a person (<see cref="FinanceReportCsv"/>):
/// transaction type and status, account type, payment method, sponsorship status, reconciliation kind and status,
/// overpayment policy, and the ledger entry type and category direction the statements write. The report contracts carry
/// the enum names (JSON keeps them); a CSV cell maps them here. Unknown or empty names pass through unchanged.
/// Twin of association_web <c>src/app/util/enum-labels.ts</c> (the words are copied from it verbatim) and of Kitchen's
/// <c>KitchenCsvLabels</c> - an Arabic label change updates both repos.
/// </summary>
internal static class FinanceEnumLabels
{
    private static readonly FrozenDictionary<Enum, string> Labels = new Dictionary<Enum, string>
    {
        // transactionType
        [TransactionType.Income] = "إيراد",
        [TransactionType.Expense] = "مصروف",
        [TransactionType.Transfer] = "تحويل",
        [TransactionType.Adjustment] = "تسوية",
        [TransactionType.Reversal] = "عكس",
        // transactionStatus
        [TransactionStatus.Draft] = "مسودة",
        [TransactionStatus.PendingApproval] = "بانتظار الاعتماد",
        [TransactionStatus.Approved] = "معتمد",
        [TransactionStatus.Rejected] = "مرفوض",
        [TransactionStatus.Cancelled] = "ملغي",
        // accountType
        [AccountType.Cash] = "خزينة نقدية",
        [AccountType.Bank] = "حساب بنكي",
        // paymentMethod
        [PaymentMethod.Cash] = "نقدًا",
        [PaymentMethod.BankTransfer] = "تحويل بنكي",
        [PaymentMethod.Cheque] = "شيك",
        [PaymentMethod.Card] = "بطاقة",
        [PaymentMethod.MobileWallet] = "محفظة / إنستاباي",
        // sponsorshipStatus
        [SponsorshipStatus.Draft] = "مسودة",
        [SponsorshipStatus.Active] = "نشطة",
        [SponsorshipStatus.Suspended] = "موقوفة",
        [SponsorshipStatus.Completed] = "مكتملة",
        [SponsorshipStatus.Cancelled] = "ملغاة",
        // reconciliationKind
        [ReconciliationKind.CashCount] = "جرد نقدية",
        [ReconciliationKind.BankStatement] = "كشف حساب بنكي",
        // reconciliationStatus
        [ReconciliationStatus.Draft] = "مسودة",
        [ReconciliationStatus.PendingApproval] = "بانتظار الاعتماد",
        [ReconciliationStatus.Approved] = "معتمدة",
        [ReconciliationStatus.Cancelled] = "ملغاة",
        // overpaymentPolicy
        [OverpaymentPolicy.Reject] = "رفض الزيادة",
        [OverpaymentPolicy.Credit] = "رصيد دائن للكافل",
        // ledgerEntryType
        [LedgerEntryType.Opening] = "رصيد افتتاحي",
        [LedgerEntryType.Income] = "إيراد",
        [LedgerEntryType.Expense] = "مصروف",
        [LedgerEntryType.TransferOut] = "تحويل صادر",
        [LedgerEntryType.TransferIn] = "تحويل وارد",
        [LedgerEntryType.AdjustmentIn] = "تسوية بالزيادة",
        [LedgerEntryType.AdjustmentOut] = "تسوية بالعجز",
        [LedgerEntryType.ReversalIn] = "عكس (وارد)",
        [LedgerEntryType.ReversalOut] = "عكس (صادر)",
        // categoryDirection
        [CategoryDirection.Income] = "إيراد",
        [CategoryDirection.Expense] = "مصروف",
    }.ToFrozenDictionary();

    /// <summary>The Arabic label of the <typeparamref name="TEnum"/> value named <paramref name="name"/>, or the name itself
    /// when it is not a defined value.</summary>
    public static string? Ar<TEnum>(string? name)
        where TEnum : struct, Enum =>
        name is not null && Enum.TryParse(name, ignoreCase: false, out TEnum value) && Enum.IsDefined(value)
            && Labels.TryGetValue(value, out string? label)
            ? label
            : name;
}
