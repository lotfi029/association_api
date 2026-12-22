using Beneficiaries.Contracts;
using Beneficiaries.Contracts.Needs;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using Inventory.Application.Features.Documents;
using Inventory.Application.Features.Lendings;
using Inventory.Contracts;
using Inventory.Contracts.Needs;
using Inventory.Domain;
using Inventory.Domain.Documents;
using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using Inventory.Domain.Lending;
using Inventory.Domain.Purchasing;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Inventory.Infrastructure.Needs;
using Inventory.Infrastructure.Settings;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;
using LendingEntity = Inventory.Domain.Lending.Lending;

namespace Inventory.Application.Features.Needs;

/// <summary>
/// NWF N2: one unit of a press, in its own transaction (the command decorator). Lock order (06): the families' link keys
/// (shared, as every family-linked write takes them), then the needs' keys (sorted), then the module's own locks
/// (numbering, balances, units) - <c>check-readiness-lock.mjs</c> checks that nothing locks or saves before the need keys.
/// Under the keys each need is read again and checked: Draft, the kind, an active family, still on the family it was planned
/// for, complete, no live document; then the document is made and - with the finishing permission and no proof / pledge
/// setting (O2) - finished (D23); otherwise it stays Draft (D24). A failure after a document was added rolls back the unit.
/// </summary>
internal sealed class NeedPressUnitHandler(
    InventoryDbContext db, IWarehouseContext warehouses, ICurrentUser user, TimeProvider time, ISupplierDirectory suppliers,
    IFamilyDirectory families, INeedDirectory directory, IUnitCostEstimator estimator)
    : ICommandHandler<NeedPressUnitCommand, NeedPressResult>
{
    private readonly DocumentServices s = new(db, warehouses, user, time, suppliers, families);

    /// <summary>The ready needs a caller without Members.Health could not read (health-sensitive): their numbers stay out of
    /// every text an Inventory reader sees (the notes), and a lending for one hides its purpose (D15).</summary>
    private HashSet<Guid> sensitive = [];

    public async Task<Result<NeedPressResult>> HandleAsync(NeedPressUnitCommand unit, CancellationToken ct = default)
    {
        bool health = NeedPress.CanSeeHealth(user);
        IReadOnlyList<NeedRef> planned = await directory.GetAsync(unit.NeedIds, health, ct);
        if (unit.Kind != NeedPressKinds.Purchase)
        {
            await AdvisoryLock.AcquireSharedXactAsync(db, [.. planned.Select(n => n.FamilyId).Distinct().Order().Select(FamilyLinkLock.KeyFor)], ct);
        }

        await AdvisoryLock.AcquireXactAsync(db, NeedLocks.Keys(unit.NeedIds), ct);
        IReadOnlyList<NeedRef> needs = [.. (await directory.GetAsync(unit.NeedIds, health, ct)).Select(n => Chosen(unit, n))];
        Guid? fallback = unit.Kind == NeedPressKinds.Purchase ? await NeedPressWarehouses.DefaultPurchaseWarehouseAsync(db, warehouses, ct) : null;
        List<NeedLiveDocument> live = await NeedStock.LiveDocumentsAsync(db, unit.NeedIds, ct);
        List<(Guid NeedId, string Number)> orders = unit.Kind == NeedPressKinds.Purchase ? await NeedStock.OpenOrdersAsync(db, unit.NeedIds, ct) : [];

        List<NeedPressRefusal> refused = [];
        List<NeedRef> ready = [];
        foreach (Guid id in unit.NeedIds)
        {
            NeedRef? need = needs.FirstOrDefault(n => n.Id == id);
            Error? problem = need is null
                ? NeedPressErrors.NotFound
                : Check(unit, need, planned.FirstOrDefault(n => n.Id == id), fallback, live, orders);
            if (problem is not null)
            {
                refused.Add(NeedPress.Refuse(id, need?.Number, problem));
                continue;
            }

            ready.Add(need!);
        }

        if (ready.Count == 0)
        {
            return unit.Preview is null ? new NeedPressResult([], refused) : await PlannedAsync([], refused, ct);
        }

        ready = [.. ready.OrderBy(n => n.Number, StringComparer.Ordinal)];
        if (health)
        {
            HashSet<Guid> plain = [.. (await directory.GetAsync([.. ready.Select(n => n.Id)], includeSensitive: false, ct)).Select(n => n.Id)];
            sensitive = [.. ready.Where(n => !plain.Contains(n.Id)).Select(n => n.Id)];
        }

        return unit.Kind switch
        {
            NeedPressKinds.Issue => await IssueAsync(unit, ready, refused, ct),
            NeedPressKinds.Lending => await LendAsync(unit, ready[0], refused, ct),
            _ => await BuyAsync(unit, ready, refused, ct),
        };
    }

    /// <summary>The need with the confirmation's warehouse in place of its own.</summary>
    private static NeedRef Chosen(NeedPressUnitCommand unit, NeedRef need) =>
        unit.Warehouses is { } chosen && chosen.TryGetValue(need.Id, out Guid warehouse) ? need.WithWarehouse(warehouse) : need;

    /// <summary>A chosen warehouse the caller can't issue from is refused, never quietly replaced by another.</summary>
    private static bool BadChoice(NeedPressUnitCommand unit, NeedRef need, List<NeedWarehouse> writable) =>
        unit.Warehouses?.ContainsKey(need.Id) == true && writable.All(w => w.Id != need.WarehouseId);

    /// <summary>A preview's answer: what was planned and the warehouses the caller may choose. Nothing was written.</summary>
    private async Task<NeedPressResult> PlannedAsync(List<NeedPressPlan> planned, List<NeedPressRefusal> refused, CancellationToken ct) =>
        new([], refused)
        {
            Planned = planned,
            Warehouses = [.. (await NeedPressWarehouses.WritableAsync(db, warehouses, ct)).Select(w => new NeedPressWarehouse(w.Id, w.NameAr))],
        };

    /// <summary>The checks every press makes under the keys (04 "Rules Inventory enforces").</summary>
    private static Error? Check(
        NeedPressUnitCommand unit, NeedRef need, NeedRef? planned, Guid? fallback, List<NeedLiveDocument> live, List<(Guid NeedId, string Number)> orders)
    {
        bool kindFits = unit.Kind switch
        {
            NeedPressKinds.Issue => need.Kind == "Issue",
            NeedPressKinds.Lending => need.Kind == "Lending",
            _ => need.Kind is "Issue" or "Lending",
        };
        if (need.Status != "Draft")
        {
            return NeedPressErrors.NotDraft;
        }

        if (!kindFits || need.ItemId is null || need.Quantity is not > 0)
        {
            return NeedPressErrors.KindMismatch;
        }

        if (!need.FamilyActive)
        {
            return NeedPressErrors.FamilyInactive;
        }

        if (planned is null || planned.FamilyId != need.FamilyId)
        {
            return NeedPressErrors.Moved;
        }

        if (unit.Kind != NeedPressKinds.Purchase && need.Missing.Count > 0)
        {
            return NeedPressErrors.Incomplete(need.Number, string.Join("، ", need.Missing));
        }

        if (unit.Kind == NeedPressKinds.Purchase && (need.WarehouseId ?? fallback ?? Guid.Empty) != unit.WarehouseId)
        {
            return NeedPressErrors.Changed;
        }

        string[] documents = [.. live.Where(d => d.NeedId == need.Id).Select(d => d.Number)];
        if (documents.Length > 0)
        {
            return NeedPressErrors.HasLiveDocument(string.Join("، ", documents));
        }

        return orders.FirstOrDefault(o => o.NeedId == need.Id) is { Number: { } order } ? NeedPressErrors.OnOpenOrder(order) : null;
    }

    private static NeedPressResult Made(List<NeedPressDocument> made, List<NeedPressRefusal> refused) => new(made, refused);

    private string? NotesFor(IEnumerable<NeedRef> needs)
    {
        string[] numbers = [.. needs.Where(n => !sensitive.Contains(n.Id)).Select(n => n.Number)];
        if (numbers.Length == 0)
        {
            return null;
        }

        string text = $"من الاحتياجات: {string.Join("، ", numbers)}";
        return text.Length <= 480 ? text : text[..479] + "…";
    }

    /// <summary>«تنفيذ» of issue needs (one family): one issue per warehouse. O3: only warehouses the caller can write - the
    /// need's own first, then the others fullest first, split only when the first is short; D6: all of it or nothing.</summary>
#pragma warning disable AMS0002 // NWF O3: stock and items are read only for the caller's writable warehouses (NeedPressWarehouses.WritableAsync); each issue's warehouse passes the write gate below.
    private async Task<Result<NeedPressResult>> IssueAsync(
        NeedPressUnitCommand unit, List<NeedRef> ready, List<NeedPressRefusal> refused, CancellationToken ct)
    {
        List<NeedWarehouse> writable = await NeedPressWarehouses.WritableAsync(db, warehouses, ct);
        Guid[] items = [.. ready.Select(n => n.ItemId!.Value).Distinct()];
        Dictionary<(Guid Item, Guid Warehouse), decimal> free = await NeedStock.FreeQtyAsync(db, items, [.. writable.Select(w => w.Id)], ct);
        foreach (((Guid, Guid) key, decimal taken) in unit.Preview?.Taken ?? [])
        {
            free[key] = free.GetValueOrDefault(key) - taken;
        }

        Dictionary<Guid, Guid> stockUnits = await db.Items.AsNoTracking().Where(i => items.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.StockUomId, ct);

        List<(NeedWarehouse Warehouse, NeedRef Need, decimal Qty, decimal Before)> plan = [];
        foreach (NeedRef need in ready)
        {
            if (BadChoice(unit, need, writable))
            {
                refused.Add(NeedPress.Refuse(need.Id, need.Number, WarehouseErrors.NotFound));
                continue;
            }

            Guid item = need.ItemId!.Value;
            decimal wanted = need.Quantity!.Value;
            List<NeedWarehouse> order = [.. writable
                .OrderBy(w => w.Id == need.WarehouseId ? 0 : 1)
                .ThenByDescending(w => free.GetValueOrDefault((item, w.Id)))
                .ThenBy(w => w.Code, StringComparer.Ordinal).ThenBy(w => w.Id)];
            decimal total = order.Sum(w => Math.Max(0, free.GetValueOrDefault((item, w.Id))));
            if (total < wanted || !stockUnits.ContainsKey(item))
            {
                refused.Add(NeedPress.Refuse(need.Id, need.Number, NeedPressErrors.NotAvailable(total)));
                continue;
            }

            decimal left = wanted;
            foreach (NeedWarehouse w in order)
            {
                decimal take = Math.Min(left, Math.Max(0, free.GetValueOrDefault((item, w.Id))));
                if (take <= 0)
                {
                    continue;
                }

                decimal before = free.GetValueOrDefault((item, w.Id));
                plan.Add((w, need, take, before));
                free[(item, w.Id)] = before - take;
                left -= take;
                if (left == 0)
                {
                    break;
                }
            }
        }

        if (plan.Count == 0)
        {
            return unit.Preview is null ? Made([], refused) : await PlannedAsync([], refused, ct);
        }

        bool submits = user.HasPermission(InventoryPermissions.StockEntries.Submit);
        bool proof = await InventorySettingsReader.GetBoolAsync(db, SettingKeys.RequireDistributionProof, false, ct);
        bool finish = submits && !proof;
        List<NeedPressPlan> planned = [];
        Guid familyId = ready[0].FamilyId;
        List<NeedPressDocument> made = [];
        foreach (IGrouping<NeedWarehouse, (NeedWarehouse Warehouse, NeedRef Need, decimal Qty, decimal Before)> group in plan
            .GroupBy(p => p.Warehouse).OrderBy(g => g.Key.Code, StringComparer.Ordinal).ThenBy(g => g.Key.Id))
        {
            Guid[] people = [.. group.Select(p => p.Need.BeneficiaryId).Distinct().OfType<Guid>()];
            Guid? person = people.Length == 1 && group.All(p => p.Need.BeneficiaryId is not null) ? people[0] : null;
            StockDocument.Header header = new(
                s.Today, group.Key.Id, null, null, null, IssueTo.Family, familyId, person, null, null, null, NotesFor(group.Select(p => p.Need).Distinct()));
            Result parties = await DocumentRules.CheckPartiesAsync(s, DocType.StockIssue, header, atSubmit: false, ct);
            if (parties.IsFailure)
            {
                return Result.Failure<NeedPressResult>(parties.Error);
            }

            Result gate = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouses, group.Key.Id, ct);
            if (gate.IsFailure)
            {
                return Result.Failure<NeedPressResult>(gate.Error);
            }

            if (unit.Preview is { } preview)
            {
                planned.Add(new NeedPressPlan(NeedDocTypes.StockIssue, group.Key.Id, group.Key.NameAr, finish, submits && proof ? "DistributionProof" : null,
                    [.. group.Select(p => new NeedPressPlanLine(p.Need.Id, p.Qty, p.Before, p.Before - p.Qty))]));
                foreach ((NeedWarehouse w, NeedRef need, decimal qty, decimal _) in group)
                {
                    (Guid, Guid) key = (need.ItemId!.Value, w.Id);
                    preview.Taken[key] = preview.Taken.GetValueOrDefault(key) + qty;
                }

                continue;
            }

            string number = await DocumentNumber.NextAsync(s, DocType.StockIssue, ct);
            Result<StockDocument> created = StockDocument.Create(DocType.StockIssue, number, header, s.EmployeeId);
            if (created.IsFailure)
            {
                return Result.Failure<NeedPressResult>(created.Error);
            }

            StockDocument doc = created.Value!;
            db.StockDocuments.Add(doc);
            int lineNo = 1;
            foreach ((NeedWarehouse _, NeedRef need, decimal qty, decimal _) in group)
            {
                Result<StockDocumentItem> line = StockDocumentItem.ForNeed(doc.Id, lineNo++, need.Id, need.ItemId!.Value, stockUnits[need.ItemId.Value], qty);
                if (line.IsFailure)
                {
                    return Result.Failure<NeedPressResult>(line.Error);
                }

                db.StockDocumentItems.Add(line.Value!);
            }

            await db.SaveChangesAsync(ct);
            if (finish)
            {
                Result posted = await DocumentPosting.SubmitAsync(s, doc, dispatch: false, ct);
                if (posted.IsFailure)
                {
                    return Result.Failure<NeedPressResult>(posted.Error);
                }
            }

            made.Add(new NeedPressDocument(NeedDocTypes.StockIssue, doc.Id, doc.Number, doc.Status.ToString(), [.. group.Select(p => p.Need.Id).Distinct()]));
        }

        if (unit.Preview is not null)
        {
            return await PlannedAsync(planned, refused, ct);
        }

        await db.SaveChangesAsync(ct);
        return Made(made, refused);
    }

    /// <summary>«تنفيذ» of one lending need: O3 - the need's own warehouse if it has enough free units, else the first writable
    /// main warehouse (by code) that has them all; units picked oldest first; handed over in the press unless the pledge
    /// setting is on (O2: then a Draft lending).</summary>
    private async Task<Result<NeedPressResult>> LendAsync(
        NeedPressUnitCommand unit, NeedRef need, List<NeedPressRefusal> refused, CancellationToken ct)
    {
        List<NeedWarehouse> writable = await NeedPressWarehouses.WritableAsync(db, warehouses, ct);
        Guid[] writableIds = [.. writable.Select(w => w.Id)];
        Guid item = need.ItemId!.Value;
        int wanted = (int)Math.Ceiling(need.Quantity!.Value);
        var units = await db.LendableUnits.AsNoTracking()
            .Where(u => u.ProductId == item && u.WarehouseId != null && writableIds.Contains(u.WarehouseId.Value)
                && u.Status == LendableUnitStatus.Available && u.Condition != UnitCondition.Damaged)
            .Join(db.Items.Where(i => i.IsLendable), u => u.ProductId, i => i.Id, (u, i) => new { u.Id, WarehouseId = u.WarehouseId!.Value, u.Condition, u.AcquiredOn, u.UnitNumber })
            .OrderBy(u => u.AcquiredOn).ThenBy(u => u.UnitNumber).ThenBy(u => u.Id)
            .ToListAsync(ct);
        units.RemoveAll(u => unit.Preview?.TakenUnits.Contains(u.Id) == true);
        if (BadChoice(unit, need, writable))
        {
            refused.Add(NeedPress.Refuse(need.Id, need.Number, WarehouseErrors.NotFound));
            return unit.Preview is null ? Made([], refused) : await PlannedAsync([], refused, ct);
        }

        Guid? chosen = writable.Select(w => w.Id)
            .OrderBy(w => w == need.WarehouseId ? 0 : 1)
            .Cast<Guid?>()
            .FirstOrDefault(w => units.Count(u => u.WarehouseId == w) >= wanted);
        if (chosen is not Guid warehouseId)
        {
            int best = units.GroupBy(u => u.WarehouseId).Select(g => g.Count()).DefaultIfEmpty(0).Max();
            refused.Add(NeedPress.Refuse(need.Id, need.Number, NeedPressErrors.NotAvailable(best)));
            return unit.Preview is null ? Made([], refused) : await PlannedAsync([], refused, ct);
        }

        Result gate = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouses, warehouseId, ct);
        if (gate.IsFailure)
        {
            return Result.Failure<NeedPressResult>(gate.Error);
        }

        Result<IReadOnlyList<string>> target = await LendingTargetGuard.CheckAsync(db, families, need.FamilyId, need.BeneficiaryId, ct);
        if (target.IsFailure)
        {
            refused.Add(NeedPress.Refuse(need.Id, need.Number, target.Error));
            return unit.Preview is null ? Made([], refused) : await PlannedAsync([], refused, ct);
        }

        bool pledge = await InventorySettingsReader.GetBoolAsync(db, SettingKeys.LendingPledgeRequired, false, ct);
        if (unit.Preview is { } preview)
        {
            int before = units.Count(u => u.WarehouseId == warehouseId);
            preview.TakenUnits.UnionWith(units.Where(u => u.WarehouseId == warehouseId).Take(wanted).Select(u => u.Id));
            return await PlannedAsync(
                [new NeedPressPlan(NeedDocTypes.Lending, warehouseId, writable.First(w => w.Id == warehouseId).NameAr, !pledge, pledge ? "Pledge" : null,
                    [new NeedPressPlanLine(need.Id, wanted, before, before - wanted)])], refused, ct);
        }

        // D15: a lending for a health need hides its purpose and pledge (the need is absent from a read without Health).
        bool purposeHidden = sensitive.Contains(need.Id);
        DateOnly today = s.Today;
        bool fixedPeriod = need.PeriodType == nameof(LendingPeriodType.Fixed);
        DateOnly? expected = null;
        if (fixedPeriod)
        {
            int days = await db.Items.Where(i => i.Id == item).Select(i => i.DefaultLoanDays).FirstOrDefaultAsync(ct)
                ?? await InventorySettingsReader.GetIntAsync(db, SettingKeys.LendingDefaultPeriodDays, 90, ct);
            expected = today.AddDays(days);
        }

        var employeeId = Guid.Parse(user.UserId!);
        string number = await DocumentNumbering.NextAsync(db, "lnd_seq", "LND", 6, ct);
        Result<LendingEntity> created = LendingEntity.ForNeed(
            need.Id, purposeHidden, number, need.FamilyId, need.BeneficiaryId, warehouseId, $"تنفيذ الاحتياج {need.Number}",
            fixedPeriod ? LendingPeriodType.Fixed : LendingPeriodType.Open, today, expected, need.ReceiverName!, need.ReceiverNationalId,
            need.ReceiverPhone, employeeId);
        if (created.IsFailure)
        {
            return Result.Failure<NeedPressResult>(created.Error);
        }

        LendingEntity lending = created.Value!;
        db.Lendings.Add(lending);
        List<LendingItem> items = [];
        foreach (var u in units.Where(u => u.WarehouseId == warehouseId).Take(wanted))
        {
            Result<LendingItem> lendingItem = LendingItem.Create(lending.Id, u.Id, u.Condition, null);
            if (lendingItem.IsFailure)
            {
                return Result.Failure<NeedPressResult>(lendingItem.Error);
            }

            items.Add(lendingItem.Value!);
            db.LendingItems.Add(lendingItem.Value!);
        }

        await db.SaveChangesAsync(ct);
        if (!pledge)
        {
            Result handed = await LendingHandOver.ApplyAsync(db, lending, items, today, employeeId, time, ct);
            if (handed.IsFailure)
            {
                return Result.Failure<NeedPressResult>(handed.Error);
            }

            await db.SaveChangesAsync(ct);
        }

        return Made([new NeedPressDocument(NeedDocTypes.Lending, lending.Id, lending.Number, lending.Status.ToString(), [need.Id])], refused);
    }

    /// <summary>«شراء» (D8): one Draft PO into the warehouse, supplier «الجمعية», one line per item for the summed missing
    /// quantity - the need's quantity less the free stock of every warehouse (D7), shared out by need number; a need with
    /// nothing missing is refused (<c>Need.NotMissing</c>). A <c>PurchaseOrderNeeds</c> row per need.</summary>
    private async Task<Result<NeedPressResult>> BuyAsync(
        NeedPressUnitCommand unit, List<NeedRef> ready, List<NeedPressRefusal> refused, CancellationToken ct)
    {
        Guid warehouseId = unit.WarehouseId ?? Guid.Empty;
        Result gate = warehouseId == Guid.Empty
            ? Result.Failure(WarehouseErrors.NotFound)
            : await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouses, user, warehouseId, InventoryPermissions.PurchaseOrders.Manage, ct);
        if (gate.IsSuccess)
        {
            gate = await WarehouseActiveRule.EnsureActiveAsync(db, warehouseId, ct);
        }

        if (gate.IsFailure)
        {
            refused.AddRange(ready.Select(n => NeedPress.Refuse(n.Id, n.Number, gate.Error)));
            return unit.Preview is null ? Made([], refused) : await PlannedAsync([], refused, ct);
        }

        Guid[] items = [.. ready.Select(n => n.ItemId!.Value).Distinct()];
        Guid[] all = [.. (await NeedStock.FamilyWarehousesAsync(db, ct)).Select(w => w.Id)];
        Dictionary<(Guid Item, Guid Warehouse), decimal> qty = await NeedStock.FreeQtyAsync(db, items, all, ct);
        Dictionary<(Guid Item, Guid Warehouse), int> units = await NeedStock.FreeUnitsAsync(db, items, all, ct);
        Dictionary<(Guid Item, string Kind), decimal> left = [];
        List<(NeedRef Need, decimal Missing)> buy = [];
        foreach (NeedRef need in ready)
        {
            Guid item = need.ItemId!.Value;
            (Guid, string) key = (item, need.Kind);
            decimal free = left.TryGetValue(key, out decimal had) ? had : Math.Max(0, need.Kind == "Lending"
                ? units.Where(u => u.Key.Item == item).Sum(u => u.Value)
                : qty.Where(q => q.Key.Item == item).Sum(q => q.Value));
            decimal covered = Math.Min(free, need.Quantity!.Value);
            left[key] = free - covered;
            decimal missing = need.Quantity.Value - covered;
            if (missing <= 0)
            {
                refused.Add(NeedPress.Refuse(need.Id, need.Number, NeedPressErrors.NotMissing));
                continue;
            }

            buy.Add((need, missing));
        }

        if (unit.Preview is not null)
        {
            string name = await db.Warehouses.AsNoTracking().Where(w => w.Id == warehouseId).Select(w => w.NameAr).FirstAsync(ct);
            return await PlannedAsync(
                buy.Count == 0 ? [] : [new NeedPressPlan("PurchaseOrder", warehouseId, name, false, null,
                    [.. buy.Select(b => new NeedPressPlanLine(b.Need.Id, b.Missing, null, null))])], refused, ct);
        }

        if (buy.Count == 0)
        {
            return Made([], refused);
        }

        var employeeId = Guid.Parse(user.UserId!);
        string number = await DocumentNumbering.NextAsync(db, "po_number_seq", "PO", 6, ct);
        Result<PurchaseOrder> created = PurchaseOrder.Create(
            Guid.CreateVersion7(), number, warehouseId, SystemSuppliers.Association, PurchaseOrderSource.Needs,
            null, null, null, NotesFor(buy.Select(b => b.Need)), employeeId);
        if (created.IsFailure)
        {
            return Result.Failure<NeedPressResult>(created.Error);
        }

        PurchaseOrder order = created.Value!;
        order.SetFund(await db.Warehouses.Where(w => w.Id == warehouseId).Select(w => w.FundId).FirstOrDefaultAsync(ct)); // D8
        db.PurchaseOrders.Add(order);
        Guid[] bought = [.. buy.Select(b => b.Need.ItemId!.Value).Distinct()];
        Dictionary<Guid, Guid> stockUnits = await db.Items.AsNoTracking().Where(i => bought.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.StockUomId, ct);
        IReadOnlyDictionary<Guid, UnitCostEstimate> estimates = await estimator.EstimateAsync(bought, ct);
        foreach (IGrouping<Guid, (NeedRef Need, decimal Missing)> group in buy.GroupBy(b => b.Need.ItemId!.Value).OrderBy(g => g.Key))
        {
            Result<PurchaseOrderLine> line = PurchaseOrderLine.Create(order.Id, group.Key, stockUnits[group.Key], 1m, group.Sum(b => b.Missing), null);
            if (line.IsFailure)
            {
                return Result.Failure<NeedPressResult>(line.Error);
            }

            line.Value!.SetEstimate(estimates.GetValueOrDefault(group.Key)?.UnitCost);
            db.PurchaseOrderLines.Add(line.Value);
            foreach ((NeedRef need, decimal missing) in group)
            {
                Result<PurchaseOrderNeed> link = PurchaseOrderNeed.Create(line.Value.Id, need.Id, missing, employeeId);
                if (link.IsFailure)
                {
                    return Result.Failure<NeedPressResult>(link.Error);
                }

                db.PurchaseOrderNeeds.Add(link.Value!);
            }
        }

        await db.SaveChangesAsync(ct);
        return Made([new NeedPressDocument("PurchaseOrder", order.Id, order.Number, order.Status.ToString(), [.. buy.Select(b => b.Need.Id)])], refused);
    }
#pragma warning restore AMS0002
}
