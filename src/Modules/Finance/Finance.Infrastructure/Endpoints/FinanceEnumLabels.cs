using System.Collections.Frozen;
using Finance.Contracts.Parties;
using Finance.Domain.Enums;
using Finance.Domain.Parties;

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
        // reconciliationKind
        [ReconciliationKind.CashCount] = "جرد نقدية",
        [ReconciliationKind.BankStatement] = "كشف حساب بنكي",
        // reconciliationStatus
        [ReconciliationStatus.Draft] = "مسودة",
        [ReconciliationStatus.PendingApproval] = "بانتظار الاعتماد",
        [ReconciliationStatus.Approved] = "معتمدة",
        [ReconciliationStatus.Cancelled] = "ملغاة",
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
        // rev. 2 (R1) - fundKind
        [FundKind.General] = "عام",
        [FundKind.Kitchen] = "المطبخ",
        [FundKind.Other] = "آخر",
        [FundKind.Loan] = "القرض الحسن",
        // categoryAppliesTo
        [CategoryAppliesTo.AnyFund] = "أي صندوق",
        [CategoryAppliesTo.General] = "الصندوق العام",
        [CategoryAppliesTo.Kitchen] = "صندوق المطبخ",
        [CategoryAppliesTo.Loan] = "صندوق القرض الحسن",
        // categoryKind
        [CategoryKind.Normal] = "عادي",
        [CategoryKind.LoanPayout] = "صرف قرض",
        [CategoryKind.LoanRepayment] = "سداد قرض",
        [CategoryKind.AssetPurchase] = "شراء أصل",
        [CategoryKind.Payroll] = "رواتب",
        [CategoryKind.Settlement] = "سداد مستحقات",
        // loanStatus (stored lifecycle)
        [LoanStatus.Draft] = "مسودة",
        [LoanStatus.AwaitingApproval] = "بانتظار موافقة المدير",
        [LoanStatus.PayoutPending] = "بانتظار اعتماد الصرف",
        [LoanStatus.Active] = "نشط",
        [LoanStatus.Paid] = "مسدد",
        [LoanStatus.WrittenOff] = "معفى",
        [LoanStatus.Cancelled] = "ملغي",
        // loanDisplayStatus (the sheet's status)
        [LoanDisplayStatus.NotStarted] = "لم يبدأ",
        [LoanDisplayStatus.Regular] = "منتظم",
        [LoanDisplayStatus.Late] = "متأخر",
        [LoanDisplayStatus.Paid] = "مسدد بالكامل",
        [LoanDisplayStatus.WrittenOff] = "معفى",
        [LoanDisplayStatus.Cancelled] = "ملغي",
        // contactReason / contactOutcome
        [ContactReason.Overdue] = "متأخر",
        [ContactReason.DueThisMonth] = "مستحق هذا الشهر",
        [ContactReason.EndingSoon] = "ينتهي قريبًا",
        [ContactReason.Other] = "أخرى",
        [ContactOutcome.Promised] = "وعد بالسداد",
        [ContactOutcome.NoAnswer] = "لا يرد",
        [ContactOutcome.AlreadyPaid] = "سدد بالفعل",
        [ContactOutcome.TravellingOrIll] = "مسافر / مريض",
        [ContactOutcome.Refuses] = "يرفض",
        [ContactOutcome.WillRenew] = "سيجدد",
        [ContactOutcome.WillStop] = "سيتوقف",
        // entryTemplate / entryPlace / entryStatus
        [EntryTemplate.Bill] = "فاتورة لم تُدفع",
        [EntryTemplate.OwedToUs] = "مبلغ مستحق لنا",
        [EntryTemplate.Retype] = "تصحيح نوع عملية",
        [EntryTemplate.Opening] = "أرصدة البداية",
        [EntryTemplate.Forgive] = "إعفاء",
        [EntryTemplate.Free] = "تسوية حرة",
        [EntryTemplate.Payroll] = "مستحقات الرواتب",
        [EntryPlace.ExpenseType] = "نوع صرف",
        [EntryPlace.IncomeType] = "نوع وارد",
        [EntryPlace.WeOwe] = "مستحقات علينا",
        [EntryPlace.OwedToUs] = "مستحقات لنا",
        [EntryPlace.Assets] = "الأصول الثابتة",
        [EntryPlace.Loans] = "قروض لدى المستفيدين",
        [EntryPlace.Opening] = "أرصدة البداية",
        [EntryStatus.Draft] = "مسودة",
        [EntryStatus.Pending] = "بانتظار الاعتماد",
        [EntryStatus.Approved] = "معتمدة",
        [EntryStatus.Rejected] = "مرفوضة",
        [EntryStatus.Cancelled] = "ملغاة",
        [EntryStatus.Reversed] = "معكوسة",
        // assetSource / assetStatus / disposalType
        [AssetSource.Purchase] = "شراء",
        [AssetSource.InKind] = "تبرع عيني",
        [AssetSource.Opening] = "رصيد افتتاحي",
        [AssetStatus.Active] = "قائم",
        [AssetStatus.Disposed] = "مستبعد",
        [DisposalType.Sold] = "بيع",
        [DisposalType.Scrapped] = "تكهين",
        [DisposalType.Donated] = "تبرع",
        [DisposalType.Lost] = "فقد",
        // payrollStatus
        [PayrollStatus.Draft] = "مسودة",
        [PayrollStatus.Posted] = "مرحّل",
        [PayrollStatus.Reversed] = "معكوس",
        // PTY P5: partyType / partyLedgerKind - the words of association_docs modules/finance/party-accounts/05-web.md «Labels», the web twins
        // in enum-labels.ts (P6); partyStatus / partyDirection are new words, added to the web in P6 too.
        [PartyType.Sponsor] = "كفيل",
        [PartyType.Family] = "أسرة",
        [PartyType.Association] = "الجمعية",
        [PartyLedgerKind.Payment] = "دفعة كفالة",
        [PartyLedgerKind.Donation] = "تبرع",
        [PartyLedgerKind.GeneralIncome] = "إيراد عام",
        [PartyLedgerKind.Spending] = "صرف",
        [PartyLedgerKind.Received] = "استلم",
        [PartyLedgerKind.Loan] = "قرض",
        [PartyLedgerKind.LoanRepaid] = "سداد قرض",
        [PartyLedgerKind.ChargedForOther] = "صرف عن غيره",
        [PartyLedgerKind.Move] = "نقل بين الجيوب",
        [PartyLedgerKind.Reversal] = "عكس",
        [PartyStatus.Active] = "نشط",
        [PartyStatus.Closed] = "مغلق",
        [PartyDirection.In] = "وارد",
        [PartyDirection.Out] = "صادر",
        // PTY close-out B: an SPN document's state in Finance - twin of web enum-labels `financeState` (05-web «Labels»).
        [SponsorshipDocumentState.Waiting] = "بانتظار الترحيل",
        [SponsorshipDocumentState.Posted] = "مرحّل",
        [SponsorshipDocumentState.Rejected] = "مرفوض في المالية",
        [SponsorshipDocumentState.Cancelled] = "أُلغي في المالية",
        [SponsorshipDocumentState.Reversed] = "معكوس",
    }.ToFrozenDictionary();

    /// <summary>The Arabic label of the <typeparamref name="TEnum"/> value named <paramref name="name"/>, or the name itself
    /// when it is not a defined value.</summary>
    public static string? Ar<TEnum>(string? name)
        where TEnum : struct, Enum =>
        name is not null && Enum.TryParse(name, ignoreCase: false, out TEnum value) && Enum.IsDefined(value)
            && Labels.TryGetValue(value, out string? label)
            ? label
            : name;

    /// <summary>R2-FIX-2 (F-6, the web's C7 follow-ups): the groups of the string codes the loan and payroll reads return -
    /// not C# enums, so they are keyed by (group, code).</summary>
    public static class Groups
    {
        /// <summary><c>LoanInstallmentItem.State</c>: Paid / Partial / Late / Due / Upcoming.</summary>
        public const string LoanInstallmentState = "loanInstallmentState";

        /// <summary>The collection check of the preview, the payments list and the collections register: Ok / AmountDiffers.</summary>
        public const string LoanPaymentCheck = "loanPaymentCheck";

        /// <summary><c>BorrowerDetail.Status</c> when the borrower has no loan: NoFunding (else a <see cref="LoanDisplayStatus"/>).</summary>
        public const string BorrowerStatus = "borrowerStatus";

        /// <summary><c>PayrollDocumentItem.Kind</c>: Payment / Owed.</summary>
        public const string PayrollDocumentKind = "payrollDocumentKind";
    }

    /// <summary>The words of web <c>enum-labels.ts</c> (R2W9 «Follow-ups for the API»), copied verbatim. No route and no
    /// CSV writes these codes yet (R2-FIX-2 R3 grep); a future output maps them here through <see cref="Code"/>.</summary>
    private static readonly FrozenDictionary<(string Group, string Code), string> CodeLabels = new Dictionary<(string Group, string Code), string>
    {
        [(Groups.LoanInstallmentState, "Paid")] = "مدفوع",
        [(Groups.LoanInstallmentState, "Partial")] = "جزئي",
        [(Groups.LoanInstallmentState, "Late")] = "متأخر",
        [(Groups.LoanInstallmentState, "Due")] = "مستحق هذا الشهر",
        [(Groups.LoanInstallmentState, "Upcoming")] = "قادم",
        [(Groups.LoanPaymentCheck, "Ok")] = "✔ سليم",
        [(Groups.LoanPaymentCheck, "AmountDiffers")] = "⚠ المبلغ يختلف عن القسط",
        [(Groups.BorrowerStatus, "NoFunding")] = "بدون تمويل",
        [(Groups.PayrollDocumentKind, "Payment")] = "مصروف الصافي",
        [(Groups.PayrollDocumentKind, "Owed")] = "مستحقات علينا",
    }.ToFrozenDictionary();

    /// <summary>The Arabic label of the string <paramref name="code"/> in <paramref name="group"/> (<see cref="Groups"/>), or
    /// the code itself when the pair is unknown.</summary>
    public static string? Code(string group, string? code) =>
        code is not null && CodeLabels.TryGetValue((group, code), out string? label) ? label : code;
}
