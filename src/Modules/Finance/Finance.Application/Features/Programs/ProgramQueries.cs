using Beneficiaries.Contracts;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using Finance.Contracts;
using Finance.Contracts.Programs;
using Finance.Domain.Programs;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using FluentValidation;
using Hr.Contracts;
using Inventory.Contracts;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Finance.Application.Features.Programs;

/// <summary>SE-1: the program list - fund-scoped, with this month's figures computed set-based (one query per figure kind,
/// whatever the row count).</summary>
internal sealed class GetProgramsHandler(FinanceDbContext db, IFundContext fundContext, TimeProvider clock)
    : IQueryHandler<GetProgramsQuery, IReadOnlyList<ProgramSummary>>
{
    public async Task<Result<IReadOnlyList<ProgramSummary>>> HandleAsync(GetProgramsQuery query, CancellationToken ct)
    {
        IQueryable<SupportProgram> programs = db.Programs.ApplyFundScope(fundContext).AsNoTracking();
        if (query.FundId is Guid fundId)
        {
            programs = programs.Where(p => p.FundId == fundId);
        }

        if (EnumInput.TryParseDefined(query.Status, out ProgramStatus status))
        {
            programs = programs.Where(p => p.Status == status);
        }

        if (LikePattern.Contains(query.Search) is string pattern)
        {
            programs = programs.Where(p => EF.Functions.ILike(p.NameAr, pattern, LikePattern.EscapeChar)
                || EF.Functions.ILike(p.Number, pattern, LikePattern.EscapeChar));
        }

        List<SupportProgram> rows = await programs.OrderBy(p => p.Status == ProgramStatus.Closed).ThenByDescending(p => p.IsDefault)
            .ThenBy(p => p.NameAr).ThenBy(p => p.Id).ToListAsync(ct);
        Guid[] ids = [.. rows.Select(p => p.Id)];
        Dictionary<Guid, ProgramFigures> figures = await ProgramRules.FiguresAsync(db, fundContext, ids, ProgramRules.Today(clock), ct);
        Dictionary<Guid, string> funds = await ProgramReads.FundNamesAsync(db, rows.Select(p => p.FundId), ct);

        return rows.Select(p =>
        {
            ProgramFigures f = figures[p.Id];
            return new ProgramSummary(p.Id, p.Number, p.NameAr, p.FundId, funds.GetValueOrDefault(p.FundId, "—"), p.Status.ToString(),
                p.StartDate, p.EndDate, p.SupportsCash, p.SupportsGoods, p.IsDefault, p.TargetFamilies, p.MonthlyBudget,
                f.ActiveEnrollments, f.WaitingEnrollments, f.ActiveSponsors, f.MonthlyCommitted);
        }).ToList();
    }
}

internal sealed class GetProgramsValidator : AbstractValidator<GetProgramsQuery>
{
    public GetProgramsValidator()
    {
        RuleFor(q => q.Status).Must(s => s is null || EnumInput.TryParseDefined(s, out ProgramStatus _)).WithMessage("حالة البرنامج غير صحيحة.");
        RuleFor(q => q.Search).MaximumLength(200);
    }
}

