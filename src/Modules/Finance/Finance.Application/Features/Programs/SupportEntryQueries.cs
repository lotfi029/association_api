using Beneficiaries.Contracts;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using Finance.Application.Features.SponsorMonth;
using Finance.Application.Features.Transactions;
using Finance.Contracts;
using Finance.Contracts.Programs;
using Finance.Domain.Errors;
using Finance.Domain.Programs;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using FluentValidation;
using Inventory.Contracts;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Finance.Application.Features.Programs;

/// <summary>SE-2: the names an entry read shows - families, people, need lines, items, warehouses - one batch call each.</summary>
internal sealed record SupportEntryNames(
    IReadOnlyDictionary<Guid, FamilyRef> Families, IReadOnlyDictionary<Guid, string> People, IReadOnlyDictionary<Guid, NeedLineRef> Lines,
    IReadOnlyDictionary<Guid, ProgramItem> Items, IReadOnlyDictionary<Guid, string> Products, IReadOnlyDictionary<Guid, string> Warehouses)
{
    public static async Task<SupportEntryNames> LoadAsync(
        FinanceDbContext db, IFamilyDirectory families, INeedLineDirectory needLines, IProductDirectory products,
        IWarehouseDirectory warehouses, bool health, Guid programId, IReadOnlyCollection<ProgramEnrollment> enrollments,
        IReadOnlyCollection<SupportEntry> entries, CancellationToken ct)
    {
        Guid[] familyIds = [.. enrollments.Select(e => e.FamilyId).Distinct()];
        Guid[] personIds = [.. enrollments.Where(e => e.BeneficiaryId is not null).Select(e => e.BeneficiaryId!.Value).Distinct()];
        Guid[] lineIds = [.. entries.Where(e => e.NeedLineId is not null).Select(e => e.NeedLineId!.Value).Distinct()];

        IReadOnlyList<FamilyRef> f = familyIds.Length == 0 ? [] : await families.GetAsync(familyIds, ct);
        IReadOnlyList<BeneficiaryRef> p = personIds.Length == 0 ? [] : await families.GetBeneficiariesByIdAsync(personIds, ct);
        IReadOnlyList<NeedLineRef> l = lineIds.Length == 0 ? [] : await needLines.GetAsync(lineIds, health, ct);
        List<ProgramItem> items = await db.ProgramItems.AsNoTracking().Where(i => i.ProgramId == programId).ToListAsync(ct);
        IReadOnlyList<ProductRef> pr = items.Count == 0 ? [] : await products.GetAsync([.. items.Select(i => i.ItemId).Distinct()], ct);
        IReadOnlyList<WarehouseRef> wh = items.Count == 0 ? [] : await warehouses.GetAllAsync(ct);

        return new SupportEntryNames(
            f.ToDictionary(x => x.Id), p.ToDictionary(x => x.Id, x => x.FullNameAr), l.ToDictionary(x => x.Id), items.ToDictionary(i => i.Id),
            pr.ToDictionary(x => x.Id, x => x.NameAr), wh.ToDictionary(x => x.Id, x => x.NameAr));
    }

    public ProgramItem? Item(SupportEntry e) => e.ProgramItemId is Guid id ? Items.GetValueOrDefault(id) : null;
}

