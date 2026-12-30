namespace Notifications.Contracts.Kinds;

/// <summary>The kinds of «المخزون», by their numbers in the owner's list (association_docs#281, #292). A number is stored and is
/// what the web knows the kind by: it never changes.</summary>
public static class InventoryKinds
{
    /// <summary>«صنف تحت حد الطلب»; the record is the item.</summary>
    public const int LowStock = 11;

    /// <summary>«موعد إرجاع إعارة»، «تأخر إرجاع إعارة»; the record is the loan.</summary>
    public const int LoanReturn = 13;

    /// <summary>«إعارة مفتوحة بانتظار المتابعة»; the record is the loan.</summary>
    public const int OpenLoanFollowUp = 14;
}
