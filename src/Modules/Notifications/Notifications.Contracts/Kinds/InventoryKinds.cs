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

    /// <summary>«تحويل في الطريق بانتظار الاستلام»; the record is the transfer.</summary>
    public const int TransferToReceive = 12;

    /// <summary>«موعد توريد أمر شراء اليوم»، «تأخر توريد أمر شراء»; the record is the purchase order.</summary>
    public const int PurchaseOrderDelivery = 15;

    /// <summary>«تم استلام أمر الشراء»، «تم استلام جزء من أمر الشراء»; it only informs the person who made the order; the record is the
    /// receipt.</summary>
    public const int PurchaseOrderReceived = 16;

    /// <summary>«طلب تكهين بانتظار التنفيذ»; the record is the retirement request.</summary>
    public const int RetirementToCarryOut = 17;

    /// <summary>«وفاة فرد لديه عهدة»، «مغادرة فرد لديه عهدة»; it only informs; the record is the loan.</summary>
    public const int HolderDiedOrLeft = 18;
}
