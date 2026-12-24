using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using Hr.Contracts.Preferences;
using Hr.Domain.Preferences;
using Hr.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Hr.Application.Features.Preferences;

/// <summary>OP-71: replaces one of the caller's lists. The row is created on the first save, under the employee's own lock:
/// two first saves at once (two tabs, two kinds of pin) would otherwise both insert it. The rules, and their refusals in
/// both languages, are <see cref="EmployeePreferences.Replace"/>.</summary>
internal sealed class ReplaceMyPreferenceHandler(HrDbContext db, ICurrentUser currentUser) : ICommandHandler<ReplaceMyPreferenceCommand, MyPreferences>
{
    public async Task<Result<MyPreferences>> HandleAsync(ReplaceMyPreferenceCommand command, CancellationToken ct = default)
    {
        var me = Guid.Parse(currentUser.UserId!);
        await AdvisoryLock.AcquireXactAsync(db, [EmployeePreferencesLock.KeyFor(me)], ct);

        EmployeePreferences? row = await db.EmployeePreferences.FirstOrDefaultAsync(p => p.EmployeeId == me, ct);
        if (row is null)
        {
            Result<EmployeePreferences> created = EmployeePreferences.Create(me).AddTo(db.EmployeePreferences);
            if (created.IsFailure)
            {
                return created.Error;
            }

            row = created.Value!;
        }

        Result replaced = row.Replace(command.Key, command.Ids);
        if (replaced.IsFailure)
        {
            return replaced.Error;
        }

        await db.SaveChangesAsync(ct);
        return row.ToContract();
    }
}

/// <summary>OP-71: "write this employee's preferences" - an <see cref="AdvisoryLockKey"/> under its own tag.</summary>
internal static class EmployeePreferencesLock
{
    private const long NamespaceTag = 0x4550; // "EP"

    public static long KeyFor(Guid employeeId) => AdvisoryLockKey.For(NamespaceTag, employeeId);
}
