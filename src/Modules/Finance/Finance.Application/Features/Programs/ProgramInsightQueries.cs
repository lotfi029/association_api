using Beneficiaries.Contracts;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using Finance.Contracts;
using Finance.Contracts.Programs;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Domain.Programs;
using Finance.Domain.Transactions;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using FluentValidation;
using Inventory.Contracts;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Finance.Application.Features.Programs;

/// <summary>One goods contribution and what its donation receipt says about it.</summary>
internal sealed record CountedGoods(ProgramGoodsContribution Row, string Status, ProgramIssueRef? Receipt)
{
    public bool IsCounted => Status == ProgramGoodsCounting.Counted;
}

/// <summary>
/// SE-4: the one place goods contributions are counted. A contribution counts toward its sponsor once its donation receipt is
/// submitted (Counted), is Void once the receipt is cancelled, and Pending otherwise. Computed on read, never stored. The
/// caller loaded the program through its fund scope.
/// </summary>
internal static class ProgramGoodsCounting
{
    public const string Pending = "Pending";
    public const string Counted = "Counted";
    public const string Void = "Void";

    public static async Task<List<CountedGoods>> LoadAsync(
        FinanceDbContext db, IProgramIssueReader issues, Guid programId, Guid? supplierId, CancellationToken ct)
    {
        IQueryable<ProgramGoodsContribution> q = db.ProgramGoodsContributions.AsNoTracking().Where(c => c.ProgramId == programId);
        if (supplierId is Guid s)
        {
            q = q.Where(c => c.SponsorSupplierId == s);
        }

        List<ProgramGoodsContribution> rows = await q.ToListAsync(ct);
        if (rows.Count == 0)
        {
            return [];
        }

        var receipts = (await issues.GetDonationsAsync([.. rows.Select(r => r.Id)], ct))
            .ToDictionary(r => r.GroupId);
        return [.. rows.Select(r =>
        {
            ProgramIssueRef? receipt = receipts.GetValueOrDefault(r.Id);
            string status = receipt?.Status switch
            {
                "Submitted" => Counted,
                "Cancelled" => Void,
                _ => Pending,
            };
            return new CountedGoods(r, status, receipt);
        })];
    }
}

internal sealed class GetGoodsContributionsHandler(
    FinanceDbContext db, IFundContext fundContext, IProgramIssueReader issues, ISupplierDirectory suppliers, IProductDirectory products,
    IWarehouseDirectory warehouses) : IQueryHandler<GetGoodsContributionsQuery, IReadOnlyList<GoodsContributionDto>>
{
    public async Task<Result<IReadOnlyList<GoodsContributionDto>>> HandleAsync(GetGoodsContributionsQuery query, CancellationToken ct)
    {
        Result<SupportProgram> loaded = await ProgramRules.LoadAsync(db, fundContext, query.ProgramId, ct);
        if (loaded.IsFailure)
        {
            return loaded.Error;
        }

        List<CountedGoods> rows = await ProgramGoodsCounting.LoadAsync(db, issues, query.ProgramId, query.SupplierId, ct);
        if (rows.Count == 0)
        {
            return Array.Empty<GoodsContributionDto>();
        }

        Dictionary<Guid, string> sponsorNames = await ProgramReads.SupplierNamesAsync(suppliers, rows.Select(r => r.Row.SponsorSupplierId), ct);
        var itemNames = (await products.GetAsync([.. rows.Select(r => r.Row.ItemId).Distinct()], ct))
            .ToDictionary(p => p.Id, p => p.NameAr);
        var warehouseNames = (await warehouses.GetAllAsync("All", ct)).ToDictionary(w => w.Id, w => w.NameAr);

        return rows.OrderByDescending(r => r.Row.ReceivedOn).ThenByDescending(r => r.Row.CreatedAtUtc).ThenBy(r => r.Row.Id)
            .Select(r => new GoodsContributionDto(
                r.Row.Id, r.Row.SponsorSupplierId, sponsorNames.GetValueOrDefault(r.Row.SponsorSupplierId) ?? "—", r.Row.ItemId,
                itemNames.GetValueOrDefault(r.Row.ItemId) ?? "—", r.Row.WarehouseId, warehouseNames.GetValueOrDefault(r.Row.WarehouseId) ?? "—",
                r.Row.Quantity, r.Row.UnitValue, r.Row.Value, r.Row.ReceivedOn, r.Row.Notes, r.Status, r.Receipt?.DocumentId,
                r.Receipt?.Number, r.Row.CreatedAtUtc))
            .ToList();
    }
}

