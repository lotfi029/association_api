using BuildingBlocks;
using Hr.Application.Features.Auths;
using Hr.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts.Days;
using Notifications.Contracts.Kinds;
using Notifications.Contracts.Waiting;

namespace Hr.Application.Features.Waiting;

/// <summary>Kind 38: a person's own password, from some days before the sign-in asks them for another (<see cref="PasswordAge"/>) until they
/// change it: that it ended changes nothing.</summary>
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
        DateTimeOffset setBefore = timeProvider.GetUtcNow().AddDays(within - lasts);
        List<NamedEmployee> ending = await SignIns.Of(db).Where(e => !e.MustChangePassword && e.PasswordChangedAt <= setBefore).AsNamed().ToListAsync(ct);

        // The sign-in has asked these for another, and stamped them anew: the day they set it is that of its row, as it was told.
        List<NamedEmployee> ended = await SignIns.Of(db).Where(SignIns.HasEndedPassword(db)).AsNamed().ToListAsync(ct);
        Guid[] ids = [.. ended.Select(e => e.Id)];
        Dictionary<Guid, DateTimeOffset> setAt = await db.PasswordHistory.Where(h => ids.Contains(h.UserId))
            .GroupBy(h => h.UserId).Select(g => new { g.Key, At = g.Max(h => h.CreatedAt) }).ToDictionaryAsync(h => h.Key, h => h.At, ct);

        return
        [
            // It is about the reader, so it names nobody.
            .. ending.Concat(ended.Where(e => setAt.ContainsKey(e.Id)).Select(e => e with { PasswordSetAt = setAt[e.Id] })).Select(e => new WaitingRecord(
                EmployeeKinds.PasswordEnding, e.Id, string.Empty, [], OrganizationCalendar.ToLocalDate(e.PasswordSetAt!.Value), Days: within)
            {
                OnlyEmployeeId = e.Id,
            }),
        ];
    }
}
