using BuildingBlocks;
using Hr.Application.Features.Auths;
using Hr.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts.Days;
using Notifications.Contracts.Kinds;
using Notifications.Contracts.Waiting;

namespace Hr.Application.Features.Waiting;

/// <summary>Kind 38: a person's own password, before the sign-in asks them for another (<see cref="PasswordAge"/>).</summary>
internal sealed class PasswordEndingWaiting(HrDbContext db, INotificationDays days, TimeProvider timeProvider) : IWaitingSource
{
    public IReadOnlyList<int> Kinds => [EmployeeKinds.PasswordEnding];

    public bool IsMorning => true;

    public async Task<IReadOnlyList<WaitingRecord>> GetAsync(CancellationToken ct = default)
    {
        int lasts = await PasswordAge.MaxDaysAsync(db, ct);
        if (lasts <= 0)
        {
            return [];
        }

        int within = await days.GetAsync(EmployeeKinds.PasswordEnding, ct);
        DateTimeOffset ended = timeProvider.GetUtcNow().AddDays(-lasts);
        DateTimeOffset endsSoon = ended.AddDays(within);
        List<NamedEmployee> people = await SignIns.Of(db)
            .Where(e => !e.MustChangePassword && e.PasswordChangedAt > ended && e.PasswordChangedAt <= endsSoon)
            .AsNamed().ToListAsync(ct);

        return
        [
            // It is about the reader, so it names nobody.
            .. people.Select(e => new WaitingRecord(
                EmployeeKinds.PasswordEnding, e.Id, string.Empty, [], OrganizationCalendar.ToLocalDate(e.PasswordSetAt!.Value), Days: within)
            {
                OnlyEmployeeId = e.Id,
            }),
        ];
    }
}