/// <summary>Cash a program received from its sponsors (approved, unreversed contributions), by sponsor and date.</summary>
internal static class ProgramCash
{
    public static async Task<List<(Guid Supplier, DateOnly Date, string Number, decimal Amount, string? Notes)>> LoadAsync(
        FinanceDbContext db, IFundContext fundContext, Guid programId, Guid? supplierId, DateOnly from, DateOnly to, CancellationToken ct)
    {
        IQueryable<FinancialTransaction> q = db.FinancialTransactions.ApplyFundScope(fundContext).AsNoTracking()
            .Where(t => t.ProgramId == programId && t.Type == TransactionType.Income && t.Status == TransactionStatus.Approved
                && t.ReversedByTransactionId == null && t.SourceSupplierId != null && t.Date >= from && t.Date <= to);
        if (supplierId is Guid s)
        {
            q = q.Where(t => t.SourceSupplierId == s);
        }

        var rows = await q.Select(t => new { Supplier = t.SourceSupplierId!.Value, t.Date, t.Number, t.Amount, t.Notes }).ToListAsync(ct);
        return [.. rows.Select(r => (r.Supplier, r.Date, r.Number, r.Amount, r.Notes))];
    }
}

internal sealed class GetSponsorStatementHandler(
    FinanceDbContext db, IFundContext fundContext, IProgramIssueReader issues, ISupplierDirectory suppliers, IFamilyDirectory families,
    IProductDirectory products, TimeProvider clock) : IQueryHandler<GetSponsorStatementQuery, SponsorStatement>
{
    public const int MaxMonths = 24;

    public async Task<Result<SponsorStatement>> HandleAsync(GetSponsorStatementQuery query, CancellationToken ct)
    {
        Result<SupportProgram> loaded = await ProgramRules.LoadAsync(db, fundContext, query.ProgramId, ct);
        if (loaded.IsFailure)
        {
            return loaded.Error;
        }

        SupportProgram program = loaded.Value!;
        ProgramSponsor? sponsor = await db.ProgramSponsors.ApplyFundScope(db, fundContext).AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == query.CommitmentId && s.ProgramId == program.Id, ct);
        if (sponsor is null)
        {
            return ProgramErrors.SponsorNotFound;
        }

        if (sponsor.SponsorshipId is not null)
        {
            return ProgramErrors.CommitmentLinked;
        }

        DateOnly today = ProgramRules.Today(clock);
        DateOnly to = ProgramSponsor.MonthOf(query.To ?? today);
        DateOnly from = ProgramSponsor.MonthOf(query.From ?? to.AddMonths(-5));
        int months = (to.Year - from.Year) * 12 + to.Month - from.Month + 1;
        if (months < 1 || months > MaxMonths)
        {
            return ProgramErrors.StatementRangeInvalid;
        }

        DateOnly end = to.AddMonths(1).AddDays(-1);
        Dictionary<Guid, (decimal Percent, int Count)> live = await ProgramRules.LiveSharesAsync(db, fundContext, [program.Id], ct);
        decimal livePercent = live.TryGetValue(sponsor.Id, out (decimal Percent, int Count) v) ? v.Percent : 0m;

        List<(Guid Supplier, DateOnly Date, string Number, decimal Amount, string? Notes)> cash = await ProgramCash.LoadAsync(db, fundContext, program.Id, sponsor.SponsorSupplierId, from, end, ct);
        var goods = (await ProgramGoodsCounting.LoadAsync(db, issues, program.Id, sponsor.SponsorSupplierId, ct))
            .Where(g => g.IsCounted && g.Row.ReceivedOn >= from && g.Row.ReceivedOn <= end).ToList();

        var monthRows = new List<StatementMonth>();
        decimal running = 0m;
        for (DateOnly m = from; m <= to; m = m.AddMonths(1))
        {
            DateOnly mEnd = m.AddMonths(1).AddDays(-1);
            decimal required = ProgramRules.Required(sponsor, livePercent, m);
            decimal c = cash.Where(x => x.Date >= m && x.Date <= mEnd).Sum(x => x.Amount);
            decimal g = goods.Where(x => x.Row.ReceivedOn >= m && x.Row.ReceivedOn <= mEnd).Sum(x => x.Row.Value);
            decimal paid = c + g;
            running += paid - required;
            monthRows.Add(new StatementMonth(m, required, c, g, paid, paid - required, running));
        }

        Dictionary<Guid, string> itemNames = goods.Count == 0 ? [] :
            (await products.GetAsync([.. goods.Select(x => x.Row.ItemId).Distinct()], ct)).ToDictionary(p => p.Id, p => p.NameAr);
        List<StatementPayment> payments =
        [
            .. cash.Select(x => new StatementPayment(x.Date, "Cash", x.Number, x.Amount, x.Notes)),
            .. goods.Select(x => new StatementPayment(
                x.Row.ReceivedOn, "Goods", x.Receipt?.Number, x.Row.Value,
                $"{itemNames.GetValueOrDefault(x.Row.ItemId) ?? "—"} × {x.Row.Quantity:0.###}")),
        ];
        payments = [.. payments.OrderBy(p => p.Date).ThenBy(p => p.Number)];

        IReadOnlyList<StatementFamily> familyRows = await FamiliesAsync(sponsor, from, end, query.HideNames, ct);

        string? phone = (await suppliers.GetContactsAsync([sponsor.SponsorSupplierId], ct)).FirstOrDefault()?.Phone;
        string sponsorName = (await ProgramReads.SupplierNamesAsync(suppliers, [sponsor.SponsorSupplierId], ct))
            .GetValueOrDefault(sponsor.SponsorSupplierId) ?? "—";
        ProgramFunding funding = await ProgramFunding.LoadAsync(db, program, null, [], ct);

        decimal totalRequired = monthRows.Sum(m => m.Required);
        decimal totalCash = monthRows.Sum(m => m.Cash);
        decimal totalGoods = monthRows.Sum(m => m.Goods);
        decimal totalPaid = totalCash + totalGoods;
        return new SponsorStatement(
            program.Id, program.Number, program.NameAr, sponsor.Id, sponsor.SponsorSupplierId, sponsorName, phone, sponsor.Kind.ToString(),
            sponsor.MonthlyAmount, sponsor.StartMonth, sponsor.EndMonth, sponsor.Status.ToString(), sponsor.IsEarmarked, from, to,
            query.HideNames, totalRequired, totalCash, totalGoods, totalPaid, Math.Max(0m, totalRequired - totalPaid),
            funding.Balance(sponsor.SponsorSupplierId), funding.Debt.GetValueOrDefault(sponsor.SponsorSupplierId), monthRows, payments,
            familyRows);
    }

    /// <summary>The families this commitment shares (any time), with what it was charged for each inside the range.</summary>
    private async Task<IReadOnlyList<StatementFamily>> FamiliesAsync(ProgramSponsor sponsor, DateOnly from, DateOnly end, bool hide, CancellationToken ct)
    {
        var shares = await (
                from sh in db.EnrollmentShares
                join e in db.ProgramEnrollments.ApplyFundScope(db, fundContext) on sh.EnrollmentId equals e.Id
                where sh.ProgramSponsorId == sponsor.Id
                select new { sh.EnrollmentId, e.FamilyId, sh.Percent, sh.IsActive, e.Status, sh.CreatedAtUtc })
            .ToListAsync(ct);
        if (shares.Count == 0)
        {
            return [];
        }

        var charged = await (
                from c in db.ProgramOrderCharges
                join l in db.ProgramOrderLines on c.LineId equals l.Id
                where c.ProgramSponsorId == sponsor.Id && c.IsActive && l.IsActive
                select new { l.EnrollmentId, c.Amount, l.DueDate, l.CreatedAtUtc })
            .ToListAsync(ct);
        var received = charged
            .Where(c => (c.DueDate ?? OrganizationCalendar.ToLocalDate(c.CreatedAtUtc)) is DateOnly d && d >= from && d <= end)
            .GroupBy(c => c.EnrollmentId).ToDictionary(g => g.Key, g => g.Sum(x => x.Amount));

        var perEnrollment = shares.GroupBy(s => s.EnrollmentId).Select(g =>
        {
            var current = g.Where(x => x.IsActive).OrderByDescending(x => x.CreatedAtUtc).FirstOrDefault()
                ?? g.OrderByDescending(x => x.CreatedAtUtc).First();
            bool active = current.IsActive && current.Status != EnrollmentStatus.Exited;
            return (g.Key, current.FamilyId, current.Percent, active);
        }).ToList();

        Dictionary<Guid, FamilyRef> familyRefs = hide ? [] :
            (await families.GetAsync([.. perEnrollment.Select(p => p.FamilyId).Distinct()], ct)).ToDictionary(f => f.Id);
        var ordered = perEnrollment.OrderByDescending(p => p.active)
            .ThenBy(p => hide ? string.Empty : familyRefs.GetValueOrDefault(p.FamilyId)?.Number).ThenBy(p => p.Key).ToList();
        return [.. ordered.Select((p, i) =>
        {
            FamilyRef? f = familyRefs.GetValueOrDefault(p.FamilyId);
            return hide
                ? new StatementFamily($"أسرة {i + 1}", null, null, p.Percent, p.active, received.GetValueOrDefault(p.Key))
                : new StatementFamily(f?.FullNameAr ?? "—", p.FamilyId, f?.Number, p.Percent, p.active, received.GetValueOrDefault(p.Key));
        })];
    }
}