internal sealed class GetSupportEntriesHandler(
    FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider clock, IFamilyDirectory families,
    INeedLineDirectory needLines, IProductDirectory products, IWarehouseDirectory warehouses)
    : IQueryHandler<GetSupportEntriesQuery, IReadOnlyList<SupportEntryDto>>
{
    public async Task<Result<IReadOnlyList<SupportEntryDto>>> HandleAsync(GetSupportEntriesQuery query, CancellationToken ct)
    {
        Result<SupportProgram> program = await ProgramRules.LoadAsync(db, fundContext, query.ProgramId, ct);
        if (program.IsFailure)
        {
            return program.Error;
        }

        IQueryable<SupportEntry> q = db.SupportEntries.ApplyFundScope(db, fundContext).AsNoTracking().Where(e => e.ProgramId == query.ProgramId);
        if (query.EnrollmentId is Guid enrollmentId)
        {
            q = q.Where(e => e.EnrollmentId == enrollmentId);
        }

        if (EnumInput.TryParseDefined(query.Status, out SupportEntryStatus status))
        {
            q = q.Where(e => e.Status == status);
        }

        List<SupportEntry> rows = await q.OrderBy(e => e.Status).ThenBy(e => e.StartDate).ThenBy(e => e.Id).ToListAsync(ct);
        Guid[] enrollmentIds = [.. rows.Select(e => e.EnrollmentId).Distinct()];
        List<ProgramEnrollment> enrollments = await db.ProgramEnrollments.ApplyFundScope(db, fundContext).AsNoTracking()
            .Where(e => enrollmentIds.Contains(e.Id)).ToListAsync(ct);
        SupportEntryNames names = await SupportEntryNames.LoadAsync(
            db, families, needLines, products, warehouses, SponsorMonthAccess.Health(currentUser), query.ProgramId, enrollments, rows, ct);
        var enrollmentById = enrollments.ToDictionary(e => e.Id);
        DateOnly today = ProgramRules.Today(clock);

        return rows.Where(r => enrollmentById.ContainsKey(r.EnrollmentId)).Select(r =>
        {
            ProgramEnrollment e = enrollmentById[r.EnrollmentId];
            names.Families.TryGetValue(e.FamilyId, out FamilyRef? family);
            NeedLineRef? line = r.NeedLineId is Guid l ? names.Lines.GetValueOrDefault(l) : null;
            ProgramItem? item = names.Item(r);
            DateOnly? next = r.Status == SupportEntryStatus.Active
                ? SupportSchedule.Occurrences(r.Frequency, r.StartDate, r.EndDate, today, today.AddDays(400)).Select(d => (DateOnly?)d).FirstOrDefault()
                : null;
            return new SupportEntryDto(
                r.Id, r.EnrollmentId, e.FamilyId, family?.Number ?? "—", family?.FullNameAr ?? "—", e.BeneficiaryId,
                e.BeneficiaryId is Guid b ? names.People.GetValueOrDefault(b) : null, r.NeedLineId, line?.NeedNumber, line?.CategoryNameAr,
                r.Kind.ToString(), r.Amount, r.ProgramItemId, item?.ItemId, item is null ? null : names.Products.GetValueOrDefault(item.ItemId, "—"),
                r.Quantity, r.StartDate, r.EndDate, r.Frequency.ToString(), r.Status.ToString(), next, r.Notes);
        }).ToList();
    }
}

internal sealed class GetSupportEntriesValidator : AbstractValidator<GetSupportEntriesQuery>
{
    public GetSupportEntriesValidator() =>
        RuleFor(q => q.Status).Must(s => s is null || EnumInput.TryParseDefined(s, out SupportEntryStatus _)).WithMessage("حالة البند غير صحيحة.");
}

