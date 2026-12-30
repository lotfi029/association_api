using BuildingBlocks.Messaging;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts;
using Notifications.Contracts.Days;
using Notifications.Domain;
using Notifications.Domain.Errors;
using Notifications.Infrastructure;
using Notifications.Infrastructure.Days;
using SharedKernel;

namespace Notifications.Application.Features;

/// <summary>Notifications.Settings.Manage. Only the numbers the center keeps: the others are read and changed in their modules.</summary>
internal sealed class GetNotificationDaysHandler(NotificationDays days) : IQueryHandler<GetNotificationDaysQuery, IReadOnlyList<NotificationKindDays>>
{
    public async Task<Result<IReadOnlyList<NotificationKindDays>>> HandleAsync(GetNotificationDaysQuery query, CancellationToken ct = default) =>
        Result.Success<IReadOnlyList<NotificationKindDays>>(
            [.. (await days.GetAllAsync(ct)).OrderBy(d => d.Key).Select(d => new NotificationKindDays(d.Key, d.Value))]);
}

internal sealed class SetNotificationDaysValidator : AbstractValidator<SetNotificationDaysCommand>
{
    public SetNotificationDaysValidator() => RuleFor(c => c.Days).InclusiveBetween(KindDays.Least, KindDays.Most)
        .WithMessage($"عدد الأيام من {KindDays.Least} إلى {KindDays.Most}.");
}

/// <summary>Notifications.Settings.Manage.</summary>
internal sealed class SetNotificationDaysHandler(NotificationsDbContext db) : ICommandHandler<SetNotificationDaysCommand>
{
    public async Task<Result> HandleAsync(SetNotificationDaysCommand command, CancellationToken ct = default)
    {
        if (!NotificationDayDefaults.ByKind.ContainsKey(command.Kind))
        {
            return Result.Failure(NotificationErrors.KindNotFound);
        }

        if (await db.Days.SingleOrDefaultAsync(d => d.Kind == command.Kind, ct) is { } kept)
        {
            kept.Set(command.Days);
        }
        else
        {
            db.Days.Add(new KindDays(command.Kind, command.Days));
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
