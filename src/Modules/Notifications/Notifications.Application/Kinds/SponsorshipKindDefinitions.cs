using BuildingBlocks;
using Notifications.Contracts.Kinds;
using Notifications.Domain;

namespace Notifications.Application.Kinds;

internal sealed class SponsorshipKindDefinitions : IKindDefinitions
{
    public IEnumerable<KindDefinition> Kinds =>
    [
        new(SponsorshipKinds.SponsorPayment, NotificationModules.Sponsorships, (n, stage, days) =>
            stage == Stage.Late ? $"تأخر دفع {Sponsors(n)}" : $"موعد دفع {Sponsors(n)} {DaysText.Within(days)}")
        {
            ReceivedBy = ["Beneficiaries.SponsorPayments.Record"],
        },
        new(SponsorshipKinds.PayoutDue, NotificationModules.Sponsorships, n =>
            $"{ArabicCount.Of(n, "كفالة", "كفالتان", "كفالات", "كفالة")} بانتظار الصرف")
        {
            ReceivedBy = ["Beneficiaries.SponsorOrders.Prepare"],
        },
        new(SponsorshipKinds.SponsorshipEnding, NotificationModules.Sponsorships, (n, stage, _) =>
            stage == Stage.OnTheDay ? $"انتهاء {EndingSponsorships(n)} اليوم" : $"قرب انتهاء {EndingSponsorships(n)}")
        {
            ReceivedBy = ["Beneficiaries.Sponsorships.Manage"],
        },
        new(SponsorshipKinds.PaymentToConfirm, NotificationModules.Sponsorships, n =>
            n == 1 ? "مبلغ من كفيل بانتظار التأكيد" : $"{ArabicCount.Of(n, "مبلغ", "مبلغان", "مبالغ", "مبلغًا")} من الكفلاء بانتظار التأكيد")
        {
            ReceivedBy = ["Beneficiaries.SponsorPayments.Record"],
        },
        new(SponsorshipKinds.UnfinishedPayoutOrder, NotificationModules.Sponsorships, n =>
            $"{ArabicCount.Of(n, "أمر صرف", "أمرا صرف", "أوامر صرف", "أمر صرف")} بانتظار الإكمال")
        {
            ReceivedBy = ["Beneficiaries.SponsorOrders.Prepare"],
        },
        new(SponsorshipKinds.NeedWithoutSponsorship, NotificationModules.Sponsorships, n =>
            $"{ArabicCount.Of(n, "احتياج", "احتياجان", "احتياجات", "احتياجًا")} بلا كفالة")
        {
            ReceivedBy = ["Beneficiaries.Sponsorships.Manage"],
        },
    ];

    private static string Sponsors(int n) => ArabicCount.Of(n, "كفيل", "كفيلين", "كفلاء", "كفيلًا");

    private static string EndingSponsorships(int n) => ArabicCount.Of(n, "كفالة", "كفالتين", "كفالات", "كفالة");
}
