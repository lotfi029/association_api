using BuildingBlocks;
using Notifications.Contracts.Kinds;
using Notifications.Domain;

namespace Notifications.Application.Kinds;

internal sealed class FinanceKindDefinitions : IKindDefinitions
{
    public IEnumerable<KindDefinition> Kinds =>
    [
        new(FinanceKinds.Installment, NotificationModules.Finance, (n, stage, days) =>
            stage == Stage.Late ? $"تأخر سداد {Installments(n)}" : $"استحقاق {Installments(n)} {DaysText.Within(days)}")
        {
            ReceivedBy = ["Finance.Loans.Collect"],
        },
        new(FinanceKinds.BorrowerFollowUp, NotificationModules.Finance, n =>
            $"موعد متابعة {ArabicCount.Of(n, "مستفيد", "مستفيدين", "مستفيدين", "مستفيدًا")} اليوم")
        {
            ReceivedBy = ["Finance.Loans.Collect"], // and of them, who set the day
        },
        new(FinanceKinds.AutomaticEntry, NotificationModules.Finance, n =>
            $"{ArabicCount.Of(n, "حركة تلقائية", "حركتان تلقائيتان", "حركات تلقائية", "حركة تلقائية")} بانتظار الترحيل أو المراجعة")
        {
            ReceivedBy = ["Finance.Transactions.Submit"],
        },
        new(FinanceKinds.AccountNotChecked, NotificationModules.Finance, (n, _, days) =>
            $"{ArabicCount.Of(n, "حساب", "حسابان", "حسابات", "حسابًا")} بلا مراجعة منذ {ArabicCount.Days(days)}")
        {
            ReceivedBy = ["Finance.Reconciliation.Prepare"],
            AlsoNeeds = ["Finance.Funds.AllFunds"],
        },
        new(FinanceKinds.FundBelowZero, NotificationModules.Finance, n => $"{ArabicCount.Of(n, "صندوق", "صندوقان", "صناديق", "صندوقًا")} برصيد سالب")
        {
            ReceivedBy = ["Finance.Funds.Manage"],
            OnLockedScreen = "صندوق يحتاج مراجعة",
        },
    ];

    private static string Installments(int n) => ArabicCount.Of(n, "قسط", "قسطين", "أقساط", "قسطًا");
}
