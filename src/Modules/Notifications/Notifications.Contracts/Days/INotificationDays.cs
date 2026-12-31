using Notifications.Contracts.Kinds;

namespace Notifications.Contracts.Days;

/// <summary>The number of days of a kind, for the kinds whose number no other module owns (association_docs#292, "The days"). A source
/// reads it here each time it answers, so a number that «مدير النظام» changes is used from the next check, and gives it to its records
/// (<c>WaitingRecord.Days</c>) when the text says it. A number that is a setting of a module is read from that module, never here.</summary>
public interface INotificationDays
{
    /// <param name="kind">One of <see cref="NotificationDayDefaults.ByKind"/>.</param>
    Task<int> GetAsync(int kind, CancellationToken ct = default);
}

/// <summary>The numbers the center keeps, with what they are until someone changes them.</summary>
public static class NotificationDayDefaults
{
    public static readonly IReadOnlyDictionary<int, int> ByKind = new Dictionary<int, int>
    {
        [SponsorshipKinds.SponsorPayment] = 3,
        [SponsorshipKinds.SponsorshipEnding] = 30,
        [SponsorshipKinds.PaymentToConfirm] = 1,
        [SponsorshipKinds.UnfinishedPayoutOrder] = 3,
        [SponsorshipKinds.NeedWithoutSponsorship] = 3,
        [FamilyKinds.NeedDate] = 3,
        [FamilyKinds.UnfinishedResearch] = 7,
        [FinanceKinds.Installment] = 3,
        [EmployeeKinds.SignInWithoutRole] = 1,
        [EmployeeKinds.TemporaryPassword] = 3,
        [EmployeeKinds.PasswordEnding] = 7,
        [EveryoneKinds.Drafts] = 3,
    };
}
