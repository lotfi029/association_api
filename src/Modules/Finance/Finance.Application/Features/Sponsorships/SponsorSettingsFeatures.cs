using BuildingBlocks;
using BuildingBlocks.Messaging;
using Finance.Contracts.Sponsorships;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Domain.Sponsorships;
using Finance.Infrastructure;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Finance.Application.Features.Sponsorships;

/// <summary>Finance.Sponsorships.Manage (O4). The sponsor's effective settings: its own row, else the global defaults
/// (<c>IsDefault</c> true). The sponsor must be an existing donor.</summary>
internal sealed class GetSponsorSettingsHandler(FinanceDbContext db, ISupplierDirectory suppliers) : IQueryHandler<GetSponsorSettingsQuery, SponsorSettingsItem>
{
    public async Task<Result<SponsorSettingsItem>> HandleAsync(GetSponsorSettingsQuery query, CancellationToken ct = default)
    {
        Result sponsor = await SponsorSettingsRules.CheckSponsorAsync(suppliers, query.SupplierId, ct);
        if (sponsor.IsFailure)
        {
            return Result.Failure<SponsorSettingsItem>(sponsor.Error);
        }

        bool isDefault = !await db.SponsorSettings.AnyAsync(s => s.SupplierId == query.SupplierId, ct);
        (int grace, OverpaymentPolicy policy) = await SponsorshipLedger.SettingsForAsync(db, query.SupplierId, ct);
        return Result.Success(new SponsorSettingsItem(query.SupplierId, grace, policy.ToString(), isDefault));
    }
}

internal sealed class SetSponsorSettingsValidator : AbstractValidator<SetSponsorSettingsCommand>
{
    public SetSponsorSettingsValidator()
    {
        RuleFor(c => c.GraceDays).InclusiveBetween(0, 365).WithMessage("أيام السماح بين 0 و365.");
        RuleFor(c => c.OverpaymentPolicy).Must(p => EnumInput.TryParseDefined(p, out OverpaymentPolicy _))
            .WithMessage("سياسة الزيادة يجب أن تكون Reject أو Credit.");
    }
}

/// <summary>Finance.Sponsorships.Manage (O4). Upserts the sponsor's grace days and overpayment policy. Changing Credit →
/// Reject keeps existing credit (R7): only new overpayments follow the new policy.</summary>
internal sealed class SetSponsorSettingsHandler(FinanceDbContext db, ISupplierDirectory suppliers, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<SetSponsorSettingsCommand>
{
    public async Task<Result> HandleAsync(SetSponsorSettingsCommand command, CancellationToken ct = default)
    {
        Result sponsor = await SponsorSettingsRules.CheckSponsorAsync(suppliers, command.SupplierId, ct);
        if (sponsor.IsFailure)
        {
            return sponsor;
        }

        OverpaymentPolicy policy = EnumInput.TryParseDefined(command.OverpaymentPolicy, out OverpaymentPolicy p) ? p : OverpaymentPolicy.Reject;
        var by = Guid.Parse(currentUser.UserId!);
        DateTime now = timeProvider.GetUtcNow().UtcDateTime;
        SponsorSettings? row = await db.SponsorSettings.FirstOrDefaultAsync(s => s.SupplierId == command.SupplierId, ct);
        if (row is null)
        {
            db.SponsorSettings.Add(SponsorSettings.Create(command.SupplierId, command.GraceDays, policy, by, now));
        }
        else
        {
            row.Set(command.GraceDays, policy, by, now);
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal static class SponsorSettingsRules
{
    public static async Task<Result> CheckSponsorAsync(ISupplierDirectory suppliers, Guid supplierId, CancellationToken ct)
    {
        SupplierRef? sponsor = (await suppliers.GetAsync([supplierId], ct)).FirstOrDefault();
        if (sponsor is null)
        {
            return Result.Failure(TransactionErrors.SupplierNotFound);
        }

        return sponsor.SupplierType == "Vendor" ? Result.Failure(SponsorshipErrors.SponsorNotDonor) : Result.Success();
    }
}
