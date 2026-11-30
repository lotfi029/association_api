using Finance.Domain.Enums;
using Finance.Domain.Programs;
using Finance.Infrastructure;
using Inventory.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Finance.Application.Features.Programs;

/// <summary>SE-3: one cash line's funding plan - where its value comes from and what each earmarked sponsor is charged.</summary>
internal sealed record CashPlan(LineFunding Funding, decimal PoolPart, decimal Debt, IReadOnlyList<(ProgramSponsor Sponsor, decimal Amount, decimal Debt)> Charges);

/// <summary>
/// SE-3: the one place a program's money is counted (the late-sponsor rule, owner decision). Computed on read, never stored:
/// <list type="bullet">
/// <item>Money in = the program's approved contributions (Income with <c>ProgramId</c>, not reversed), per sponsor.</item>
/// <item>Money out = the value of its cash order lines that still count (active, and their payout not rejected, cancelled or
/// reversed). A sponsor's balance = his contributions − his charges that still count (negative = he owes).</item>
/// <item>The pool = money in − money out − what earmarked sponsors still hold (their positive balances): the part nobody
/// earmarked. Linked commitments (a monthly sponsorship's) are paid through the sponsorship, never charged here.</item>
/// </list>
/// A cash line: each live share of an Active, earmarked, unlinked commitment is charged its part; what the sponsor's balance
/// can't cover (his debt) and the unshared rest come from the pool - only when the pool holds it all, otherwise the row is
/// held. Goods: from the item's warehouse stock (balance − draft issues − goods already on Prepared orders).
/// </summary>
internal sealed class ProgramFunding
{
    private readonly Dictionary<Guid, decimal> _balance;
    private readonly Dictionary<Guid, List<(ProgramSponsor Sponsor, decimal Percent)>> _sharesByEnrollment;
    private readonly HashSet<Guid> _earmarked;
    private readonly Dictionary<(Guid, Guid), decimal> _stockLeft;
    private readonly Dictionary<(Guid, Guid), decimal> _rates = [];

    private ProgramFunding(
        Dictionary<Guid, decimal> contributed, Dictionary<Guid, decimal> charged, Dictionary<Guid, decimal> debt, decimal moneyIn,
        decimal moneyOut, Dictionary<Guid, List<(ProgramSponsor, decimal)>> shares, HashSet<Guid> earmarked,
        Dictionary<(Guid, Guid), decimal> stockLeft)
    {
        Contributed = contributed;
        Charged = charged;
        Debt = debt;
        MoneyIn = moneyIn;
        MoneyOut = moneyOut;
        _sharesByEnrollment = shares;
        _earmarked = earmarked;
        _stockLeft = stockLeft;
        _balance = contributed.Keys.Union(charged.Keys)
            .ToDictionary(k => k, k => contributed.GetValueOrDefault(k) - charged.GetValueOrDefault(k));
        Pool = MoneyIn - MoneyOut - _earmarked.Sum(s => Math.Max(0m, _balance.GetValueOrDefault(s)));
    }

    public IReadOnlyDictionary<Guid, decimal> Contributed { get; }
    public IReadOnlyDictionary<Guid, decimal> Charged { get; }
    public IReadOnlyDictionary<Guid, decimal> Debt { get; }
    public decimal MoneyIn { get; }
    public decimal MoneyOut { get; private set; }
    public decimal Pool { get; private set; }

