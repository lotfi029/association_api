using BuildingBlocks;
using Notifications.Contracts.Days;
using Notifications.Contracts.Drafts;
using Notifications.Contracts.Kinds;
using Notifications.Contracts.Waiting;

namespace Notifications.Application.Drafts;

/// <summary>Kind 39: a person's own drafts in every module, once they are some days old and while the person may still finish them. When one
/// module does not answer, nothing changes for any of them.</summary>
internal sealed class DraftWaiting(IEnumerable<IDraftSource> sources, INotificationDays days, TimeProvider timeProvider) : IWaitingSource
{
    public IReadOnlyList<int> Kinds => [EveryoneKinds.Drafts];

    public bool IsMorning => true;

    public async Task<IReadOnlyList<WaitingRecord>> GetAsync(CancellationToken ct = default)
    {
        int age = await days.GetAsync(EveryoneKinds.Drafts, ct);
        DateTime madeBefore = OrganizationCalendar.LocalDayStartUtc(OrganizationCalendar.Today(timeProvider).AddDays(1 - age));

        List<WaitingRecord> waiting = [];
        foreach (IDraftSource source in sources)
        {
            waiting.AddRange((await source.GetAsync(madeBefore, ct)).Select(d => new WaitingRecord(EveryoneKinds.Drafts, d.RecordId, d.KindAr, d.FinishedBy)
            {
                OnlyEmployeeId = d.MadeBy,
                FundId = d.FundId,
                AllFunds = d.AllFunds,
            }));
        }

        return waiting;
    }
}
