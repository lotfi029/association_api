using System.Globalization;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts.Settings;
using Inventory.Domain;
using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using Inventory.Domain.Settings;
using Inventory.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Settings;

internal sealed class UpdateInventorySettingValidator : AbstractValidator<UpdateInventorySettingCommand>
{
    public UpdateInventorySettingValidator()
    {
        RuleFor(c => c.Key).NotEmpty();
        RuleFor(c => c.Value).MaximumLength(500);
    }
}

/// <summary>Settings.Update. FR §20: every change audited (the module's own ChangeTracker-diff
/// interceptor already covers this, H4's precedent - no extra event needed). Each key validates
/// against its own expected shape before the write, since <see cref="Setting.Value"/> is a plain
/// string with no type system of its own.
/// <para>
/// <b>INV-FIX-0/I2: every numeric/enum parse here is culture-invariant</b>
/// (<see cref="CultureInfo.InvariantCulture"/>), and the value actually persisted is the
/// invariant-formatted re-serialization of what was parsed, never the caller's raw string - a
/// request under <c>Accept-Language: ar</c> could otherwise write a value in a form
/// <see cref="Inventory.Infrastructure.Settings.InventorySettingsReader"/>'s own invariant reads,
/// or a background job with no request culture at all, would then fail to parse back. Matches
/// FIX-9/I2's fix to Hr's own settings write paths.
/// </para>
/// </summary>
internal sealed class UpdateInventorySettingHandler(InventoryDbContext db, ICurrentUser currentUser, TimeProvider timeProvider) : ICommandHandler<UpdateInventorySettingCommand>
{
    public async Task<Result> HandleAsync(UpdateInventorySettingCommand command, CancellationToken ct = default)
    {
        Setting? setting = SettingKeys.Unused.Contains(command.Key) ? null // RVF-LOW (A7): read by nothing
            : await db.Settings.FirstOrDefaultAsync(s => s.Key == command.Key, ct);
        if (setting is null)
        {
            return Result.Failure(SettingErrors.NotFound);
        }

        (Result Result, string? Normalized) validated = command.Key switch
        {
            SettingKeys.RequireDistributionProof => bool.TryParse(command.Value, out bool flag)
                ? (Result.Success(), flag.ToString(CultureInfo.InvariantCulture))
                : (Result.Failure(SettingErrors.InvalidValue), null),
            // INV3 P5 (M3): every numeric setting is bounded - a money threshold to 1e9, minutes to one week.
            SettingKeys.AdjustmentApprovalThreshold => decimal.TryParse(command.Value, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal threshold) && threshold is >= 0 and <= 1_000_000_000
                ? (Result.Success(), threshold.ToString(CultureInfo.InvariantCulture))
                : (Result.Failure(SettingErrors.InvalidValue), null),
            SettingKeys.LowStockCheckIntervalMinutes =>
                int.TryParse(command.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int number) && number is >= 0 and <= 10080
                    ? (Result.Success(), number.ToString(CultureInfo.InvariantCulture))
                    : (Result.Failure(SettingErrors.InvalidValue), null),
            SettingKeys.KitchenStoreManagedFrom => EnumInput.TryParseDefined(command.Value, out KitchenStoreManagedFrom managedFrom)
                ? (Result.Success(), managedFrom.ToString())
                : (Result.Failure(SettingErrors.InvalidValue), null),
            // KX (C11): the extra-material limits - a decimal ≥ 0, and a percentage 0..100.
            SettingKeys.KitchenExtraApprovalLimit => decimal.TryParse(command.Value, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal limit) && limit is >= 0 and <= 1_000_000_000
                ? (Result.Success(), limit.ToString(CultureInfo.InvariantCulture))
                : (Result.Failure(SettingErrors.InvalidValue), null),
            SettingKeys.KitchenExtraApprovalPercent => decimal.TryParse(command.Value, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal percent) && percent is >= 0 and <= 100
                ? (Result.Success(), percent.ToString(CultureInfo.InvariantCulture))
                : (Result.Failure(SettingErrors.InvalidValue), null),
            // KH: the kitchen home - a cost target ((none) or a decimal 0..1e9) and the fund warning in days (1..365).
            SettingKeys.KitchenMealCostTarget => command.Value == "(none)"
                ? (Result.Success(), "(none)")
                : decimal.TryParse(command.Value, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal target) && target is >= 0 and <= 1_000_000_000
                    ? (Result.Success(), target.ToString(CultureInfo.InvariantCulture))
                    : (Result.Failure(SettingErrors.InvalidValue), null),
            SettingKeys.KitchenFundWarnDays =>
                int.TryParse(command.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int warnDays) && warnDays is >= 1 and <= 365
                    ? (Result.Success(), warnDays.ToString(CultureInfo.InvariantCulture))
                    : (Result.Failure(SettingErrors.InvalidValue), null),
            // LR (D4, D8): the lending settings.
            SettingKeys.LendingDefaultPeriodDays or SettingKeys.LendingOpenFollowUpDays =>
                int.TryParse(command.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int lendingDays) && lendingDays is >= 1 and <= 3650
                    ? (Result.Success(), lendingDays.ToString(CultureInfo.InvariantCulture))
                    : (Result.Failure(SettingErrors.InvalidValue), null),
            SettingKeys.LendingDueSoonDays =>
                int.TryParse(command.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int dueSoon) && dueSoon is >= 0 and <= 365
                    ? (Result.Success(), dueSoon.ToString(CultureInfo.InvariantCulture))
                    : (Result.Failure(SettingErrors.InvalidValue), null),
            SettingKeys.LendingPledgeRequired => bool.TryParse(command.Value, out bool pledge)
                ? (Result.Success(), pledge.ToString(CultureInfo.InvariantCulture))
                : (Result.Failure(SettingErrors.InvalidValue), null),
            _ => (Result.Failure(SettingErrors.InvalidValue), null),
        };

        if (validated.Result.IsFailure)
        {
            return validated.Result;
        }

        Result setValueResult = setting.SetValue(validated.Normalized!, Guid.Parse(currentUser.UserId!), timeProvider.GetUtcNow());
        if (setValueResult.IsFailure)
        {
            return setValueResult.Error;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
