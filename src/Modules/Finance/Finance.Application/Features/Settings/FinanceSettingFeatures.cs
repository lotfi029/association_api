using System.Globalization;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using Finance.Contracts.Settings;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Domain.Settings;
using Finance.Infrastructure;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Finance.Application.Features.Settings;

/// <summary>Settings.View (borrowed, O9). Every <c>fin.Settings</c> row.</summary>
internal sealed class GetFinanceSettingsHandler(FinanceDbContext db) : IQueryHandler<GetFinanceSettingsQuery, IReadOnlyList<FinanceSettingItem>>
{
    public async Task<Result<IReadOnlyList<FinanceSettingItem>>> HandleAsync(GetFinanceSettingsQuery query, CancellationToken ct = default)
    {
        List<Setting> rows = await db.Settings.AsNoTracking().OrderBy(s => s.Key).ToListAsync(ct);
        return Result.Success<IReadOnlyList<FinanceSettingItem>>([.. rows.Select(s =>
            new FinanceSettingItem(s.Key, s.Value, s.Category, s.Description, s.ModifiedAt, s.ModifiedBy))]);
    }
}

internal sealed class UpdateFinanceSettingValidator : AbstractValidator<UpdateFinanceSettingCommand>
{
    public UpdateFinanceSettingValidator()
    {
        RuleFor(c => c.Key).NotEmpty();
        RuleFor(c => c.Value).NotEmpty().MaximumLength(500);
    }
}

/// <summary>
/// Settings.Update (borrowed, O9). Each key is validated against its own shape and stored in its invariant form (the
/// INV-FIX-0/I2 rule: a request runs under <c>ar</c>, a stored value must never depend on it). The audit interceptor
/// records every change (<c>Setting</c> is <c>IAuditable</c>).
/// </summary>
internal sealed class UpdateFinanceSettingHandler(FinanceDbContext db, ICurrentUser currentUser, TimeProvider timeProvider) : ICommandHandler<UpdateFinanceSettingCommand>
{
    /// <summary>D-FIN-23: only the types the magic-byte check recognises can be allowed.</summary>
    private static readonly HashSet<string> KnownExtensions = [".pdf", ".jpg", ".jpeg", ".png"];

    public async Task<Result> HandleAsync(UpdateFinanceSettingCommand command, CancellationToken ct = default)
    {
        Setting? setting = await db.Settings.FirstOrDefaultAsync(s => s.Key == command.Key, ct);
        if (setting is null)
        {
            return Result.Failure(FinanceErrors.SettingNotFound);
        }

        string? normalized = command.Key switch
        {
            FinanceSettingKeys.RequireDifferentApprover => bool.TryParse(command.Value, out bool flag) ? flag.ToString(CultureInfo.InvariantCulture).ToLowerInvariant() : null,
            FinanceSettingKeys.SponsorshipGraceDays => Int(command.Value, 0, 365),
            FinanceSettingKeys.SponsorshipMonthSwitchDay => Int(command.Value, 1, 28),
            FinanceSettingKeys.AttachmentMaxMb => Int(command.Value, 1, 50),
            FinanceSettingKeys.CashDenominations => Denominations(command.Value),
            FinanceSettingKeys.AttachmentAllowedExtensions => Extensions(command.Value),
            FinanceSettingKeys.LoansDaysToExecution => Int(command.Value, 0, 365),
            FinanceSettingKeys.LoansLateGraceDays => Int(command.Value, 0, 365),
            FinanceSettingKeys.AssetsMinValue => Money(command.Value),
            FinanceSettingKeys.EntriesOpeningBalancesUntil => OptionalDate(command.Value),
            _ => null,
        };

        if (normalized is null)
        {
            return Result.Failure(FinanceErrors.SettingInvalid);
        }

        Result setValueResult = setting.SetValue(normalized, Guid.Parse(currentUser.UserId!), timeProvider.GetUtcNow());
        if (setValueResult.IsFailure)
        {
            return setValueResult.Error;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }

    private static string? Int(string raw, int min, int max) =>
        int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) && n >= min && n <= max
            ? n.ToString(CultureInfo.InvariantCulture)
            : null;

    /// <summary>Rev. 2: a non-negative amount, at most 2 decimals, up to 100,000,000.</summary>
    private static string? Money(string raw) =>
        decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal d) && d >= 0 && d <= 100_000_000 && d == Math.Round(d, 2)
            ? d.ToString("0.##", CultureInfo.InvariantCulture)
            : null;

    /// <summary>Rev. 2 (D-2): "(none)" or a <c>yyyy-MM-dd</c> date.</summary>
    private static string? OptionalDate(string raw) =>
        raw.Trim() == FinanceSettingKeys.NoDate
            ? FinanceSettingKeys.NoDate
            : DateOnly.TryParseExact(raw.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly d)
                ? d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                : null;

    /// <summary>1-20 distinct positive denominations, at most 2 decimals, largest first.</summary>
    private static string? Denominations(string raw)
    {
        List<decimal> values = [];
        foreach (string part in raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!decimal.TryParse(part, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal d) || d <= 0 || d != Math.Round(d, 2) || d > 100_000)
            {
                return null;
            }

            values.Add(d);
        }

        return values.Count is 0 or > 20 || values.Distinct().Count() != values.Count
            ? null
            : string.Join(',', values.OrderByDescending(v => v).Select(v => v.ToString("0.##", CultureInfo.InvariantCulture)));
    }

    private static string? Extensions(string raw)
    {
        List<string> values = [.. raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(e => (e.StartsWith('.') ? e : "." + e).ToLowerInvariant())
            .Distinct()];
        return values.Count > 0 && values.All(KnownExtensions.Contains) ? string.Join(',', values) : null;
    }
}