/// <summary>SE-2: the due list. Computed, never stored: every Active entry of an Active enrollment of an Active program yields
/// its occurrences in [from, to]. Order: the family's priority (rank, none last), urgent need lines first, then the due date,
/// the family number and the entry. Availability runs down that order - cash against the fund's free money, goods per
/// (item, warehouse) against the balance minus draft issues - so the top of the list is served first. A fixed number of
/// queries whatever the row count.</summary>
internal sealed class GetProgramDueHandler(
    FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider clock, IFamilyDirectory families,
    INeedLineDirectory needLines, IProductDirectory products, IWarehouseDirectory warehouses, IStockAvailabilityReader stock)
    : IQueryHandler<GetProgramDueQuery, ProgramDueList>
{
    public const int MaxRangeDays = 366;
    public const int MaxRows = 10_000;

    public async Task<Result<ProgramDueList>> HandleAsync(GetProgramDueQuery query, CancellationToken ct)
    {
        if (query.To < query.From || query.To.DayNumber - query.From.DayNumber > MaxRangeDays - 1)
        {
            return ProgramErrors.DueRangeInvalid;
        }

        Result<SupportProgram> loaded = await ProgramRules.LoadAsync(db, fundContext, query.ProgramId, ct);
        if (loaded.IsFailure)
        {
            return loaded.Error;
        }

        SupportProgram program = loaded.Value!;
        DateOnly today = ProgramRules.Today(clock);

        List<SupportEntry> entries = program.Status != ProgramStatus.Active ? [] : await (
                from s in db.SupportEntries.ApplyFundScope(db, fundContext).AsNoTracking()
                join e in db.ProgramEnrollments on s.EnrollmentId equals e.Id
                where s.ProgramId == program.Id && s.Status == SupportEntryStatus.Active && e.Status == EnrollmentStatus.Active
                    && s.StartDate <= query.To && (s.EndDate == null || s.EndDate >= query.From)
                select s)
            .ToListAsync(ct);

        Guid[] entryIds = [.. entries.Select(e => e.Id)];
        var takenRows = entryIds.Length == 0 ? [] : await db.ProgramOrderLines.AsNoTracking()
            .Where(l => l.IsActive && l.SupportEntryId != null && entryIds.Contains(l.SupportEntryId.Value))
            .Select(l => new { Entry = l.SupportEntryId!.Value, Due = l.DueDate!.Value }).ToListAsync(ct);
        var taken = takenRows.Select(t => (t.Entry, t.Due)).ToHashSet();

        var occurrences = new List<(SupportEntry Entry, DateOnly Due)>();
        foreach (SupportEntry entry in entries)
        {
            foreach (DateOnly due in SupportSchedule.Occurrences(entry.Frequency, entry.StartDate, entry.EndDate, query.From, query.To))
            {
                if (taken.Contains((entry.Id, due)))
                {
                    continue;
                }

                DateOnly listedFrom = due.AddDays(-program.LeadTimeDays);
                if (query.ListedOnly && listedFrom > today)
                {
                    continue;
                }

                occurrences.Add((entry, due));
                if (occurrences.Count > MaxRows)
                {
                    return ProgramErrors.DueTooLarge;
                }
            }
        }

        Guid[] enrollmentIds = [.. entries.Select(e => e.EnrollmentId).Distinct()];
        List<ProgramEnrollment> enrollments = enrollmentIds.Length == 0 ? [] : await db.ProgramEnrollments.ApplyFundScope(db, fundContext)
            .AsNoTracking().Where(e => enrollmentIds.Contains(e.Id)).ToListAsync(ct);
        SupportEntryNames names = await SupportEntryNames.LoadAsync(
            db, families, needLines, products, warehouses, SponsorMonthAccess.Health(currentUser), program.Id, enrollments, entries, ct);
        var enrollmentById = enrollments.ToDictionary(e => e.Id);
        IReadOnlyDictionary<Guid, PriorityRef> priorities = enrollments.Count == 0
            ? new Dictionary<Guid, PriorityRef>()
            : await families.GetPrioritiesAsync([.. enrollments.Select(e => e.FamilyId).Distinct()], ct);

        var keys = occurrences.Select(o => names.Item(o.Entry)).Where(i => i is not null)
            .Select(i => new StockKey(i!.ItemId, i.WarehouseId)).Distinct().ToList();
        IReadOnlyList<StockAvailability> stockRows = keys.Count == 0 ? [] : await stock.GetAsync(keys, ct);
        var stockByKey = stockRows.ToDictionary(s => (s.ItemId, s.WarehouseId));
        decimal cashAvailable = await CashAvailableAsync(program.FundId, ct);
        ProgramFunding funding = await ProgramFunding.LoadAsync(db, program, stock, keys, ct);

        var ordered = occurrences.Where(o => enrollmentById.ContainsKey(o.Entry.EnrollmentId)).Select(o =>
        {
            ProgramEnrollment e = enrollmentById[o.Entry.EnrollmentId];
            PriorityRef? priority = priorities.GetValueOrDefault(e.FamilyId);
            NeedLineRef? line = o.Entry.NeedLineId is Guid l ? names.Lines.GetValueOrDefault(l) : null;
            names.Families.TryGetValue(e.FamilyId, out FamilyRef? family);
            return (o.Entry, o.Due, Enrollment: e, Priority: priority, Line: line, Family: family);
        })
            .OrderBy(x => x.Priority is null ? 1 : 0).ThenBy(x => x.Priority?.Rank ?? int.MaxValue)
            .ThenByDescending(x => x.Line?.IsUrgent ?? false)
            .ThenBy(x => x.Due).ThenBy(x => x.Family?.Number ?? string.Empty, StringComparer.Ordinal).ThenBy(x => x.Entry.Id)
            .ToList();

        decimal cashLeft = cashAvailable;
        var goodsLeft = new Dictionary<(Guid, Guid), decimal>();
        var rows = new List<DueRow>(ordered.Count);
        foreach ((SupportEntry Entry, DateOnly Due, ProgramEnrollment Enrollment, PriorityRef? Priority, NeedLineRef? Line, FamilyRef? Family) x in ordered)
        {
            SupportEntry s = x.Entry;
            ProgramItem? item = names.Item(s);
            decimal? unitValue = null;
            decimal value;
            decimal available;
            decimal shortage;
            string rowFunding;
            if (s.Kind == SupportKind.Cash || item is null)
            {
                decimal amount = s.Amount ?? 0m;
                value = amount;
                available = Math.Max(0m, cashLeft);
                shortage = Math.Max(0m, amount - available);
                cashLeft -= amount;
                rowFunding = amount <= 0m ? "Held" : funding.PreviewCash(s.EnrollmentId, amount);
            }
            else
            {
                (Guid ItemId, Guid WarehouseId) key = (item.ItemId, item.WarehouseId);
                stockByKey.TryGetValue(key, out StockAvailability? st);
                if (!goodsLeft.TryGetValue(key, out decimal left))
                {
                    left = st is null ? 0m : Math.Max(0m, st.ActualQty - st.DraftIssueQty);
                }

                decimal qty = s.Quantity ?? 0m;
                unitValue = item.Price ?? st?.ValuationRate;
                value = decimal.Round(qty * (unitValue ?? 0m), 2);
                available = Math.Max(0m, left);
                shortage = Math.Max(0m, qty - available);
                goodsLeft[key] = left - qty;
                rowFunding = qty > 0m && funding.PlanGoods(item.ItemId, item.WarehouseId, qty) ? nameof(LineFunding.Stock) : "Held";
            }

            DateOnly listedFrom = x.Due.AddDays(-program.LeadTimeDays);
            rows.Add(new DueRow(
                s.Id, x.Due, listedFrom, listedFrom <= today, x.Due < today, s.EnrollmentId, x.Enrollment.FamilyId, x.Family?.Number ?? "—",
                x.Family?.FullNameAr ?? "—", x.Enrollment.BeneficiaryId,
                x.Enrollment.BeneficiaryId is Guid b ? names.People.GetValueOrDefault(b) : null, s.NeedLineId, x.Line?.NeedNumber,
                x.Line?.CategoryNameAr, x.Line?.IsUrgent ?? false, x.Priority?.Id, x.Priority?.NameAr, x.Priority?.Rank, x.Priority?.ColorToken,
                s.Kind.ToString(), s.Frequency.ToString(), s.Amount, s.ProgramItemId, item?.ItemId,
                item is null ? null : names.Products.GetValueOrDefault(item.ItemId, "—"), item?.WarehouseId,
                item is null ? null : names.Warehouses.GetValueOrDefault(item.WarehouseId, "—"), s.Quantity, unitValue, value, available,
                shortage, rowFunding));
        }

        decimal cashRequired = rows.Where(r => r.Kind == nameof(SupportKind.Cash)).Sum(r => r.Value);
        List<DueGoodsTotal> goods = [.. rows.Where(r => r.ItemId is not null)
            .GroupBy(r => (ItemId: r.ItemId!.Value, WarehouseId: r.WarehouseId!.Value))
            .Select(g =>
            {
                stockByKey.TryGetValue(g.Key, out StockAvailability? st);
                decimal held = st is null ? 0m : Math.Max(0m, st.ActualQty - st.DraftIssueQty);
                decimal required = g.Sum(r => r.Quantity ?? 0m);
                return new DueGoodsTotal(
                    g.Key.ItemId, g.First().ItemNameAr ?? "—", g.Key.WarehouseId, g.First().WarehouseNameAr ?? "—", required, held,
                    Math.Max(0m, required - held), g.Sum(r => r.Value));
            })
            .OrderBy(t => t.ItemNameAr, StringComparer.Ordinal).ThenBy(t => t.ItemId).ThenBy(t => t.WarehouseId)];

        return new ProgramDueList(
            program.Id, query.From, query.To, today, program.LeadTimeDays, cashRequired, cashAvailable,
            Math.Max(0m, cashRequired - cashAvailable), goods.Sum(g => g.Value), goods, rows);
    }

    /// <summary>The fund's free money: its active accounts' balance minus what pending documents already reserve.</summary>
    private async Task<decimal> CashAvailableAsync(Guid fundId, CancellationToken ct)
    {
        var accounts = await db.FinancialAccounts.AsNoTracking().ApplyFundScope(fundContext)
            .Where(a => a.FundId == fundId && a.IsActive).Select(a => new { a.Id, a.Balance }).ToListAsync(ct);
        decimal total = 0m;
        foreach (var a in accounts)
        {
            total += a.Balance - await TransactionRules.PendingOutflowAsync(db, a.Id, Guid.Empty, ct);
        }

        return Math.Max(0m, total);
    }
}

