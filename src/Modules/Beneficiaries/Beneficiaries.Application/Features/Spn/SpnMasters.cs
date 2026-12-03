using Beneficiaries.Contracts;
using Beneficiaries.Domain.Errors;
using Beneficiaries.Domain.Sponsorships;
using Beneficiaries.Infrastructure;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using Finance.Contracts.Funds;
using FluentValidation;
using Inventory.Contracts;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Beneficiaries.Application.Features.Spn;

// ---------- duration types ----------

internal sealed class GetSpnDurationTypesHandler(BeneficiariesDbContext db)
    : IQueryHandler<GetSpnDurationTypesQuery, IReadOnlyList<SpnDurationTypeItem>>
{
    public async Task<Result<IReadOnlyList<SpnDurationTypeItem>>> HandleAsync(GetSpnDurationTypesQuery query, CancellationToken ct)
    {
        List<DurationType> rows = await db.DurationTypes.AsNoTracking()
            .Where(d => query.IncludeInactive || d.IsActive)
            .OrderBy(d => d.SortOrder).ThenBy(d => d.NameAr).ThenBy(d => d.Id)
            .ToListAsync(ct);
        return rows.Select(d => new SpnDurationTypeItem(d.Id, d.NameAr, d.Unit.ToString(), d.Every, d.SortOrder, d.IsActive)).ToList();
    }
}

internal sealed class SpnDurationTypeValidator : AbstractValidator<CreateSpnDurationTypeCommand>
{
    public SpnDurationTypeValidator()
    {
        RuleFor(x => x.NameAr).NotEmpty().WithMessage("الاسم مطلوب.").MaximumLength(100).WithMessage("الاسم 100 حرف على الأكثر.");
        RuleFor(x => x.Unit).Must(u => SpnRules.TryParse<DurationUnit>(u, out _)).WithMessage("الوحدة يوم أو أسبوع أو شهر أو سنة.");
        RuleFor(x => x.Every).InclusiveBetween(1, 366).WithMessage("التكرار بين 1 و366.");
        RuleFor(x => x.SortOrder).InclusiveBetween(0, 10_000).WithMessage("الترتيب بين 0 و10000.");
    }
}

internal sealed class SpnDurationTypeUpdateValidator : AbstractValidator<UpdateSpnDurationTypeCommand>
{
    public SpnDurationTypeUpdateValidator()
    {
        RuleFor(x => x.NameAr).NotEmpty().WithMessage("الاسم مطلوب.").MaximumLength(100).WithMessage("الاسم 100 حرف على الأكثر.");
        RuleFor(x => x.Unit).Must(u => SpnRules.TryParse<DurationUnit>(u, out _)).WithMessage("الوحدة يوم أو أسبوع أو شهر أو سنة.");
        RuleFor(x => x.Every).InclusiveBetween(1, 366).WithMessage("التكرار بين 1 و366.");
        RuleFor(x => x.SortOrder).InclusiveBetween(0, 10_000).WithMessage("الترتيب بين 0 و10000.");
    }
}

internal sealed class CreateSpnDurationTypeHandler(BeneficiariesDbContext db) : ICommandHandler<CreateSpnDurationTypeCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateSpnDurationTypeCommand command, CancellationToken ct)
    {
        SpnRules.TryParse(command.Unit, out DurationUnit unit);
        string name = command.NameAr.Trim();
        if (await db.DurationTypes.AnyAsync(d => d.NameAr == name, ct))
        {
            return SponsorErrors.NameTaken;
        }

        Result<DurationType> created = DurationType.Create(name, unit, command.Every, command.SortOrder);
        if (created.IsFailure)
        {
            return created.Error;
        }

        db.DurationTypes.Add(created.Value!);
        await db.SaveChangesAsync(ct);
        return created.Value!.Id;
    }
}

