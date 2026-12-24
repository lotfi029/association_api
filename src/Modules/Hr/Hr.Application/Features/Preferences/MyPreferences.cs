using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using Hr.Contracts.Preferences;
using Hr.Domain.Preferences;
using Hr.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Hr.Application.Features.Preferences;

/// <summary>OP-71: the caller's own pins (any signed-in employee, no permission).</summary>
internal sealed class GetMyPreferencesHandler(HrDbContext db, ICurrentUser currentUser) : IQueryHandler<GetMyPreferencesQuery, MyPreferences>
{
    public async Task<Result<MyPreferences>> HandleAsync(GetMyPreferencesQuery query, CancellationToken ct = default)
    {
        var me = Guid.Parse(currentUser.UserId!);
        EmployeePreferences? row = await db.EmployeePreferences.AsNoTracking().FirstOrDefaultAsync(p => p.EmployeeId == me, ct);
        return row is null ? new MyPreferences([], [], []) : row.ToContract();
    }
}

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

internal static class EmployeePreferencesMapping
{
    public static MyPreferences ToContract(this EmployeePreferences p) => new(p.MenuPins, p.CreatePins, p.ReportPins);
}

/// <summary>OP-71: "write this employee's preferences" - the <c>FamilyLinkLock</c> shape under its own tag.</summary>
internal static class EmployeePreferencesLock
{
    private const long NamespaceTag = 0x4550; // "EP"

    public static long KeyFor(Guid employeeId)
    {
        Span<byte> bytes = stackalloc byte[16];
        employeeId.TryWriteBytes(bytes);

        long tail = 0;
        for (int i = 10; i < 16; i++)
        {
            tail = (tail << 8) | bytes[i];
        }

        return (NamespaceTag << 48) | tail;
    }
}
