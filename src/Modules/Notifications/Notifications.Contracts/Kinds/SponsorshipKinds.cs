namespace Notifications.Contracts.Kinds;

/// <summary>The kinds of «الكفالات», by their numbers in the owner's list (association_docs#281, #292). A number is stored and is
/// what the web knows the kind by: it never changes.</summary>
public static class SponsorshipKinds
{
    /// <summary>«موعد دفع كفيل»، «تأخر دفع كفيل»; the record is the sponsor.</summary>
    public const int SponsorPayment = 1;

    /// <summary>«كفالة بانتظار الصرف»; the record is the sponsorship.</summary>
    public const int PayoutDue = 2;

    /// <summary>«قرب انتهاء كفالة»، «انتهاء كفالة اليوم»; the record is the sponsorship.</summary>
    public const int SponsorshipEnding = 3;

    /// <summary>«مبلغ من كفيل بانتظار التأكيد»; the record is the payment.</summary>
    public const int PaymentToConfirm = 4;

    /// <summary>«أمر صرف بانتظار الإكمال»; the record is the payout order.</summary>
    public const int UnfinishedPayoutOrder = 5;

    /// <summary>«احتياج بلا كفالة»; the record is the need.</summary>
    public const int NeedWithoutSponsorship = 6;
}