internal sealed class UpdateSpnDurationTypeHandler(BeneficiariesDbContext db) : ICommandHandler<UpdateSpnDurationTypeCommand>
{
    public async Task<Result> HandleAsync(UpdateSpnDurationTypeCommand command, CancellationToken ct)
    {
        DurationType? row = await db.DurationTypes.FirstOrDefaultAsync(d => d.Id == command.Id, ct);
        if (row is null)
        {
            return SponsorErrors.DurationTypeNotFound;
        }

        string name = command.NameAr.Trim();
        if (await db.DurationTypes.AnyAsync(d => d.Id != command.Id && d.NameAr == name, ct))
        {
            return SponsorErrors.NameTaken;
        }

        SpnRules.TryParse(command.Unit, out DurationUnit unit);
        Result updated = row.Update(name, unit, command.Every, command.SortOrder, command.IsActive);
        if (updated.IsFailure)
        {
            return updated;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

// ---------- settings ----------

internal sealed class GetSpnSettingsHandler(BeneficiariesDbContext db) : IQueryHandler<GetSpnSettingsQuery, SpnSettings>
{
    public async Task<Result<SpnSettings>> HandleAsync(GetSpnSettingsQuery query, CancellationToken ct)
    {
        SponsorEngineSettings s = await SpnRules.SettingsAsync(db, ct);
        return new SpnSettings(s.MonthSwitchDay, s.GraceDays, s.ApprovalLimit, s.UpdatedAtUtc);
    }
}

internal sealed class UpdateSpnSettingsValidator : AbstractValidator<UpdateSpnSettingsCommand>
{
    public UpdateSpnSettingsValidator()
    {
        RuleFor(x => x.MonthSwitchDay).InclusiveBetween(1, 28).WithMessage("يوم تبديل الشهر بين 1 و28.");
        RuleFor(x => x.GraceDays).InclusiveBetween(0, 60).WithMessage("أيام السماح بين 0 و60.");
        RuleFor(x => x.ApprovalLimit).InclusiveBetween(0, 10_000_000).WithMessage("حد الاعتماد بين 0 و10,000,000.")
            .PrecisionScale(18, 2, true).WithMessage("حد الاعتماد بمنزلتين عشريتين على الأكثر.");
    }
}

internal sealed class UpdateSpnSettingsHandler(BeneficiariesDbContext db, TimeProvider timeProvider) : ICommandHandler<UpdateSpnSettingsCommand>
{
    public async Task<Result> HandleAsync(UpdateSpnSettingsCommand command, CancellationToken ct)
    {
        SponsorEngineSettings? row = await db.SponsorSettings.FirstOrDefaultAsync(s => s.Id == SponsorEngineSettings.RowId, ct);
        if (row is null)
        {
            row = SponsorEngineSettings.Default();
            db.SponsorSettings.Add(row);
        }

        Result updated = row.Update(command.MonthSwitchDay, command.GraceDays, command.ApprovalLimit, timeProvider.GetUtcNow().UtcDateTime);
        if (updated.IsFailure)
        {
            return updated;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

// ---------- lookups (names only) ----------

internal sealed class GetSpnFundsHandler(IFundDirectory funds) : IQueryHandler<GetSpnFundsQuery, IReadOnlyList<SpnFundItem>>
{
    public async Task<Result<IReadOnlyList<SpnFundItem>>> HandleAsync(GetSpnFundsQuery query, CancellationToken ct)
    {
        IReadOnlyList<FundRef> rows = await funds.ListAsync(query.ActiveOnly, ct);
        return rows.OrderBy(f => f.NameAr).ThenBy(f => f.Id).Select(f => new SpnFundItem(f.Id, f.Code, f.NameAr, f.IsActive)).ToList();
    }
}

internal sealed class GetSpnSponsorsValidator : AbstractValidator<GetSpnSponsorsQuery>
{
    public GetSpnSponsorsValidator()
    {
        RuleFor(x => x.Ids).Must(ids => ids is null || ids.Count <= 150).WithMessage("150 معرّفًا على الأكثر.");
        RuleFor(x => x.Search).MaximumLength(100).WithMessage("البحث 100 حرف على الأكثر.");
    }
}

internal sealed class GetSpnSponsorsHandler(ISupplierDirectory suppliers) : IQueryHandler<GetSpnSponsorsQuery, IReadOnlyList<SpnSponsorItem>>
{
    public async Task<Result<IReadOnlyList<SpnSponsorItem>>> HandleAsync(GetSpnSponsorsQuery query, CancellationToken ct)
    {
        if (query.Ids is { Count: > 0 } ids)
        {
            IReadOnlyList<SupplierRef> refs = await suppliers.GetAsync(ids, ct);
            var contacts = (await suppliers.GetContactsAsync(ids, ct)).ToDictionary(c => c.Id);
            return refs.Where(r => r.SupplierType != SpnSponsors.Vendor)
                .Select(r => new SpnSponsorItem(r.Id, r.NameAr, r.SupplierType, contacts.GetValueOrDefault(r.Id)?.Phone, r.IsActive))
                .OrderBy(r => r.NameAr).ToList();
        }

        string? search = string.IsNullOrWhiteSpace(query.Search) ? null : query.Search.Trim();
        IReadOnlyList<SupplierDonorRef> donors = await suppliers.ListDonorsAsync(ct);
        return donors
            .Where(d => d.SupplierType != SpnSponsors.Vendor && (!query.ActiveOnly || d.IsActive))
            .Where(d => search is null || d.NameAr.Contains(search, StringComparison.OrdinalIgnoreCase) || (d.Phone?.Contains(search) ?? false))
            .OrderBy(d => d.NameAr).ThenBy(d => d.Id).Take(50)
            .Select(d => new SpnSponsorItem(d.Id, d.NameAr, d.SupplierType, d.Phone, d.IsActive)).ToList();
    }
}

internal static class SpnSponsors
{
    public const string Vendor = "Vendor";

    /// <summary>A sponsor must exist, be active and not be a vendor.</summary>
    public static async Task<Result> CheckAsync(ISupplierDirectory suppliers, Guid supplierId, CancellationToken ct)
    {
        SupplierRef? found = (await suppliers.GetAsync([supplierId], ct)).FirstOrDefault();
        return found is null || !found.IsActive || found.SupplierType == Vendor ? SponsorErrors.SponsorNotFound : Result.Success();
    }

    /// <summary>SPN-R: a need's sponsor recipient must exist and be a donor; active too when the need is new (A3, A4).</summary>
    public static async Task<Result> CheckRecipientAsync(ISupplierDirectory suppliers, Guid supplierId, bool mustBeActive, CancellationToken ct)
    {
        SupplierRef? found = (await suppliers.GetAsync([supplierId], ct)).FirstOrDefault();
        if (found is null)
        {
            return SponsorErrors.RecipientSupplierNotFound;
        }

        if (found.SupplierType == Vendor)
        {
            return SponsorErrors.RecipientSupplierVendor;
        }

        return mustBeActive && !found.IsActive ? SponsorErrors.RecipientSupplierInactive : Result.Success();
    }
}

internal sealed class GetSpnItemsValidator : AbstractValidator<GetSpnItemsQuery>
{
    public GetSpnItemsValidator()
    {
        RuleFor(x => x.Ids).Must(ids => ids is null || ids.Count <= 150).WithMessage("150 معرّفًا على الأكثر.");
        RuleFor(x => x.Search).MaximumLength(100).WithMessage("البحث 100 حرف على الأكثر.");
    }
}

internal sealed class GetSpnItemsHandler(IProductDirectory products) : IQueryHandler<GetSpnItemsQuery, IReadOnlyList<SpnItemRef>>
{
    public async Task<Result<IReadOnlyList<SpnItemRef>>> HandleAsync(GetSpnItemsQuery query, CancellationToken ct)
    {
        IReadOnlyList<ProductRef> rows = query.Ids is { Count: > 0 } ids
            ? await products.GetAsync(ids, ct)
            : await products.SearchAsync(query.Search, 30, true, ct);
        return rows.Select(p => new SpnItemRef(p.Id, p.Sku, p.NameAr, p.UnitNameAr, p.AllowsFractions, p.IsActive)).ToList();
    }
}

internal sealed class GetSpnWarehousesHandler(IWarehouseDirectory warehouses) : IQueryHandler<GetSpnWarehousesQuery, IReadOnlyList<SpnWarehouseItem>>
{
    public async Task<Result<IReadOnlyList<SpnWarehouseItem>>> HandleAsync(GetSpnWarehousesQuery query, CancellationToken ct)
    {
        IReadOnlyList<WarehouseRef> rows = await warehouses.GetAllAsync("Main", ct);
        return rows.Where(w => w.KitchenId is null).OrderBy(w => w.NameAr).ThenBy(w => w.Id)
            .Select(w => new SpnWarehouseItem(w.Id, w.Code, w.NameAr, w.IsActive)).ToList();
    }
}

internal sealed class GetSpnInventoryRateHandler(IStockAvailabilityReader stock) : IQueryHandler<GetSpnInventoryRateQuery, SpnInventoryRate>
{
    public async Task<Result<SpnInventoryRate>> HandleAsync(GetSpnInventoryRateQuery query, CancellationToken ct)
    {
        StockAvailability? row = (await stock.GetAsync([new StockKey(query.ItemId, query.WarehouseId)], ct)).FirstOrDefault();
        return row is null
            ? new SpnInventoryRate(query.ItemId, query.WarehouseId, 0, 0)
            : new SpnInventoryRate(query.ItemId, query.WarehouseId, row.ValuationRate, Math.Max(0, row.ActualQty - row.DraftIssueQty));
    }
}