internal sealed class GetProgramHandler(
    FinanceDbContext db, IFundContext fundContext, TimeProvider clock, IProductDirectory products, IWarehouseDirectory warehouses)
    : IQueryHandler<GetProgramQuery, ProgramDetail>
{
    public async Task<Result<ProgramDetail>> HandleAsync(GetProgramQuery query, CancellationToken ct)
    {
        SupportProgram? p = await db.Programs.ApplyFundScope(fundContext).AsNoTracking().FirstOrDefaultAsync(x => x.Id == query.Id, ct);
        if (p is null)
        {
            return Domain.Errors.ProgramErrors.NotFound;
        }

        List<ProgramItem> items = await db.ProgramItems.AsNoTracking().Where(i => i.ProgramId == p.Id && i.IsActive)
            .OrderBy(i => i.CreatedAtUtc).ThenBy(i => i.Id).ToListAsync(ct);
        IReadOnlyList<ProductRef> itemRefs = items.Count == 0 ? [] : await products.GetAsync([.. items.Select(i => i.ItemId).Distinct()], ct);
        IReadOnlyList<WarehouseRef> whRefs = items.Count == 0 ? [] : await warehouses.GetAllAsync(ct);
        var productById = itemRefs.ToDictionary(r => r.Id);
        var whById = whRefs.ToDictionary(w => w.Id, w => w.NameAr);

        bool fundLocked = await db.ProgramSponsors.ApplyFundScope(db, fundContext).AnyAsync(s => s.ProgramId == p.Id, ct)
            || await db.ProgramEnrollments.ApplyFundScope(db, fundContext).AnyAsync(e => e.ProgramId == p.Id, ct);
        ProgramFigures f = (await ProgramRules.FiguresAsync(db, fundContext, [p.Id], ProgramRules.Today(clock), ct))[p.Id];
        string fund = (await ProgramReads.FundNamesAsync(db, [p.FundId], ct)).GetValueOrDefault(p.FundId, "—");

        return new ProgramDetail(
            p.Id, p.Number, p.NameAr, p.Description, p.FundId, fund, p.Status.ToString(), p.StartDate, p.EndDate, p.SupportsCash,
            p.SupportsGoods, p.AllowsCashSubstitution, p.LeadTimeDays, p.TargetFamilies, p.MonthlyBudget, p.EligibleCaseTypeIds,
            p.EligiblePriorityIds, p.MaxMonthlyIncome, p.IsDefault, p.Notes, p.CreatedAtUtc, p.ActivatedAtUtc, p.ClosedAtUtc, p.CloseReason,
            fundLocked,
            [.. items.Select(i => new ProgramItemDto(
                i.Id, i.ItemId, productById.TryGetValue(i.ItemId, out ProductRef? pr) ? pr.NameAr : "—", pr?.Sku, i.Price, i.WarehouseId,
                whById.GetValueOrDefault(i.WarehouseId, "—")))],
            f.ActiveEnrollments, f.WaitingEnrollments, f.ActiveSponsors, f.MonthlyCommitted);
    }
}

internal sealed class GetProgramSponsorsHandler(FinanceDbContext db, IFundContext fundContext, TimeProvider clock, ISupplierDirectory suppliers)
    : IQueryHandler<GetProgramSponsorsQuery, IReadOnlyList<ProgramSponsorDto>>
{
    public async Task<Result<IReadOnlyList<ProgramSponsorDto>>> HandleAsync(GetProgramSponsorsQuery query, CancellationToken ct)
    {
        Result<SupportProgram> program = await ProgramRules.LoadAsync(db, fundContext, query.ProgramId, ct);
        if (program.IsFailure)
        {
            return program.Error;
        }

        List<ProgramSponsor> rows = await db.ProgramSponsors.ApplyFundScope(db, fundContext).AsNoTracking()
            .Where(s => s.ProgramId == query.ProgramId)
            .OrderBy(s => s.Status).ThenBy(s => s.StartMonth).ThenBy(s => s.Id).ToListAsync(ct);
        Dictionary<Guid, (decimal Percent, int Count)> shares = await ProgramRules.LiveSharesAsync(db, fundContext, [query.ProgramId], ct);
        Dictionary<Guid, string> names = await ProgramReads.SupplierNamesAsync(suppliers, rows.Select(s => s.SponsorSupplierId), ct);
        DateOnly today = ProgramRules.Today(clock);

        return rows.Select(s =>
        {
            (decimal percent, int count) = shares.GetValueOrDefault(s.Id);
            return new ProgramSponsorDto(
                s.Id, s.SponsorSupplierId, names.GetValueOrDefault(s.SponsorSupplierId, "—"), s.Kind.ToString(), s.MonthlyAmount, s.StartMonth,
                s.EndMonth, s.IsEarmarked, s.Status.ToString(), s.SponsorshipId, count, ProgramRules.Required(s, percent, today), s.Notes);
        }).ToList();
    }
}