internal sealed class GetSponsorRemindersHandler(
    FinanceDbContext db, IFundContext fundContext, IProgramIssueReader issues, ISupplierDirectory suppliers, TimeProvider clock)
    : IQueryHandler<GetSponsorRemindersQuery, SponsorReminderList>
{
    public const int WindowMonths = 24;

    public async Task<Result<SponsorReminderList>> HandleAsync(GetSponsorRemindersQuery query, CancellationToken ct)
    {
        Result<SupportProgram> loaded = await ProgramRules.LoadAsync(db, fundContext, query.ProgramId, ct);
        if (loaded.IsFailure)
        {
            return loaded.Error;
        }

        SupportProgram program = loaded.Value!;
        DateOnly month = ProgramSponsor.MonthOf(query.Month ?? ProgramRules.Today(clock));
        DateOnly monthEnd = month.AddMonths(1).AddDays(-1);
        DateOnly earliest = month.AddMonths(-(WindowMonths - 1));

        List<ProgramSponsor> sponsors = await db.ProgramSponsors.ApplyFundScope(db, fundContext).AsNoTracking()
            .Where(s => s.ProgramId == program.Id && s.Status == CommitmentStatus.Active && s.SponsorshipId == null && s.StartMonth <= month)
            .ToListAsync(ct);
        if (sponsors.Count == 0)
        {
            return new SponsorReminderList(program.Id, program.NameAr, month, []);
        }

        Dictionary<Guid, (decimal Percent, int Count)> live = await ProgramRules.LiveSharesAsync(db, fundContext, [program.Id], ct);
        List<(Guid Supplier, DateOnly Date, string Number, decimal Amount, string? Notes)> cash = await ProgramCash.LoadAsync(db, fundContext, program.Id, null, earliest, monthEnd, ct);
        var goods = (await ProgramGoodsCounting.LoadAsync(db, issues, program.Id, null, ct))
            .Where(g => g.IsCounted && g.Row.ReceivedOn >= earliest && g.Row.ReceivedOn <= monthEnd).ToList();
        var contacts = (await suppliers.GetContactsAsync([.. sponsors.Select(s => s.SponsorSupplierId).Distinct()], ct))
            .ToDictionary(c => c.Id);

        var rows = new List<SponsorReminder>();
        foreach (ProgramSponsor s in sponsors)
        {
            decimal percent = live.TryGetValue(s.Id, out (decimal Percent, int Count) v) ? v.Percent : 0m;
            DateOnly start = s.StartMonth > earliest ? s.StartMonth : earliest;
            decimal requiredToDate = 0m;
            for (DateOnly m = start; m <= month; m = m.AddMonths(1))
            {
                requiredToDate += ProgramRules.Required(s, percent, m);
            }

            decimal Paid(DateOnly a, DateOnly b) =>
                cash.Where(x => x.Supplier == s.SponsorSupplierId && x.Date >= a && x.Date <= b).Sum(x => x.Amount)
                + goods.Where(x => x.Row.SponsorSupplierId == s.SponsorSupplierId && x.Row.ReceivedOn >= a && x.Row.ReceivedOn <= b)
                    .Sum(x => x.Row.Value);

            decimal thisRequired = ProgramRules.Required(s, percent, month);
            decimal paidToDate = Paid(start, monthEnd);
            decimal remaining = Math.Max(0m, requiredToDate - paidToDate);
            int behind = remaining <= 0m ? 0 : thisRequired > 0m ? (int)Math.Ceiling(remaining / thisRequired) : 1;
            SupplierContactRef? contact = contacts.GetValueOrDefault(s.SponsorSupplierId);
            rows.Add(new SponsorReminder(
                s.Id, s.SponsorSupplierId, contact?.NameAr ?? "—", contact?.Phone, thisRequired, Paid(month, monthEnd), requiredToDate,
                paidToDate, remaining, behind));
        }

        return new SponsorReminderList(
            program.Id, program.NameAr, month,
            [.. rows.OrderByDescending(r => r.Remaining).ThenBy(r => r.SponsorNameAr).ThenBy(r => r.CommitmentId)]);
    }
}

