using System.Globalization;
using BuildingBlocks;
using Inventory.Contracts;
using Kitchen.Contracts;
using Kitchen.Contracts.Reports;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Seasons;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using Suppliers.Contracts;

namespace Kitchen.Application.Features.Reports;

/// <summary>
/// SE-A3 (R2, §5): computes the season sponsor report live - the ONE builder behind the season report, the sponsor
/// letter and the close-time snapshot (F9). Season scope is the <c>SeasonId</c> stamp (SE-A1): the season's produced
/// meal batches, confirmed meal distributions, meal waste, orders, and (through <see cref="ISeasonInventoryReader"/>)
/// its kitchen-store receipts and purchase orders.
/// <para>
/// <b>Sponsors (E5):</b> (a) the meal/order sponsor carried by each meal batch; (b) donor-type suppliers whose confirmed
/// receipts went into the kitchen's store during the season; (c) the season's active <c>SeasonSponsors</c>; plus vendors
/// whose purchase orders supplied the season. A final «بدون راعٍ» block holds the batches with no sponsor, so the
/// blocks' produced servings add up to the summary exactly.
/// </para>
/// </summary>
internal sealed class SeasonReportBuilder(
    KitchenDbContext db, IKitchenContext kitchenContext, IProductDirectory products, IBatchDirectory batches, IUnitCostEstimator estimator,
    ISupplierDirectory suppliers, ISeasonInventoryReader seasonInventory, TimeProvider timeProvider)
{
    public const string NoSponsorAr = "بدون راعٍ";
    private static readonly string[] DonorTypes = ["DonorIndividual", "DonorOrganisation"];

    public async Task<SeasonReport?> BuildAsync(Guid seasonId, CancellationToken ct)
    {
        Season? season = await db.Seasons.ApplyKitchenScope(kitchenContext).AsNoTracking().FirstOrDefaultAsync(s => s.Id == seasonId, ct);
        if (season is null)
        {
            return null;
        }

        string kitchenName = await db.Kitchens.Where(k => k.Id == season.KitchenId).Select(k => k.NameAr).FirstAsync(ct);
        int staffCount = await db.KitchenStaff.CountAsync(s => s.KitchenId == season.KitchenId, ct);
        DateOnly today = OrganizationCalendar.Today(timeProvider);
        DateOnly? closedOn = season.ClosedAtUtc is { } closedAt ? Local(closedAt) : null;

        // Meals out.
        var seasonBatches = await db.MealBatches.ApplyKitchenScope(kitchenContext).AsNoTracking()
            .Where(b => b.SeasonId == seasonId)
            .Select(b => new { b.Id, b.MealId, b.ProductionOrderId, b.ProducedQty, b.RemainingQty, b.ProducedAtUtc, b.SponsorSupplierId })
            .ToListAsync(ct);
        Guid[] batchIds = [.. seasonBatches.Select(b => b.Id)];
        var orders = await db.ProductionOrders.ApplyKitchenScope(kitchenContext).AsNoTracking()
            .Where(o => o.SeasonId == seasonId && o.Status == ProductionOrderStatus.Produced)
            .Select(o => new { o.Id, o.TotalCost, o.EstimatedFullCost })
            .ToDictionaryAsync(o => o.Id, ct);
        var allocations = await db.MealDistributionAllocations
            .Where(a => batchIds.Contains(a.MealBatchId))
            .Join(db.MealDistributionLines, a => a.LineId, l => l.Id, (a, l) => new { a.MealBatchId, a.Qty, l.DistributionId, l.BeneficiaryId })
            .Join(db.MealDistributions.ApplyKitchenScope(kitchenContext).Where(d => d.Status == DocumentStatus.Confirmed), x => x.DistributionId, d => d.Id,
                (x, d) => new { x.MealBatchId, x.Qty, x.BeneficiaryId, d.Id, d.Mode, d.Date })
            .ToListAsync(ct);
        var waste = await db.MealWaste.ApplyKitchenScope(kitchenContext).AsNoTracking()
            .Where(w => w.SeasonId == seasonId)
            .Select(w => new { w.MealBatchId, w.Quantity, w.Reason })
            .ToListAsync(ct);
        int bulkEvents = await db.MealDistributions.ApplyKitchenScope(kitchenContext)
            .CountAsync(d => d.SeasonId == seasonId && d.Status == DocumentStatus.Confirmed && d.Mode == MealDistributionMode.Bulk, ct);
        Dictionary<Guid, string> mealNames = await db.Meals.AsNoTracking()
            .Where(m => seasonBatches.Select(b => b.MealId).Contains(m.Id))
            .ToDictionaryAsync(m => m.Id, m => m.NameAr, ct);

        // Inputs.
        IReadOnlyList<SeasonReceiptRef> receipts = await seasonInventory.GetReceiptsAsync(seasonId, ct);
        IReadOnlyList<SeasonPurchaseOrderRef> purchaseOrders = await seasonInventory.GetPurchaseOrdersAsync(seasonId, ct);
        Guid[] orderIds = [.. orders.Keys];
        var consumption = await db.ProductionConsumption.AsNoTracking()
            .Where(c => orderIds.Contains(c.OrderId))
            .Select(c => new { c.ProductId, c.SourceBatchId, c.Quantity })
            .ToListAsync(ct);
        var batchSupplier = (await batches.GetAsync([.. consumption.Select(c => c.SourceBatchId).Distinct()], ct))
            .ToDictionary(b => b.Id, b => b.SupplierId);

        // FIX-3 (C10): consumption pre-grouped by (batch supplier, product) - the in-kind block reads it by key instead of
        // scanning every consumption row for every supplier and product.
        var consumedBySupplier = consumption
            .GroupBy(c => (SupplierId: batchSupplier.GetValueOrDefault(c.SourceBatchId), c.ProductId))
            .ToDictionary(g => g.Key, g => g.Sum(c => c.Quantity));

        List<SeasonSponsor> declared = await db.SeasonSponsors.AsNoTracking().Where(s => s.SeasonId == seasonId && s.IsActive).ToListAsync(ct);

        // MC-A2 (§4.2): quotes accepted or converted in the season, listed under their donor.
        var quotes = await db.DonationQuotes.AsNoTracking()
            .Where(q => q.SeasonId == seasonId && q.DonorSupplierId != null && (q.Status == QuoteStatus.Accepted || q.Status == QuoteStatus.Converted))
            .Join(db.Meals, q => q.MealId, m => m.Id, (q, m) => new { q.Id, q.Number, q.DonorSupplierId, MealNameAr = m.NameAr, q.Servings, q.Status, q.Total, q.AgreedAmount, q.ProductionOrderId })
            .ToListAsync(ct);
        Guid[] quoteOrderIds = [.. quotes.Where(q => q.ProductionOrderId is not null).Select(q => q.ProductionOrderId!.Value)];
        Dictionary<Guid, decimal> quoteOrders = await db.ProductionOrders.ApplyKitchenScope(kitchenContext).AsNoTracking()
            .Where(o => quoteOrderIds.Contains(o.Id) && o.Status == ProductionOrderStatus.Produced)
            .Select(o => new { o.Id, Cost = o.EstimatedFullCost ?? o.TotalCost, Extras = db.ProductionOrderExtras.Where(e => e.OrderId == o.Id).Sum(e => e.Amount) })
            .ToDictionaryAsync(o => o.Id, o => o.Cost + o.Extras, ct);

        Guid[] candidateIds = [.. seasonBatches.Where(b => b.SponsorSupplierId is not null).Select(b => b.SponsorSupplierId!.Value)
            .Union(receipts.Select(r => r.SupplierId))
            .Union(declared.Select(d => d.SupplierId))
            .Union(quotes.Select(q => q.DonorSupplierId!.Value))
            .Union(purchaseOrders.Where(p => p.SupplierId is not null).Select(p => p.SupplierId!.Value))
            .Distinct()];
        Dictionary<Guid, SupplierRef> supplierRefs = candidateIds.Length == 0 ? [] : (await suppliers.GetAsync(candidateIds, ct)).ToDictionary(s => s.Id);
        HashSet<Guid> donors = [.. supplierRefs.Values.Where(s => DonorTypes.Contains(s.SupplierType)).Select(s => s.Id)];

        Guid[] productIds = [.. receipts.SelectMany(r => r.Lines).Select(l => l.ProductId).Union(purchaseOrders.SelectMany(p => p.Lines).Select(l => l.ProductId)).Distinct()];
        Dictionary<Guid, string> productNames = productIds.Length == 0 ? [] : (await products.GetAsync(productIds, ct)).ToDictionary(p => p.Id, p => p.NameAr);
        IReadOnlyDictionary<Guid, UnitCostEstimate> estimates = await estimator.EstimateAsync(
            [.. receipts.SelectMany(r => r.Lines).Where(l => l.UnitValue is null).Select(l => l.ProductId).Distinct()], ct);

        // Summary.
        decimal produced = seasonBatches.Sum(b => b.ProducedQty);
        decimal toBeneficiaries = allocations.Where(a => a.Mode == MealDistributionMode.Beneficiaries).Sum(a => (decimal)a.Qty);
        decimal bulk = allocations.Where(a => a.Mode == MealDistributionMode.Bulk).Sum(a => (decimal)a.Qty);
        decimal actualCost = orders.Values.Sum(o => o.TotalCost);
        decimal fullCost = orders.Values.Sum(o => o.EstimatedFullCost ?? o.TotalCost);
        List<SeasonMealCooked> meals = [.. seasonBatches.GroupBy(b => b.MealId)
            .Select(g => new SeasonMealCooked(g.Key, mealNames.GetValueOrDefault(g.Key) ?? string.Empty, g.Count(), g.Sum(b => b.ProducedQty)))
            .OrderByDescending(m => m.Servings).ThenBy(m => m.MealNameAr, StringComparer.Ordinal)];
        List<SeasonDailyServings> daily = [.. seasonBatches.Select(b => (Date: Local(b.ProducedAtUtc), Produced: b.ProducedQty, Distributed: 0m))
            .Concat(allocations.Select(a => (a.Date, Produced: 0m, Distributed: (decimal)a.Qty)))
            .GroupBy(x => x.Date).OrderBy(g => g.Key)
            .Select(g => new SeasonDailyServings(g.Key, g.Sum(x => x.Produced), g.Sum(x => x.Distributed)))];
        (decimal estTotal, decimal actTotal, decimal varTotal) = PurchaseTotals(purchaseOrders);
        var summary = new SeasonReportSummary(
            season.Id, season.Code, season.NameAr, season.KitchenId, kitchenName, season.StartDate, season.EndDate, closedOn,
            Math.Max(0, (closedOn ?? today).DayNumber - season.StartDate.DayNumber + 1), season.Status.ToString(), staffCount,
            produced, toBeneficiaries, bulk, waste.Sum(w => w.Quantity),
            [.. waste.GroupBy(w => w.Reason).OrderBy(g => g.Key).Select(g => new WasteByReason(g.Key.ToString(), g.Sum(w => w.Quantity)))],
            seasonBatches.Sum(b => b.RemainingQty),
            allocations.Where(a => a.BeneficiaryId is not null).Select(a => a.BeneficiaryId).Distinct().Count(), bulkEvents, meals,
            receipts.Count, receipts.SelectMany(r => r.Lines).Sum(l => l.Quantity), receipts.SelectMany(r => r.Lines).Sum(l => l.Quantity * (l.UnitValue ?? 0)),
            receipts.Count(r => r.PurchaseOrderId is null), receipts.Count(r => r.PurchaseOrderId is not null),
            purchaseOrders.Count, estTotal, actTotal, actualCost, fullCost,
            produced > 0 ? Math.Round(actualCost / produced, 4) : null, produced > 0 ? Math.Round(fullCost / produced, 4) : null, daily, varTotal);

        // Sponsor blocks.
        SeasonSponsorMeals MealsFor(Func<Guid?, bool> match)
        {
            var mine = seasonBatches.Where(b => match(b.SponsorSupplierId)).ToList();
            HashSet<Guid> mineIds = [.. mine.Select(b => b.Id)];
            var mineAllocations = allocations.Where(a => mineIds.Contains(a.MealBatchId)).ToList();
            return new SeasonSponsorMeals(
                mine.Select(b => b.ProductionOrderId).Distinct().Count(), mine.Sum(b => b.ProducedQty), mineAllocations.Sum(a => (decimal)a.Qty),
                mineAllocations.Where(a => a.BeneficiaryId is not null).Select(a => a.BeneficiaryId).Distinct().Count(),
                mine.Sum(b => orders.GetValueOrDefault(b.ProductionOrderId)?.TotalCost ?? 0),
                mine.Sum(b => orders.GetValueOrDefault(b.ProductionOrderId) is { } o ? o.EstimatedFullCost ?? o.TotalCost : 0),
                [.. mine.GroupBy(b => b.MealId)
                    .Select(g => new SeasonMealCooked(g.Key, mealNames.GetValueOrDefault(g.Key) ?? string.Empty, g.Count(), g.Sum(b => b.ProducedQty)))
                    .OrderByDescending(m => m.Servings)]);
        }

        List<SeasonSponsorBlock> blocks = [];
        foreach (Guid supplierId in candidateIds)
        {
            SupplierRef? sref = supplierRefs.GetValueOrDefault(supplierId);
            List<SeasonReceiptRef> theirReceipts = donors.Contains(supplierId) ? [.. receipts.Where(r => r.SupplierId == supplierId)] : [];
            List<SeasonInKindLine> inKind = [.. theirReceipts.SelectMany(r => r.Lines).GroupBy(l => l.ProductId).Select(g =>
            {
                decimal received = g.Sum(l => l.Quantity);
                bool estimated = g.Any(l => l.UnitValue is null);
                decimal value = g.Sum(l => l.Quantity * (l.UnitValue ?? estimates.GetValueOrDefault(g.Key)?.UnitCost ?? 0));
                decimal consumed = consumedBySupplier.GetValueOrDefault(((Guid?)supplierId, g.Key));
                return new SeasonInKindLine(g.Key, productNames.GetValueOrDefault(g.Key) ?? string.Empty, received, value, estimated, consumed, received - consumed);
            }).OrderBy(l => l.ProductNameAr, StringComparer.Ordinal)];
            List<SeasonPurchaseOrderRef> theirPos = [.. purchaseOrders.Where(p => p.SupplierId == supplierId)];
            List<SeasonPurchaseLine> purchaseLines = [.. theirPos.SelectMany(p => p.Lines.Select(l => new SeasonPurchaseLine(
                p.Number, l.ProductId, productNames.GetValueOrDefault(l.ProductId) ?? string.Empty, l.Quantity,
                l.EstimatedUnitCost is { } e ? l.Quantity * e : null, l.ActualUnitValue is { } a ? l.ValuedReceivedQuantity * a : null,
                l.ValuedReceivedQuantity,
                l.EstimatedUnitCost is { } est && l.ActualUnitValue is { } act ? l.ValuedReceivedQuantity * (act - est) : null)))];
            (decimal pe, decimal pa, decimal pv) = PurchaseTotals(theirPos);
            List<SeasonDeclaredRole> roles = [.. declared.Where(d => d.SupplierId == supplierId)
                .Select(d => new SeasonDeclaredRole(d.Id, d.Role.ToString(), d.ContributionAr, d.PledgedAmount, d.Notes))];
            decimal? pledged = roles.Any(r => r.PledgedAmount is not null) ? roles.Sum(r => r.PledgedAmount ?? 0) : null;
            SeasonSponsorMeals mealBlock = MealsFor(s => s == supplierId);
            string name = sref?.NameAr ?? string.Empty;
            var block = new SeasonSponsorBlock(
                supplierId, name, sref?.SupplierType, roles, mealBlock, new SeasonSponsorInKind(theirReceipts.Count, inKind, inKind.Sum(l => l.Value ?? 0)),
                new SeasonSponsorPurchases(theirPos.Count, purchaseLines, pe, pa, pv), pledged, null,
                [.. quotes.Where(q => q.DonorSupplierId == supplierId).OrderBy(q => q.Number).Select(q => new SeasonQuoteLine(
                    q.Id, q.Number, q.MealNameAr, q.Servings, q.Status.ToString(), q.Total, q.AgreedAmount,
                    q.ProductionOrderId is { } o && quoteOrders.TryGetValue(o, out decimal actual) ? actual : null))]);
            blocks.Add(block with { Letter = Letter(season, block, closedOn ?? today) });
        }

        blocks = [.. blocks.OrderBy(b => b.NameAr, StringComparer.Ordinal)];
        blocks.Add(new SeasonSponsorBlock(
            null, NoSponsorAr, null, [], MealsFor(s => s is null), new SeasonSponsorInKind(0, [], 0), new SeasonSponsorPurchases(0, [], 0, 0, 0), null, null));

        return new SeasonReport(false, null, summary, blocks);
    }

    private static DateOnly Local(DateTime utc) => OrganizationCalendar.ToLocalDate(new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)));

    /// <summary>FIX-2 (B1): budgeted = ordered × estimate; actual = valued received qty × actual unit value; variance =
    /// valued received qty × (actual − estimate), only where both are known.</summary>
    private static (decimal Estimated, decimal Actual, decimal Variance) PurchaseTotals(IEnumerable<SeasonPurchaseOrderRef> pos) =>
        (pos.SelectMany(p => p.Lines).Sum(l => l.Quantity * (l.EstimatedUnitCost ?? 0)),
         pos.SelectMany(p => p.Lines).Sum(l => l.ValuedReceivedQuantity * (l.ActualUnitValue ?? 0)),
         pos.SelectMany(p => p.Lines).Where(l => l.EstimatedUnitCost is not null && l.ActualUnitValue is not null)
            .Sum(l => l.ValuedReceivedQuantity * (l.ActualUnitValue!.Value - l.EstimatedUnitCost!.Value)));

    /// <summary>The thank-you letter's text (E5 numbers above it are the block itself).</summary>
    private static SeasonSponsorLetter Letter(Season season, SeasonSponsorBlock block, DateOnly date)
    {
        static string N(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture);
        List<string> paragraphs = [$"إلى {block.NameAr}،", $"نتقدّم إليكم بخالص الشكر والتقدير على دعمكم {season.NameAr}."];
        if (block.Meals.ServingsProduced > 0)
        {
            paragraphs.Add($"بفضل رعايتكم أُعدّت {N(block.Meals.ServingsProduced)} وجبة، ووُزّعت منها {N(block.Meals.ServingsDistributed)} وجبة وصلت إلى {block.Meals.BeneficiariesReached} مستفيدًا.");
        }

        if (block.InKind.Lines.Count > 0)
        {
            paragraphs.Add($"{CostVisibility.InKindValueParagraphPrefix} {N(block.InKind.TotalValue ?? 0)} في إعداد الوجبات طوال الموسم.");
        }

        if (block.Purchases.PurchaseOrders > 0)
        {
            paragraphs.Add($"كما وفّرتم مستلزمات الموسم عبر {block.Purchases.PurchaseOrders} أمر شراء.");
        }

        if (block.Declared.Count > 0)
        {
            paragraphs.AddRange(block.Declared.Where(d => !string.IsNullOrWhiteSpace(d.ContributionAr)).Select(d => d.ContributionAr!));
        }

        paragraphs.Add("سائلين الله أن يجعل ذلك في ميزان حسناتكم.");
        return new SeasonSponsorLetter($"شكرًا لدعمكم {season.NameAr}", paragraphs, date);
    }
}