internal sealed class GetProgramEnrollmentsHandler(
    FinanceDbContext db, IFundContext fundContext, IFamilyDirectory families, ISupplierDirectory suppliers)
    : IQueryHandler<GetProgramEnrollmentsQuery, IReadOnlyList<EnrollmentDto>>
{
    public async Task<Result<IReadOnlyList<EnrollmentDto>>> HandleAsync(GetProgramEnrollmentsQuery query, CancellationToken ct)
    {
        Result<SupportProgram> program = await ProgramRules.LoadAsync(db, fundContext, query.ProgramId, ct);
        if (program.IsFailure)
        {
            return program.Error;
        }

        IQueryable<ProgramEnrollment> q = db.ProgramEnrollments.ApplyFundScope(db, fundContext).AsNoTracking()
            .Where(e => e.ProgramId == query.ProgramId);
        if (EnumInput.TryParseDefined(query.Status, out EnrollmentStatus status))
        {
            q = q.Where(e => e.Status == status);
        }

        List<ProgramEnrollment> rows = await q.OrderBy(e => e.Status).ThenBy(e => e.WaitingSince).ThenBy(e => e.JoinedOn).ThenBy(e => e.Id)
            .ToListAsync(ct);
        Guid[] ids = [.. rows.Select(e => e.Id)];
        var shareRows = await (
            from sh in db.EnrollmentShares
            join s in db.ProgramSponsors.ApplyFundScope(db, fundContext) on sh.ProgramSponsorId equals s.Id
            where sh.IsActive && ids.Contains(sh.EnrollmentId)
            select new { sh.EnrollmentId, sh.ProgramSponsorId, s.SponsorSupplierId, sh.Percent }).ToListAsync(ct);

        IReadOnlyList<FamilyRef> familyRefs = rows.Count == 0 ? [] : await families.GetAsync([.. rows.Select(e => e.FamilyId).Distinct()], ct);
        Guid[] personIds = [.. rows.Where(e => e.BeneficiaryId is not null).Select(e => e.BeneficiaryId!.Value).Distinct()];
        IReadOnlyList<BeneficiaryRef> people = personIds.Length == 0 ? [] : await families.GetBeneficiariesByIdAsync(personIds, ct);
        Dictionary<Guid, string> sponsorNames = await ProgramReads.SupplierNamesAsync(suppliers, shareRows.Select(s => s.SponsorSupplierId), ct);
        var familyById = familyRefs.ToDictionary(f => f.Id);
        var personById = people.ToDictionary(b => b.Id, b => b.FullNameAr);

        return rows.Select(e =>
        {
            List<EnrollmentShareDto> shares = [.. shareRows.Where(s => s.EnrollmentId == e.Id)
                .Select(s => new EnrollmentShareDto(s.ProgramSponsorId, sponsorNames.GetValueOrDefault(s.SponsorSupplierId, "—"), s.Percent))];
            familyById.TryGetValue(e.FamilyId, out FamilyRef? family);
            return new EnrollmentDto(
                e.Id, e.FamilyId, family?.Number ?? "—", family?.FullNameAr ?? "—", e.BeneficiaryId,
                e.BeneficiaryId is Guid b ? personById.GetValueOrDefault(b) : null, e.NeedLineId, e.Status.ToString(), e.JoinedOn,
                e.WaitingSince, e.ExitedOn, e.ExitReason, e.ExitSettlement?.ToString(), e.SponsorshipId, shares,
                Math.Max(0m, 100m - shares.Sum(s => s.Percent)), e.Notes);
        }).ToList();
    }
}

internal sealed class GetProgramEnrollmentsValidator : AbstractValidator<GetProgramEnrollmentsQuery>
{
    public GetProgramEnrollmentsValidator() =>
        RuleFor(q => q.Status).Must(s => s is null || EnumInput.TryParseDefined(s, out EnrollmentStatus _)).WithMessage("حالة التسجيل غير صحيحة.");
}

