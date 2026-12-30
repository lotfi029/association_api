namespace Notifications.Contracts.Kinds;

/// <summary>The kinds of «الحسابات», by their numbers in the owner's list (association_docs#281, #292). A number is stored and is
/// what the web knows the kind by: it never changes.</summary>
public static class FinanceKinds
{
    /// <summary>«استحقاق قسط»، «تأخر سداد قسط»; the record is the installment.</summary>
    public const int Installment = 29;

    /// <summary>«موعد متابعة مستفيد اليوم»; the record is the loan.</summary>
    public const int BorrowerFollowUp = 30;

    /// <summary>«حركة تلقائية بانتظار الترحيل أو المراجعة»; the record is the document.</summary>
    public const int AutomaticEntry = 31;

    /// <summary>«حساب بلا مراجعة»; the record is the account.</summary>
    public const int AccountNotChecked = 32;

    /// <summary>«صندوق برصيد سالب»; the record is the fund.</summary>
    public const int FundBelowZero = 33;
}
