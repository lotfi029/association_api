using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using FluentValidation;
using Hr.Contracts.Leaves;
using Hr.Domain;
using Hr.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Hr.Application.Features.Leaves;

/// <summary>C1. Settings.View. Reads the 3 <c>Leave.*</c> rows <c>SettingsSeeder</c> seeds -
/// matches the established Policy feature's own fallback-if-missing shape
/// (<c>GetPasswordPolicyHandler</c>).</summary>
internal sealed class GetLeavePolicyHandler(HrDbContext db) : IQueryHandler<GetLeavePolicyQuery, LeavePolicySettings>
{
    public async Task<Result<LeavePolicySettings>> HandleAsync(GetLeavePolicyQuery query, CancellationToken ct = default) =>
        Result.Success(await LeavePolicyValidation.ReadPolicyAsync(db, ct));
}

internal sealed class UpdateLeavePolicyValidator : AbstractValidator<UpdateLeavePolicyCommand>
{
    public UpdateLeavePolicyValidator()
    {
        RuleFor(c => c.Settings.MaxHoursPerRequest).InclusiveBetween(1, 24);
        RuleFor(c => c.Settings.MaxHoursPerMonth).GreaterThanOrEqualTo(c => c.Settings.MaxHoursPerRequest);
        RuleFor(c => c.Settings.DefaultAnnualDays).InclusiveBetween(0, 365);
    }
}

/// <summary>C1. Settings.Update. Takes effect on the very next request/approval - nothing
/// captures these values at startup, same as every other Setting-backed policy in this
/// module.</summary>
internal sealed class UpdateLeavePolicyHandler(HrDbContext db, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<UpdateLeavePolicyCommand>
{
    public async Task<Result> HandleAsync(UpdateLeavePolicyCommand command, CancellationToken ct = default)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        var actorId = Guid.Parse(currentUser.UserId!);
        LeavePolicySettings s = command.Settings;

        (string Key, string Value)[] values =
        [
            (SettingKeys.LeavePermissionMaxHoursPerRequest, s.MaxHoursPerRequest.ToString()),
            (SettingKeys.LeavePermissionMaxHoursPerMonth, s.MaxHoursPerMonth.ToString()),
            (SettingKeys.LeaveAnnualDefaultDays, s.DefaultAnnualDays.ToString()),
        ];

        Dictionary<string, Setting> existing = await db.Settings
            .Where(row => row.Key.StartsWith("Leave."))
            .ToDictionaryAsync(row => row.Key, ct);

        foreach ((string key, string value) in values)
        {
            if (existing.TryGetValue(key, out Setting? row))
            {
                Result setValueResult = row.SetValue(value, actorId, now);
                if (setValueResult.IsFailure)
                {
                    return setValueResult.Error;
                }

            }
            else
            {
                Result<Setting> setting1 = Setting.Seed(key, value, "Leave").AddTo(db.Settings);
                if (setting1.IsFailure)
                {
                    return setting1.Error;
                }

            }
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
