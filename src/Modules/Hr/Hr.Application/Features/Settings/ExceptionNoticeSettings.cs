using System.Globalization;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Hr.Application.Features.Permissions;
using Hr.Contracts.Settings;
using Hr.Domain;
using Hr.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts.Days;
using Notifications.Contracts.Kinds;
using SharedKernel;

namespace Hr.Application.Features.Settings;

/// <summary>Notifications.Settings.Manage: the setting is changed in «المواعيد للجميع» (association_docs#296).</summary>
internal sealed class GetExceptionNoticeHandler(HrDbContext db) : IQueryHandler<GetExceptionNoticeQuery, ExceptionNotice>
{
    public async Task<Result<ExceptionNotice>> HandleAsync(GetExceptionNoticeQuery query, CancellationToken ct = default) =>
        new ExceptionNotice(await ExpiringSoon.NoticeDaysAsync(db, ct));
}

internal sealed class UpdateExceptionNoticeValidator : AbstractValidator<UpdateExceptionNoticeCommand>
{
    public UpdateExceptionNoticeValidator() => RuleFor(c => c.Days).InclusiveBetween(1, 365).WithMessage("عدد الأيام من 1 إلى 365.");
}

/// <summary>Notifications.Settings.Manage. Written invariant, as every setting is; a missing row is seeded first.</summary>
internal sealed class UpdateExceptionNoticeHandler(HrDbContext db, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<UpdateExceptionNoticeCommand>
{
    public async Task<Result> HandleAsync(UpdateExceptionNoticeCommand command, CancellationToken ct = default)
    {
        string value = command.Days.ToString(CultureInfo.InvariantCulture);
        Setting? setting = await db.Settings.SingleOrDefaultAsync(s => s.Key == SettingKeys.PermissionsExpiringSoonDays, ct);
        if (setting is null)
        {
            Result<Setting> seeded = Setting.Seed(SettingKeys.PermissionsExpiringSoonDays, value, "Security");
            if (seeded.IsFailure)
            {
                return seeded;
            }

            db.Settings.Add(seeded.Value!);
        }
        else
        {
            Result set = setting.SetValue(value, Guid.Parse(currentUser.UserId!), timeProvider.GetUtcNow());
            if (set.IsFailure)
            {
                return set;
            }
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>The number of kind 37 and of 40, the employee's own copy of it.</summary>
internal sealed class ExceptionNoticeNumber(HrDbContext db) : IKindNumbers
{
    public async Task<IReadOnlyDictionary<int, int>> GetAsync(CancellationToken ct = default)
    {
        int days = await ExpiringSoon.NoticeDaysAsync(db, ct);
        return new Dictionary<int, int> { [EmployeeKinds.ExceptionEnding] = days, [EmployeeKinds.OwnExceptionEnding] = days };
    }
}