    public decimal Balance(Guid supplierId) => _balance.GetValueOrDefault(supplierId);

#pragma warning disable AMS0002 // SE-3: one program's money (contributions, cash lines, commitments); every caller loaded the program through ProgramRules (fund scope) first.
    public static async Task<ProgramFunding> LoadAsync(
        FinanceDbContext db, SupportProgram program, IStockAvailabilityReader? stock, IReadOnlyCollection<StockKey> stockKeys, CancellationToken ct)
    {
        var contributions = await db.FinancialTransactions.AsNoTracking()
            .Where(t => t.ProgramId == program.Id && t.Type == TransactionType.Income && t.Status == TransactionStatus.Approved
                && t.ReversedByTransactionId == null && t.SourceSupplierId != null)
            .GroupBy(t => t.SourceSupplierId!.Value)
            .Select(g => new { Supplier = g.Key, Amount = g.Sum(t => t.Amount) }).ToListAsync(ct);

        // A cash line counts while it is active and its payout (if any) is not rejected, cancelled or reversed.
        IQueryable<ProgramOrderLine> counting =
            from l in db.ProgramOrderLines
            where l.ProgramId == program.Id && l.IsActive && l.Kind == SupportKind.Cash
                && (l.TransactionId == null || db.FinancialTransactions.Any(t => t.Id == l.TransactionId
                    && t.Status != TransactionStatus.Rejected && t.Status != TransactionStatus.Cancelled && t.ReversedByTransactionId == null))
            select l;
        decimal moneyOut = await counting.SumAsync(l => (decimal?)l.Value, ct) ?? 0m;
        var charges = await (
                from c in db.ProgramOrderCharges
                join l in counting on c.LineId equals l.Id
                where c.IsActive
                group c by c.SponsorSupplierId into g
                select new { Supplier = g.Key, Amount = g.Sum(x => x.Amount), Debt = g.Sum(x => x.DebtAmount) })
            .ToListAsync(ct);

        List<ProgramSponsor> sponsors = await db.ProgramSponsors.AsNoTracking()
            .Where(s => s.ProgramId == program.Id && s.Status == CommitmentStatus.Active && s.IsEarmarked && s.SponsorshipId == null)
            .ToListAsync(ct);
        var sponsorById = sponsors.ToDictionary(s => s.Id);
        Guid[] sponsorIds = [.. sponsorById.Keys];
        var shareRows = sponsorIds.Length == 0 ? [] : await db.EnrollmentShares.AsNoTracking()
            .Where(s => s.IsActive && sponsorIds.Contains(s.ProgramSponsorId))
            .Select(s => new { s.EnrollmentId, s.ProgramSponsorId, s.Percent }).ToListAsync(ct);
        var shares = shareRows.GroupBy(s => s.EnrollmentId).ToDictionary(
            g => g.Key, g => g.OrderBy(s => s.ProgramSponsorId).Select(s => (sponsorById[s.ProgramSponsorId], s.Percent)).ToList());

        var stockLeft = new Dictionary<(Guid, Guid), decimal>();
        var rates = new Dictionary<(Guid, Guid), decimal>();
        if (stock is not null && stockKeys.Count > 0)
        {
            IReadOnlyList<StockAvailability> rows = await stock.GetAsync([.. stockKeys], ct);
            var prepared = await (
                    from l in db.ProgramOrderLines
                    join o in db.ProgramOrders on l.OrderId equals o.Id
                    where l.IsActive && l.Kind == SupportKind.Goods && o.Status == ProgramOrderStatus.Prepared
                    group l by new { l.ItemId, l.WarehouseId } into g
                    select new { g.Key.ItemId, g.Key.WarehouseId, Qty = g.Sum(x => x.Quantity ?? 0m) })
                .ToListAsync(ct);
            foreach (StockAvailability r in rows)
            {
                decimal onOrders = prepared.Where(p => p.ItemId == r.ItemId && p.WarehouseId == r.WarehouseId).Sum(p => p.Qty);
                stockLeft[(r.ItemId, r.WarehouseId)] = r.ActualQty - r.DraftIssueQty - onOrders;
                rates[(r.ItemId, r.WarehouseId)] = r.ValuationRate;
            }
        }

        var funding = new ProgramFunding(
            contributions.ToDictionary(c => c.Supplier, c => c.Amount), charges.ToDictionary(c => c.Supplier, c => c.Amount),
            charges.ToDictionary(c => c.Supplier, c => c.Debt), contributions.Sum(c => c.Amount), moneyOut, shares,
            [.. sponsors.Select(s => s.SponsorSupplierId)], stockLeft);
        foreach (KeyValuePair<(Guid, Guid), decimal> r in rates)
        {
            funding._rates[r.Key] = r.Value;
        }

        return funding;
    }
#pragma warning restore AMS0002

    /// <summary>The item's moving-average rate in that warehouse (null when the warehouse holds no balance row).</summary>
    public decimal? Rate(Guid itemId, Guid warehouseId) => _rates.TryGetValue((itemId, warehouseId), out decimal r) ? r : null;

    /// <summary>Plans one cash line and, when it can be funded, takes it from the balances (so the next line sees what is
    /// left). Null = held: the pool can't cover the unshared rest plus the behind sponsors' debts.</summary>
    public CashPlan? PlanCash(Guid enrollmentId, decimal value)
    {
        List<(ProgramSponsor Sponsor, decimal Percent)> shares = _sharesByEnrollment.GetValueOrDefault(enrollmentId) ?? [];
        var charges = new List<(ProgramSponsor Sponsor, decimal Amount, decimal Debt)>();
        decimal shared = 0m;
        decimal debt = 0m;
        decimal fromOwn = 0m;
        foreach ((ProgramSponsor sponsor, decimal percent) in shares)
        {
            decimal part = decimal.Round(value * percent / 100m, 2);
            if (part <= 0m)
            {
                continue;
            }

            decimal own = Math.Min(part, Math.Max(0m, _balance.GetValueOrDefault(sponsor.SponsorSupplierId)));
            charges.Add((sponsor, part, part - own));
            shared += part;
            debt += part - own;
            fromOwn += own;
        }

        decimal poolPart = Math.Max(0m, value - shared) + debt;
        if (poolPart > Pool)
        {
            return null;
        }

        foreach ((ProgramSponsor sponsor, decimal amount, decimal _) in charges)
        {
            _balance[sponsor.SponsorSupplierId] = _balance.GetValueOrDefault(sponsor.SponsorSupplierId) - amount;
        }

        Pool -= poolPart;
        MoneyOut += value;
        LineFunding funding = debt > 0m ? LineFunding.PoolAdvance : charges.Count > 0 ? LineFunding.Sponsor : LineFunding.Pool;
        return new CashPlan(funding, poolPart, debt, charges);
    }

    /// <summary>What a cash line would be marked without taking anything (the due list's read).</summary>
    public string PreviewCash(Guid enrollmentId, decimal value)
    {
        CashPlan? plan = PlanCash(enrollmentId, value);
        return plan is null ? "Held" : plan.Funding.ToString();
    }

    /// <summary>Takes <paramref name="quantity"/> of an item from its warehouse when it is there; false = held.</summary>
    public bool PlanGoods(Guid itemId, Guid warehouseId, decimal quantity)
    {
        decimal left = _stockLeft.GetValueOrDefault((itemId, warehouseId));
        if (quantity > left)
        {
            return false;
        }

        _stockLeft[(itemId, warehouseId)] = left - quantity;
        return true;
    }

    public decimal StockLeft(Guid itemId, Guid warehouseId) => _stockLeft.GetValueOrDefault((itemId, warehouseId));
}