internal sealed class GetProgramForecastHandler(
    FinanceDbContext db, IFundContext fundContext, IQueryHandler<GetProgramDueQuery, ProgramDueList> due, TimeProvider clock)
    : IQueryHandler<GetProgramForecastQuery, ProgramForecast>
{
    public async Task<Result<ProgramForecast>> HandleAsync(GetProgramForecastQuery query, CancellationToken ct)
    {
        if (query.Months is < 1 or > 6)
        {
            return ProgramErrors.ForecastRangeInvalid;
        }

        Result<SupportProgram> loaded = await ProgramRules.LoadAsync(db, fundContext, query.ProgramId, ct);
        if (loaded.IsFailure)
        {
            return loaded.Error;
        }

        SupportProgram program = loaded.Value!;
        DateOnly today = ProgramRules.Today(clock);
        DateOnly first = ProgramSponsor.MonthOf(today);
        List<ProgramSponsor> sponsors = await db.ProgramSponsors.ApplyFundScope(db, fundContext).AsNoTracking()
            .Where(s => s.ProgramId == program.Id && s.Status == CommitmentStatus.Active && s.SponsorshipId == null).ToListAsync(ct);
        Dictionary<Guid, (decimal Percent, int Count)> live = await ProgramRules.LiveSharesAsync(db, fundContext, [program.Id], ct);
        var paidThisMonth = (await ProgramCash.LoadAsync(db, fundContext, program.Id, null, first, today, ct))
            .GroupBy(x => x.Supplier).ToDictionary(g => g.Key, g => g.Sum(x => x.Amount));
        ProgramFunding funding = await ProgramFunding.LoadAsync(db, program, null, [], ct);

        var months = new List<ForecastMonth>();
        decimal projected = funding.Pool;
        for (int i = 0; i < query.Months; i++)
        {
            DateOnly m = first.AddMonths(i);
            DateOnly from = i == 0 ? today : m;
            Result<ProgramDueList> list = await due.HandleAsync(new GetProgramDueQuery(program.Id, from, m.AddMonths(1).AddDays(-1), false), ct);
            if (list.IsFailure)
            {
                return list.Error;
            }

            decimal committed = sponsors.Sum(s =>
            {
                decimal required = ProgramRules.Required(s, live.TryGetValue(s.Id, out (decimal Percent, int Count) v) ? v.Percent : 0m, m);
                return i == 0 ? Math.Max(0m, required - paidThisMonth.GetValueOrDefault(s.SponsorSupplierId)) : required;
            });
            ProgramDueList d = list.Value!;
            decimal gap = committed - d.CashRequired;
            projected += gap;
            months.Add(new ForecastMonth(m, d.CashRequired, d.GoodsValue, d.Rows.Count, committed, gap, projected));
        }

        return new ProgramForecast(program.Id, today, funding.Pool, months);
    }
}

