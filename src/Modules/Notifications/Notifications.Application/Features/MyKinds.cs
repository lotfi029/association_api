using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Hr.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Notifications.Application.Kinds;
using Notifications.Contracts;
using Notifications.Contracts.Days;
using Notifications.Domain.Errors;
using Notifications.Infrastructure;
using Notifications.Infrastructure.Days;
using SharedKernel;

namespace Notifications.Application.Features;

/// <summary>Which kinds a person can receive at all, by the permissions they hold this moment. None while the center is not open for them.</summary>
internal static class ReceivableKinds
{
    public static async Task<IReadOnlyList<KindDefinition>> OfAsync(
        Guid employeeId, IEmployeeAccessReader access, NotificationOptions options, CancellationToken ct) =>
        await access.GetAsync(employeeId, ct) is { } person && options.IsOpenFor(person)
            ? [.. KindCatalogue.All.Where(k => k.CanBeReceivedWith(person.Permissions)).OrderBy(k => k.Kind)]
            : [];
}

internal sealed class GetMyNotificationKindsHandler(
    NotificationsDbContext db, ICurrentUser currentUser, IEmployeeAccessReader access, IOptions<NotificationOptions> options,
    NotificationDays days, IEnumerable<IKindNumbers> modules) : IQueryHandler<GetMyNotificationKindsQuery, IReadOnlyList<MyNotificationKind>>
{
    public async Task<Result<IReadOnlyList<MyNotificationKind>>> HandleAsync(GetMyNotificationKindsQuery query, CancellationToken ct = default)
    {
        var me = Guid.Parse(currentUser.UserId!);
        IReadOnlyList<KindDefinition> kinds = await ReceivableKinds.OfAsync(me, access, options.Value, ct);
        HashSet<int> off = await db.KindsOff.Where(k => k.EmployeeId == me).Select(k => k.Kind).ToHashSetAsync(ct);
        Dictionary<int, int> numbers = new(await days.GetAllAsync(ct));
        foreach (IKindNumbers module in modules)
        {
            foreach ((int kind, int number) in await module.GetAsync(ct))
            {
                numbers[kind] = number;
            }
        }

        return Result.Success<IReadOnlyList<MyNotificationKind>>(
            [.. kinds.Select(k => new MyNotificationKind(k.Kind, k.Module, !off.Contains(k.Kind), numbers.TryGetValue(k.Kind, out int number) ? number : null))]);
    }
}

internal sealed class TurnNotificationKindValidator : AbstractValidator<TurnNotificationKindCommand>
{
    public TurnNotificationKindValidator() => RuleFor(c => c.IsOn).NotNull().WithMessage("حدد إن كان هذا الإشعار يصلك أم لا.");
}

/// <summary>Twice the same way changes nothing. «Not found» for a kind the caller can't receive: it is not in their list.</summary>
internal sealed class TurnNotificationKindHandler(
    NotificationsDbContext db, ICurrentUser currentUser, IEmployeeAccessReader access, IOptions<NotificationOptions> options)
    : ICommandHandler<TurnNotificationKindCommand>
{
    public async Task<Result> HandleAsync(TurnNotificationKindCommand command, CancellationToken ct = default)
    {
        var me = Guid.Parse(currentUser.UserId!);
        if (!(await ReceivableKinds.OfAsync(me, access, options.Value, ct)).Any(k => k.Kind == command.Kind))
        {
            return Result.Failure(NotificationErrors.KindNotFound);
        }

        if (command.IsOn == true)
        {
            await db.KindsOff.Where(k => k.EmployeeId == me && k.Kind == command.Kind).ExecuteDeleteAsync(ct);
        }
        else
        {
            await db.Database.ExecuteSqlAsync($"INSERT INTO ntf.\"KindsOff\" (\"EmployeeId\", \"Kind\") VALUES ({me}, {command.Kind}) ON CONFLICT DO NOTHING", ct);
        }

        return Result.Success();
    }
}