internal sealed class GetEnrollmentNeedLinesHandler(
    FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, INeedLineDirectory needLines)
    : IQueryHandler<GetEnrollmentNeedLinesQuery, IReadOnlyList<ProgramNeedLineOption>>
{
    public async Task<Result<IReadOnlyList<ProgramNeedLineOption>>> HandleAsync(GetEnrollmentNeedLinesQuery query, CancellationToken ct)
    {
        Result<SupportProgram> program = await ProgramRules.LoadAsync(db, fundContext, query.ProgramId, ct);
        if (program.IsFailure)
        {
            return program.Error;
        }

        ProgramEnrollment? enrollment = await db.ProgramEnrollments.ApplyFundScope(db, fundContext).AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == query.EnrollmentId && e.ProgramId == query.ProgramId, ct);
        if (enrollment is null)
        {
            return ProgramErrors.EnrollmentNotFound;
        }

        IReadOnlyList<NeedLineRef> lines = await needLines.GetOpenForFamilyAsync(enrollment.FamilyId, SponsorMonthAccess.Health(currentUser), ct);
        return lines.Where(l => enrollment.BeneficiaryId is null || l.BeneficiaryId is null || l.BeneficiaryId == enrollment.BeneficiaryId)
            .Select(l => new ProgramNeedLineOption(l.Id, l.NeedNumber, l.CategoryNameAr, l.BeneficiaryId, l.Status, l.IsUrgent)).ToList();
    }
}
