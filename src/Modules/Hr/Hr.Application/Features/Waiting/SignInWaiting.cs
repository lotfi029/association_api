using BuildingBlocks;
using Hr.Contracts;
using Hr.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts.Days;
using Notifications.Contracts.Kinds;
using Notifications.Contracts.Waiting;

namespace Hr.Application.Features.Waiting;

/// <summary>Kinds 35 and 36: who can sign in and sees no page, and who still has the password that was given to them.</summary>
internal sealed class SignInWaiting(HrDbContext db, INotificationDays days, TimeProvider timeProvider) : IWaitingSource
{
    public IReadOnlyList<int> Kinds => [EmployeeKinds.SignInWithoutRole, EmployeeKinds.TemporaryPassword];

    public bool IsMorning => true;

    public async Task<IReadOnlyList<WaitingRecord>> GetAsync(CancellationToken ct = default)
    {
        // Sign-in is given with a first password, and every password leaves a row: the oldest row is the day it was given. A change of
        // password does not start the count again. An account from before the rows were kept has had its day long ago.
        DateTimeOffset givenBefore = await BeforeAsync(EmployeeKinds.SignInWithoutRole, ct);
        List<NamedEmployee> withoutRole = await SignIns.Of(db)
            .Where(e => !db.UserRoles.Any(r => r.UserId == e.Id))
            .Where(e => !db.PasswordHistory.Any(h => h.UserId == e.Id) || db.PasswordHistory.Any(h => h.UserId == e.Id && h.CreatedAt < givenBefore))
            .AsNamed().ToListAsync(ct);

        DateTimeOffset setBefore = await BeforeAsync(EmployeeKinds.TemporaryPassword, ct);
        List<NamedEmployee> temporary = await SignIns.Of(db)
            .Where(e => e.PasswordChangedAt < setBefore).Where(SignIns.HasGivenPassword(db))
            .AsNamed().ToListAsync(ct);

        return
        [
            .. withoutRole.Select(e => e.Waiting(EmployeeKinds.SignInWithoutRole, HrPermissions.Employees.AssignRoles)),
            // Reset again and again unused is a new matter, by the day it was set.
            .. temporary.Select(e => e.Waiting(
                EmployeeKinds.TemporaryPassword, HrPermissions.Employees.ResetPassword, OrganizationCalendar.ToLocalDate(e.PasswordSetAt!.Value))),
        ];
    }

    /// <summary>What happened before this moment happened the kind's number of days ago, or earlier.</summary>
    private async Task<DateTimeOffset> BeforeAsync(int kind, CancellationToken ct) =>
        OrganizationCalendar.LocalDayStartUtc(OrganizationCalendar.Today(timeProvider).AddDays(1 - await days.GetAsync(kind, ct)));
}