internal sealed class GetProgramDashboardHandler(
    FinanceDbContext db, IFundContext fundContext, IProgramIssueReader issues, IQueryHandler<GetProgramDueQuery, ProgramDueList> due,
    TimeProvider clock) : IQueryHandler<GetProgramDashboardQuery, ProgramDashboard>
{
    public const int OverdueLookbackDays = 60;

    public async Task<Result<ProgramDashboard>> HandleAsync(GetProgramDashboardQuery query, CancellationToken ct)
    {
        Result<SupportProgram> loaded = await ProgramRules.LoadAsync(db, fundContext, query.ProgramId, ct);
        if (loaded.IsFailure)
        {
            return loaded.Error;
        }

        SupportProgram program = loaded.Value!;
        DateOnly today = ProgramRules.Today(clock);
        DateOnly month = ProgramSponsor.MonthOf(today);
        DateOnly monthEnd = month.AddMonths(1).AddDays(-1);

        var enrollments = await db.ProgramEnrollments.ApplyFundScope(db, fundContext).Where(e => e.ProgramId == program.Id)
            .GroupBy(e => e.Status).Select(g => new { Status = g.Key, Count = g.Count() }).ToListAsync(ct);
        int Count(EnrollmentStatus s) => enrollments.Where(e => e.Status == s).Sum(e => e.Count);
        ProgramFigures figures = (await ProgramRules.FiguresAsync(db, fundContext, [program.Id], month, ct))[program.Id];

        decimal cashThisMonth = (await ProgramCash.LoadAsync(db, fundContext, program.Id, null, month, monthEnd, ct)).Sum(x => x.Amount);
        List<CountedGoods> goods = await ProgramGoodsCounting.LoadAsync(db, issues, program.Id, null, ct);
        decimal goodsThisMonth = goods.Where(g => g.IsCounted && g.Row.ReceivedOn >= month && g.Row.ReceivedOn <= monthEnd).Sum(g => g.Row.Value);
        decimal pendingGoods = goods.Where(g => g.Status == ProgramGoodsCounting.Pending).Sum(g => g.Row.Value);

        ProgramFunding funding = await ProgramFunding.LoadAsync(db, program, null, [], ct);
        decimal sponsorsOwe = funding.Contributed.Keys.Union(funding.Charged.Keys).Sum(k => Math.Max(0m, -funding.Balance(k)));

        var orders = await db.ProgramOrders.ApplyFundScope(fundContext).Where(o => o.ProgramId == program.Id)
            .GroupBy(o => o.Status).Select(g => new { Status = g.Key, Count = g.Count() }).ToListAsync(ct);
        Guid[] approvedOrders = await db.ProgramOrders.ApplyFundScope(fundContext)
            .Where(o => o.ProgramId == program.Id && o.Status == ProgramOrderStatus.Approved).Select(o => o.Id).ToArrayAsync(ct);
        int pendingDeliveries = approvedOrders.Length == 0 ? 0 : await db.ProgramOrderLines
            .CountAsync(l => approvedOrders.Contains(l.OrderId) && l.IsActive && l.Delivery == DeliveryState.Pending, ct);
        DateTime monthStartUtc = OrganizationCalendar.LocalDayStartUtc(month);
        DateTime nextMonthUtc = OrganizationCalendar.LocalDayStartUtc(month.AddMonths(1));
        int deliveredThisMonth = await db.ProgramOrderLines.CountAsync(l => l.ProgramId == program.Id && l.IsActive
            && l.Delivery == DeliveryState.Delivered && l.DeliveredAtUtc >= monthStartUtc && l.DeliveredAtUtc < nextMonthUtc, ct);

        Result<ProgramDueList> dueList = await due.HandleAsync(
            new GetProgramDueQuery(program.Id, today.AddDays(-OverdueLookbackDays), today.AddDays(29), false), ct);
        if (dueList.IsFailure)
        {
            return dueList.Error;
        }

        IReadOnlyList<DueRow> rows = dueList.Value!.Rows;
        List<DueRow> next = [.. rows.Where(r => r.DueDate >= today)];
        var next30 = new DashboardDue(
            next.Count, next.Count(r => r.Funding == "Held"), next.Where(r => r.Kind == "Cash").Sum(r => r.Value),
            next.Where(r => r.Kind == "Cash").Sum(r => r.Shortage), next.Where(r => r.Kind == "Goods").Sum(r => r.Value));

        return new ProgramDashboard(
            program.Id, today, Count(EnrollmentStatus.Active), Count(EnrollmentStatus.Waiting), Count(EnrollmentStatus.Paused),
            Count(EnrollmentStatus.Exited), program.TargetFamilies, figures.ActiveSponsors, figures.MonthlyCommitted, cashThisMonth,
            goodsThisMonth, cashThisMonth + goodsThisMonth, funding.MoneyIn, funding.MoneyOut, funding.Pool,
            funding.MoneyIn - funding.MoneyOut - funding.Pool, sponsorsOwe, pendingGoods,
            orders.Where(o => o.Status == ProgramOrderStatus.Prepared).Sum(o => o.Count),
            orders.Where(o => o.Status == ProgramOrderStatus.Approved).Sum(o => o.Count), pendingDeliveries, deliveredThisMonth,
            rows.Count(r => r.DueDate < today), next30);
    }
}

