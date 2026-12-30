namespace Notifications.Contracts.Kinds;

/// <summary>The kinds of «الأسر», by their numbers in the owner's list (association_docs#281, #292). A number is stored and is
/// what the web knows the kind by: it never changes.</summary>
public static class FamilyKinds
{
    /// <summary>«احتياج متاح للتسليم»; the record is the need.</summary>
    public const int NeedReadyToDeliver = 7;

    /// <summary>«احتياج مالي بانتظار الصرف»; the record is the need.</summary>
    public const int MoneyNeedReadyToPay = 8;

    /// <summary>«اقتراب موعد احتياج»، «تأخر تلبية احتياج»; the record is the need.</summary>
    public const int NeedDate = 9;

    /// <summary>«بحث اجتماعي بانتظار الإكمال»; the record is the family.</summary>
    public const int UnfinishedResearch = 10;
}