internal sealed class GetProgramHistoryHandler(FinanceDbContext db, IFundContext fundContext, IEmployeeDirectory employees)
    : IQueryHandler<GetProgramHistoryQuery, IReadOnlyList<ProgramEventDto>>
{
    public async Task<Result<IReadOnlyList<ProgramEventDto>>> HandleAsync(GetProgramHistoryQuery query, CancellationToken ct)
    {
        Result<SupportProgram> program = await ProgramRules.LoadAsync(db, fundContext, query.ProgramId, ct);
        if (program.IsFailure)
        {
            return program.Error;
        }

        List<ProgramEvent> rows = await db.ProgramEvents.AsNoTracking().Where(e => e.ProgramId == query.ProgramId)
            .OrderByDescending(e => e.AtUtc).ThenByDescending(e => e.Id).Take(500).ToListAsync(ct);
        Guid[] by = [.. rows.Where(e => e.ByEmployeeId is not null).Select(e => e.ByEmployeeId!.Value).Distinct()];
        Dictionary<Guid, string> names = by.Length == 0 ? [] : (await employees.GetAsync(by, ct)).ToDictionary(e => e.Id, e => e.FullNameAr);

        return rows.Select(e => new ProgramEventDto(
            e.Id, e.Kind.ToString(), e.SubjectId, e.Note, e.ByEmployeeId, e.ByEmployeeId is Guid id ? names.GetValueOrDefault(id) : null,
            e.AtUtc)).ToList();
    }
}

/// <summary>Name lookups the program reads share (one batch call each).</summary>
internal static class ProgramReads
{
    public static async Task<Dictionary<Guid, string>> FundNamesAsync(FinanceDbContext db, IEnumerable<Guid> fundIds, CancellationToken ct)
    {
        Guid[] ids = [.. fundIds.Distinct()];
        return ids.Length == 0 ? [] : await db.Funds.AsNoTracking().Where(f => ids.Contains(f.Id)).ToDictionaryAsync(f => f.Id, f => f.NameAr, ct);
    }

    public static async Task<Dictionary<Guid, string>> SupplierNamesAsync(ISupplierDirectory suppliers, IEnumerable<Guid> supplierIds, CancellationToken ct)
    {
        Guid[] ids = [.. supplierIds.Distinct()];
        return ids.Length == 0 ? [] : (await suppliers.GetAsync(ids, ct)).ToDictionary(s => s.Id, s => s.NameAr);
    }
}

/// <summary>Items for the program's goods list (a Finance role holds no Inventory read): names only, never stock or value.</summary>
internal sealed class GetProgramItemLookupHandler(IProductDirectory products)
    : IQueryHandler<GetProgramItemLookupQuery, IReadOnlyList<ProgramItemLookupItem>>
{
    public async Task<Result<IReadOnlyList<ProgramItemLookupItem>>> HandleAsync(GetProgramItemLookupQuery query, CancellationToken ct)
    {
        IReadOnlyList<ProductRef> rows = query.Ids is { Count: > 0 } ids
            ? await products.GetAsync([.. ids.Distinct()], ct)
            : await products.SearchAsync(query.Search, 30, true, ct);
        return rows.Select(p => new ProgramItemLookupItem(p.Id, p.Sku, p.NameAr, p.IsActive)).ToList();
    }
}

/// <summary>Main warehouses (a program's goods are issued from the inventory, never a kitchen store).</summary>
internal sealed class GetProgramWarehouseLookupHandler(IWarehouseDirectory warehouses)
    : IQueryHandler<GetProgramWarehouseLookupQuery, IReadOnlyList<ProgramWarehouseLookupItem>>
{
    public async Task<Result<IReadOnlyList<ProgramWarehouseLookupItem>>> HandleAsync(GetProgramWarehouseLookupQuery query, CancellationToken ct) =>
        (await warehouses.GetAllAsync("Main", ct)).OrderBy(w => w.NameAr).ThenBy(w => w.Id)
            .Select(w => new ProgramWarehouseLookupItem(w.Id, w.Code, w.NameAr, w.IsActive)).ToList();
}