internal sealed class GetFamilyProgramTimelineHandler(
    FinanceDbContext db, IFundContext fundContext, IProductDirectory products, TimeProvider clock)
    : IQueryHandler<GetFamilyProgramTimelineQuery, IReadOnlyList<FamilyTimelineEvent>>
{
    public async Task<Result<IReadOnlyList<FamilyTimelineEvent>>> HandleAsync(GetFamilyProgramTimelineQuery query, CancellationToken ct)
    {
        IQueryable<ProgramEnrollment> eq = db.ProgramEnrollments.ApplyFundScope(db, fundContext).AsNoTracking()
            .Where(e => e.FamilyId == query.FamilyId);
        if (query.ProgramId is Guid pid)
        {
            eq = eq.Where(e => e.ProgramId == pid);
        }

        List<ProgramEnrollment> enrollments = await eq.ToListAsync(ct);
        if (enrollments.Count == 0)
        {
            return Array.Empty<FamilyTimelineEvent>();
        }

        Guid[] programIds = [.. enrollments.Select(e => e.ProgramId).Distinct()];
        Dictionary<Guid, SupportProgram> programs = await db.Programs.ApplyFundScope(fundContext).AsNoTracking()
            .Where(p => programIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
        Guid[] enrollmentIds = [.. enrollments.Select(e => e.Id)];
        List<SupportEntry> entries = await db.SupportEntries.ApplyFundScope(db, fundContext).AsNoTracking()
            .Where(e => enrollmentIds.Contains(e.EnrollmentId)).ToListAsync(ct);
        var lines = await (
                from l in db.ProgramOrderLines
                join o in db.ProgramOrders.ApplyFundScope(fundContext) on l.OrderId equals o.Id
                where enrollmentIds.Contains(l.EnrollmentId) && l.IsActive && o.Status != ProgramOrderStatus.Cancelled
                select new { Line = l, o.Number })
            .ToListAsync(ct);

        Guid[] programItemIds = [.. entries.Where(e => e.ProgramItemId != null).Select(e => e.ProgramItemId!.Value).Distinct()];
        Dictionary<Guid, Guid> itemOf = programItemIds.Length == 0 ? [] : await db.ProgramItems.AsNoTracking()
            .Where(i => programItemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.ItemId, ct);
        Guid[] itemIds = [.. itemOf.Values.Concat(lines.Where(l => l.Line.ItemId != null).Select(l => l.Line.ItemId!.Value)).Distinct()];
        Dictionary<Guid, string> itemNames = itemIds.Length == 0 ? [] :
            (await products.GetAsync(itemIds, ct)).ToDictionary(p => p.Id, p => p.NameAr);
        string? ItemName(Guid? itemId) => itemId is Guid id ? itemNames.GetValueOrDefault(id) : null;

        DateOnly today = ProgramRules.Today(clock);
        var events = new List<FamilyTimelineEvent>();
        foreach (ProgramEnrollment e in enrollments)
        {
            if (!programs.TryGetValue(e.ProgramId, out SupportProgram? p))
            {
                continue;
            }

            FamilyTimelineEvent Event(DateOnly date, string kind, string? note = null) =>
                new(date, kind, p.Id, p.Number, p.NameAr, null, null, null, null, null, null, null, note);
            if (e.WaitingSince is DateOnly w)
            {
                events.Add(Event(w, "Waitlisted"));
            }

            if (e.JoinedOn is DateOnly j)
            {
                events.Add(Event(j, "Enrolled"));
            }

            if (e.ExitedOn is DateOnly x)
            {
                events.Add(Event(x, "Exited", e.ExitReason));
            }

            foreach (SupportEntry s in entries.Where(s => s.EnrollmentId == e.Id))
            {
                string? item = ItemName(s.ProgramItemId is Guid pi ? itemOf.GetValueOrDefault(pi) : null);
                events.Add(new FamilyTimelineEvent(
                    s.StartDate, "EntryStarted", p.Id, p.Number, p.NameAr, s.Kind.ToString(), s.Amount, item, s.Quantity, null, null,
                    s.Frequency.ToString(), s.Notes));
                if (s.EndDate is DateOnly end && (end <= today || s.Status == SupportEntryStatus.Ended))
                {
                    events.Add(new FamilyTimelineEvent(
                        end, "EntryEnded", p.Id, p.Number, p.NameAr, s.Kind.ToString(), s.Amount, item, s.Quantity, null, null, null, null));
                }
            }

            foreach (var l in lines.Where(l => l.Line.EnrollmentId == e.Id))
            {
                ProgramOrderLine line = l.Line;
                events.Add(new FamilyTimelineEvent(
                    line.DueDate ?? OrganizationCalendar.ToLocalDate(line.CreatedAtUtc), "Support", p.Id, p.Number, p.NameAr,
                    line.Kind.ToString(), line.Amount, ItemName(line.ItemId), line.Quantity, line.Value, l.Number, line.Delivery.ToString(),
                    line.DeliveryNote));
            }
        }

        return events.OrderByDescending(v => v.Date).ThenBy(v => v.Kind == "Support" ? 0 : 1).ThenBy(v => v.ProgramNumber).ToList();
    }
}

internal sealed class GetSponsorStatementValidator : AbstractValidator<GetSponsorStatementQuery>
{
    public GetSponsorStatementValidator() => RuleFor(q => q.CommitmentId).NotEmpty();
}
