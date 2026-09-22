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
/// string with no type system of its own.</summary>
internal sealed class UpdateInventorySettingHandler(InventoryDbContext db, ICurrentUser currentUser, TimeProvider timeProvider) : ICommandHandler<UpdateInventorySettingCommand>
{
    public async Task<Result> HandleAsync(UpdateInventorySettingCommand command, CancellationToken ct = default)
    {
        Setting? setting = await db.Settings.FirstOrDefaultAsync(s => s.Key == command.Key, ct);
        if (setting is null)
        {
            return Result.Failure(SettingErrors.NotFound);
        }

        Result validated = command.Key switch
        {
            SettingKeys.NeedPeriodAnchor => Enum.TryParse<NeedPeriodAnchor>(command.Value, out _) ? Result.Success() : Result.Failure(SettingErrors.InvalidValue),
            SettingKeys.RequireDistributionProof => bool.TryParse(command.Value, out _) ? Result.Success() : Result.Failure(SettingErrors.InvalidValue),
            SettingKeys.AdjustmentApprovalThreshold => decimal.TryParse(command.Value, out decimal threshold) && threshold >= 0 ? Result.Success() : Result.Failure(SettingErrors.InvalidValue),
            SettingKeys.ExpiryWarningDays or SettingKeys.LowStockCheckIntervalMinutes or SettingKeys.TransactionRetentionYears =>
                int.TryParse(command.Value, out int number) && number >= 0 ? Result.Success() : Result.Failure(SettingErrors.InvalidValue),
            SettingKeys.DefaultWarehouseId => command.Value == "(none)" || Guid.TryParse(command.Value, out _) ? Result.Success() : Result.Failure(SettingErrors.InvalidValue),
            _ => Result.Failure(SettingErrors.InvalidValue),
        };

        if (validated.IsFailure)
        {
            return validated;
        }

        setting.SetValue(command.Value, Guid.Parse(currentUser.UserId!), timeProvider.GetUtcNow());
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
