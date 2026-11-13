using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using Finance.Contracts;
using Finance.Contracts.Sponsorships;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Domain.Sponsorships;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Finance.Application.Features.Sponsorships;

/// <summary>Finance.Sponsorships.Manage (O4). The sponsor's effective settings: its own row, else the global defaults
/// (<c>IsDefault</c> true). The sponsor must be an existing donor, in the caller's fund scope (FIN-FIX-1 C2,
/// <see cref="SponsorSettingsRules.EnsureSponsorInScopeAsync"/>).</summary>
internal sealed class GetSponsorSettingsHandler(FinanceDbContext db, IFundContext fundContext, ISupplierDirectory suppliers)
    : IQueryHandler<GetSponsorSettingsQuery, SponsorSettingsItem>
{
    public async Task<Result<SponsorSettingsItem>> HandleAsync(GetSponsorSettingsQuery query, CancellationToken ct = default)
    {
        Result scope = await SponsorSettingsRules.EnsureSponsorInScopeAsync(db, fundContext, query.SupplierId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<SponsorSettingsItem>(scope.Error);
        }

        Result sponsor = await SponsorSettingsRules.CheckSponsorAsync(suppliers, query.SupplierId, ct);
        if (sponsor.IsFailure)
        {
            return Result.Failure<SponsorSettingsItem>(sponsor.Error);
        }

        bool isDefault = !await db.SponsorSettings.AnyAsync(s => s.SupplierId == query.SupplierId, ct);
        int grace = await SponsorshipLedger.GraceDaysForAsync(db, query.SupplierId, ct);
        return Result.Success(new SponsorSettingsItem(query.SupplierId, grace, isDefault));
    }
}

internal sealed class SetSponsorSettingsValidator : AbstractValidator<SetSponsorSettingsCommand>
{
    public SetSponsorSettingsValidator() => RuleFor(c => c.GraceDays).InclusiveBetween(0, 365).When(c => c.GraceDays is not null).WithMessage("أيام السماح بين 0 و365.");
}

/// <summary>Finance.Sponsorships.Manage (O4). Upserts the sponsor's grace days (BS-A5: the overpayment policy is removed).
/// Fund-scoped like the read (FIN-FIX-1 C2).</summary>
internal sealed class SetSponsorSettingsHandler(
    FinanceDbContext db, IFundContext fundContext, ISupplierDirectory suppliers, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<SetSponsorSettingsCommand>
{
    public async Task<Result> HandleAsync(SetSponsorSettingsCommand command, CancellationToken ct = default)
    {
        Result scope = await SponsorSettingsRules.EnsureSponsorInScopeAsync(db, fundContext, command.SupplierId, ct);
        if (scope.IsFailure)
        {
            return scope;
        }

        Result sponsor = await SponsorSettingsRules.CheckSponsorAsync(suppliers, command.SupplierId, ct);
        if (sponsor.IsFailure)
        {
            return sponsor;
        }

        var by = Guid.Parse(currentUser.UserId!);
        DateTime now = timeProvider.GetUtcNow().UtcDateTime;
        SponsorSettings? row = await db.SponsorSettings.FirstOrDefaultAsync(s => s.SupplierId == command.SupplierId, ct);
        if (command.GraceDays is not int graceDays)
        {
            // RVF-LOW (A10): back to the default - the sponsor's own row goes (a settings override, not a business fact: the
            // recorded BR-007 exception, the shape of an override reset; the audit log keeps the row).
            if (row is not null)
            {
                db.SponsorSettings.Remove(row);
                await db.SaveChangesAsync(ct);
            }

            return Result.Success();
        }

        if (row is null)
        {
            Result<SponsorSettings> sponsorSettings1 = SponsorSettings.Create(command.SupplierId, graceDays, by, now).AddTo(db.SponsorSettings);
            if (sponsorSettings1.IsFailure)
            {
                return sponsorSettings1.Error;
            }

        }
        else
        {
            Result setResult = row.Set(graceDays, by, now);
            if (setResult.IsFailure)
            {
                return setResult.Error;
            }

        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal static class SponsorSettingsRules
{
    /// <summary>
    /// FIN-FIX-1 (C2): a sponsor's settings change the grace days of EVERY sponsorship it has, so
    /// only a caller who can reach all of them may read or change them: <c>Finance.Funds.AllFunds</c>, or every
    /// sponsorship of that sponsor (any status) in the caller's fund scope. A sponsor with no sponsorships needs
    /// <c>AllFunds</c>. Otherwise 404 <c>Sponsorship.NotFound</c> - never 403, like any out-of-scope sponsorship. The
    /// "total" count is deliberately unscoped: it is only compared with the scoped count, and only yes/no leaves here.
    /// </summary>
    public static async Task<Result> EnsureSponsorInScopeAsync(FinanceDbContext db, IFundContext fundContext, Guid supplierId, CancellationToken ct)
    {
        if (fundContext.HasAllFunds)
        {
            return Result.Success();
        }

        int total = await db.Sponsorships.CountAsync(s => s.SponsorSupplierId == supplierId, ct);
        int inScope = await db.Sponsorships.ApplyFundScope(fundContext).CountAsync(s => s.SponsorSupplierId == supplierId, ct);
        return total > 0 && inScope == total ? Result.Success() : Result.Failure(SponsorshipErrors.NotFound);
    }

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
