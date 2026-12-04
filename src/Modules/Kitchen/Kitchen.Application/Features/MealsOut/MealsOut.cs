using Beneficiaries.Contracts;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Kitchen.Application.Features.Shared;
using Kitchen.Contracts;
using Kitchen.Contracts.MealsOut;
using Kitchen.Domain.Distributions;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Masters;
using Kitchen.Domain.Meals;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.MealOut;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Kitchen.Application.Features.MealsOut;

/// <summary>KV2-K8: batch rows (MB-2/MB-8: produced = distributed + wasted + remaining + in warehouse, D10) - a fixed number of queries.</summary>
internal static class MealOutReads
{
    public static async Task<IReadOnlyList<MealBatchSummary>> BatchesAsync(
        KitchenDbContext db, IKitchenContext kitchenContext, IQueryable<MealBatch> query, DateTime nowUtc, CancellationToken ct)
    {
        List<MealBatch> rows = await query.ApplyKitchenScope(kitchenContext).AsNoTracking().ToListAsync(ct);
        List<Guid> ids = [.. rows.Select(b => b.Id)];
        Dictionary<Guid, int> wasted = await db.MealWaste.AsNoTracking().Where(w => ids.Contains(w.MealBatchId))
            .GroupBy(w => w.MealBatchId).Select(g => new { g.Key, Qty = g.Sum(w => w.Quantity) }).ToDictionaryAsync(x => x.Key, x => x.Qty, ct);
        List<Guid> meals = [.. rows.Select(b => b.MealId).Distinct()];
        Dictionary<Guid, string> mealNames = await db.Meals.AsNoTracking().Where(m => meals.Contains(m.Id)).ToDictionaryAsync(m => m.Id, m => m.NameAr, ct);
        List<Guid> lines = [.. rows.Select(b => b.ProductionLineId).Distinct()];
        var lineRows = await db.ProductionLines.ApplyKitchenScope(kitchenContext).AsNoTracking().Where(l => lines.Contains(l.Id))
            .Select(l => new { l.Id, l.Number, l.NameAr }).ToDictionaryAsync(l => l.Id, ct);
        Dictionary<Guid, decimal> otherPer = await Production.LineOtherCosts.PerProducedServingAsync(db, lines, ct);
        return [.. rows.OrderBy(b => b.UseByUtc).ThenBy(b => b.Number).Select(b =>
        {
            int w = wasted.GetValueOrDefault(b.Id);
            decimal o = otherPer.GetValueOrDefault(b.ProductionLineId);
            return new MealBatchSummary(
                b.Id, b.Number, b.MealId, mealNames.GetValueOrDefault(b.MealId), b.ProductionLineId, lineRows.GetValueOrDefault(b.ProductionLineId)?.Number,
                b.SponsorSupplierId, b.ProducedAtUtc, b.UseByUtc, b.ProducedQty, b.ProducedQty - b.RemainingQty - w - b.InWarehouseQty, w, b.RemainingQty,
                Production.LineOtherCosts.BatchUnitCost(b.UnitCost, o), b.StatusAt(nowUtc), decimal.Round(Math.Max(0, (decimal)(b.UseByUtc - nowUtc).TotalHours), 2),
                b.UnitCost, o, lineRows.GetValueOrDefault(b.ProductionLineId)?.NameAr, b.InWarehouseQty);
        })];
    }

    public static async Task<IReadOnlyList<MealDistributionSummary>> DistributionsAsync(
        KitchenDbContext db, IKitchenContext kitchenContext, ISupplierDirectory suppliers, IQueryable<MealDistribution> query, CancellationToken ct)
    {
        List<MealDistribution> rows = await query.ApplyKitchenScope(kitchenContext).AsNoTracking().ToListAsync(ct);
        List<Guid> ids = [.. rows.Select(d => d.Id)];
        List<MealDistributionLine> lines = await db.MealDistributionLines.AsNoTracking().Where(l => ids.Contains(l.DistributionId)).ToListAsync(ct);
        List<MealDistributionAllocation> allocations = await db.MealDistributionAllocations.AsNoTracking().Where(a => ids.Contains(a.DistributionId)).ToListAsync(ct);
        List<Guid> batchIds = [.. allocations.Select(a => a.MealBatchId).Distinct()];
        var batchRows = await db.MealBatches.ApplyKitchenScope(kitchenContext).AsNoTracking().Where(b => batchIds.Contains(b.Id))
            .Select(b => new { b.Id, b.Number, b.UseByUtc }).ToListAsync(ct);
        var batches = batchRows.ToDictionary(b => b.Id, b => b.Number);
        // KV2-RV: allocations are listed in the order they were drawn (FEFO: earliest use-by first), never in storage order.
        var fefo = batchRows.ToDictionary(b => b.Id, b => (b.UseByUtc, b.Number));
        List<Guid> meals = [.. lines.Select(l => l.MealId).Distinct()];
        Dictionary<Guid, string> mealNames = await db.Meals.AsNoTracking().Where(m => meals.Contains(m.Id)).ToDictionaryAsync(m => m.Id, m => m.NameAr, ct);
        List<Guid> supplierIds = [.. lines.Where(l => l.SupplierId is not null).Select(l => l.SupplierId!.Value).Distinct()];
        Dictionary<Guid, string> supplierNames = supplierIds.Count == 0
            ? []
            : (await suppliers.GetAsync(supplierIds, ct)).ToDictionary(s => s.Id, s => s.NameAr);
        return [.. rows.OrderByDescending(d => d.CreatedAtUtc).ThenByDescending(d => d.Id).Select(d =>
        {
            List<MealDistributionLine> own = [.. lines.Where(l => l.DistributionId == d.Id).OrderBy(l => l.Id)];
            return new MealDistributionSummary(
                d.Id, d.Number, d.Mode.ToString(), d.DestinationId, d.DestinationNameCopy, d.RecipientNote, d.PlannedDate,
                d.ActualDate, d.Status.ToString(), d.ReceiverName, d.ShortfallReason, d.CancelReason, d.DispatchedAtUtc, own.Sum(l => l.RequestedQty),
                own.Sum(l => l.DispatchedQty), own.All(l => l.DeliveredQty is null) ? null : own.Sum(l => l.DeliveredQty ?? 0),
                [.. own.Select(l => new MealDistributionLineItem(
                    l.Id, l.MealId, mealNames.GetValueOrDefault(l.MealId), l.FamilyId, l.RequestedQty, l.DispatchedQty, l.DeliveredQty, l.OverrideBatchId,
                    [.. allocations.Where(a => a.LineId == l.Id).OrderBy(a => fefo.GetValueOrDefault(a.MealBatchId).UseByUtc).ThenBy(a => fefo.GetValueOrDefault(a.MealBatchId).Number, StringComparer.Ordinal).Select(a => new MealAllocationItem(a.MealBatchId, batches.GetValueOrDefault(a.MealBatchId), a.Qty))],
                    l.SupplierId, l.SupplierId is { } sid ? supplierNames.GetValueOrDefault(sid) : null))],
                d.ProofFileId is null ? null : d.ProofFileName);
        })];
    }

    public static Guid? Employee(ICurrentUser user) => Guid.TryParse(user.UserId, out Guid id) ? id : null;
}

internal sealed class GetMealBatchesValidator : AbstractValidator<GetMealBatchesQuery>
{
    public GetMealBatchesValidator()
    {
        RuleFor(q => q.Status).Must(s => s is null or "Available" or "Expired" or "Depleted").WithMessage("حالة الدفعة غير صالحة.");
        RuleFor(q => q.ExpiringWithinHours).InclusiveBetween(1, 24 * 30).When(q => q.ExpiringWithinHours is not null);
    }
}

/// <summary>MB-2/MB-4: batches with their countdown; <c>expiringWithinHours</c> = the dashboard's "expiring within N hours".</summary>
internal sealed class GetMealBatchesHandler(KitchenDbContext db, IKitchenContext kitchenContext, TimeProvider time, ICurrentUser currentUser)
    : IQueryHandler<GetMealBatchesQuery, IReadOnlyList<MealBatchSummary>>
{
    public async Task<Result<IReadOnlyList<MealBatchSummary>>> HandleAsync(GetMealBatchesQuery query, CancellationToken ct = default)
    {
        DateTime now = time.GetUtcNow().UtcDateTime;
        IQueryable<MealBatch> rows = db.MealBatches.ApplyKitchenScope(kitchenContext);
        rows = query.MealId is { } m ? rows.Where(b => b.MealId == m) : rows;
        rows = query.LineId is { } l ? rows.Where(b => b.ProductionLineId == l) : rows;
        rows = query.Status switch
        {
            "Available" => rows.Where(b => b.RemainingQty > 0 && b.UseByUtc > now),
            "Expired" => rows.Where(b => b.RemainingQty > 0 && b.UseByUtc <= now),
            "Depleted" => rows.Where(b => b.RemainingQty <= 0),
            _ => rows,
        };
        if (query.ExpiringWithinHours is { } h)
        {
            DateTime until = now.AddHours(h);
            rows = rows.Where(b => b.RemainingQty > 0 && b.UseByUtc > now && b.UseByUtc <= until);
        }

        bool cost = CostVisibility.Visible(currentUser);
        return Result.Success<IReadOnlyList<MealBatchSummary>>([.. (await MealOutReads.BatchesAsync(db, kitchenContext, rows.OrderByDescending(b => b.ProducedAtUtc).Take(500), now, ct)).Select(b => CostVisibility.Redact(b, cost))]);
    }
}

internal sealed class GetMealBatchHandler(KitchenDbContext db, IKitchenContext kitchenContext, TimeProvider time, ICurrentUser currentUser) : IQueryHandler<GetMealBatchQuery, MealBatchSummary>
{
    public async Task<Result<MealBatchSummary>> HandleAsync(GetMealBatchQuery query, CancellationToken ct = default)
    {
        IReadOnlyList<MealBatchSummary> rows = await MealOutReads.BatchesAsync(
            db, kitchenContext, db.MealBatches.ApplyKitchenScope(kitchenContext).Where(b => b.Id == query.Id), time.GetUtcNow().UtcDateTime, ct);
        return rows.Count == 0 ? MealWasteErrors.BatchNotFound : CostVisibility.Redact(rows[0], CostVisibility.Visible(currentUser));
    }
}

internal sealed class CreateMealDistributionValidator : AbstractValidator<CreateMealDistributionCommand>
{
    public CreateMealDistributionValidator()
    {
        RuleFor(c => c.Mode).Must(m => EnumInput.TryParseDefined(m, out MealDistributionMode _)).WithMessage("نوع التوزيع غير صالح.");
        RuleFor(c => c.RecipientNote).MaximumLength(500);
        RuleFor(c => c.Lines).NotEmpty().WithMessage("التوزيع لا يحتوي على بنود.").Must(l => l.Count <= 500);
        RuleForEach(c => c.Lines).ChildRules(l => l.RuleFor(x => x.Quantity).InclusiveBetween(1, 1_000_000).WithMessage("عدد الحصص يجب أن يكون عددًا صحيحًا أكبر من صفر."));
    }
}

/// <summary>MD-1..MD-4: a Draft distribution. Beneficiaries: every line names an active family (the link guard); Destination: an
/// active destination (its name is copied, MD-1); Bulk: a recipient note. A line's override batch needs
/// <c>Kitchen.MealDistributions.OverrideBatch</c> (MB-5). MSP: Sponsor mode - every line names an active donor (never a vendor).</summary>
internal sealed class CreateMealDistributionHandler(
    KitchenDbContext db, IFamilyDirectory families, ISupplierDirectory suppliers, ICurrentUser currentUser) : ICommandHandler<CreateMealDistributionCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateMealDistributionCommand command, CancellationToken ct = default)
    {

        if (command.Lines.Any(l => l.OverrideBatchId is not null) && !currentUser.HasPermission(KitchenPermissions.MealDistributions.OverrideBatch))
        {
            return MealDistributionErrors.OverrideNotPermitted;
        }

        EnumInput.TryParseDefined(command.Mode, out MealDistributionMode mode);
        string? destinationName = null;
        if (mode == MealDistributionMode.Destination && command.DestinationId is { } did)
        {
            DistributionDestination? destination = await db.DistributionDestinations.FirstOrDefaultAsync(d => d.Id == did, ct);
            if (destination is null)
            {
                return DestinationErrors.NotFound;
            }

            if (!destination.IsActive)
            {
                return DestinationErrors.Inactive;
            }

            destinationName = destination.NameAr;
        }

        foreach (NewMealDistributionLine l in command.Lines)
        {
            if (mode == MealDistributionMode.Beneficiaries && l.FamilyId is not { })
            {
                return MealDistributionErrors.BeneficiaryRequired;
            }

            if (mode != MealDistributionMode.Beneficiaries && l.FamilyId is not null)
            {
                return MealDistributionErrors.BeneficiaryNotAllowed;
            }

            if (l.FamilyId is { } family)
            {
                FamilyLinkState state = await FamilyLinkGuard.CheckAsync(db, families, family, ct);
                if (state != FamilyLinkState.Ok)
                {
                    return state == FamilyLinkState.NotFound ? MealDistributionErrors.BeneficiaryNotFound : MealDistributionErrors.BeneficiaryInactive;
                }
            }
        }

        Result sponsors = await CheckSponsorsAsync(mode, command.Lines, ct);
        if (sponsors.IsFailure)
        {
            return sponsors.Error;
        }

        List<Guid> mealIds = [.. command.Lines.Select(l => l.MealId).Distinct()];
        if (await db.Meals.CountAsync(m => mealIds.Contains(m.Id), ct) != mealIds.Count)
        {
            return MealDistributionErrors.MealNotFound;
        }

        List<Guid> lineIds = [.. command.Lines.Where(l => l.LineId is not null).Select(l => l.LineId!.Value).Distinct()];
        if (lineIds.Count > 0)
        {
            Dictionary<Guid, Guid> lineMeals = await db.ProductionLines.AsNoTracking().Where(pl => lineIds.Contains(pl.Id)).ToDictionaryAsync(pl => pl.Id, pl => pl.MealId, ct);
            if (command.Lines.Any(l => l.LineId is { } id && (!lineMeals.TryGetValue(id, out Guid meal) || meal != l.MealId)))
            {
                return MealDistributionErrors.ProductionLineInvalid;
            }
        }

        Result<MealDistribution> created = MealDistribution.Create(
            await DocumentNumbering.NextAsync(db, "kmd_number_seq", "KMD", 6, ct), mode, command.DestinationId, destinationName,
            command.RecipientNote, command.PlannedDate, MealOutReads.Employee(currentUser));
        if (created.IsFailure)
        {
            return created.Error;
        }

        db.MealDistributions.Add(created.Value!);
        foreach (NewMealDistributionLine l in command.Lines)
        {
            Result<MealDistributionLine> line = MealDistributionLine.Create(created.Value!.Id, l.MealId, l.FamilyId, l.SupplierId, l.Quantity, l.OverrideBatchId, l.LineId);
            if (line.IsFailure)
            {
                return line.Error;
            }

            db.MealDistributionLines.Add(line.Value!);
        }

        await db.SaveChangesAsync(ct);
        return created.Value!.Id;
    }

    /// <summary>MSP: Sponsor mode needs a donor on every line; no other mode takes one. A donor must exist, be active and not be a
    /// vendor (owner: a vendor never receives meals).</summary>
    private async Task<Result> CheckSponsorsAsync(MealDistributionMode mode, IReadOnlyList<NewMealDistributionLine> lines, CancellationToken ct)
    {
        foreach (NewMealDistributionLine l in lines)
        {
            if (mode == MealDistributionMode.Sponsor && l.SupplierId is null)
            {
                return MealDistributionErrors.SponsorRequired;
            }

            if (mode != MealDistributionMode.Sponsor && l.SupplierId is not null)
            {
                return MealDistributionErrors.SponsorNotAllowed;
            }
        }

        List<Guid> ids = [.. lines.Where(l => l.SupplierId is not null).Select(l => l.SupplierId!.Value).Distinct()];
        if (ids.Count == 0)
        {
            return Result.Success();
        }

        var found = (await suppliers.GetAsync(ids, ct)).ToDictionary(s => s.Id);
        foreach (Guid id in ids)
        {
            if (!found.TryGetValue(id, out SupplierRef? s))
            {
                return MealDistributionErrors.SponsorNotFound;
            }

            if (!s.Allows(SupplierFeatures.MealRecipient))
            {
                return MealDistributionErrors.SponsorIsVendor;
            }

            if (!s.IsActive)
            {
                return MealDistributionErrors.SponsorInactive;
            }
        }

        return Result.Success();
    }
}

internal static class DistributionLoad
{
    public static async Task<Result<MealDistribution>> ForWriteAsync(KitchenDbContext db, IKitchenContext kitchenContext, Guid id, CancellationToken ct)
    {
        MealDistribution? d = await db.MealDistributions.ApplyKitchenScope(kitchenContext).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (d is null)
        {
            return MealDistributionErrors.NotFound;
        }


        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM kit.\"MealDistributions\" WHERE \"Id\" = {id} FOR UPDATE", ct);
        await db.Entry(d).ReloadAsync(ct);
        return d;
    }
}

internal sealed class ApproveMealDistributionHandler(KitchenDbContext db, IKitchenContext kitchenContext) : ICommandHandler<ApproveMealDistributionCommand>
{
    public async Task<Result> HandleAsync(ApproveMealDistributionCommand command, CancellationToken ct = default)
    {
        Result<MealDistribution> d = await DistributionLoad.ForWriteAsync(db, kitchenContext, command.Id, ct);
        if (d.IsFailure)
        {
            return d.Error;
        }


        Result approved = d.Value!.Approve();
        if (approved.IsFailure)
        {
            return approved;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class DeliverMealDistributionValidator : AbstractValidator<DeliverMealDistributionCommand>
{
    public DeliverMealDistributionValidator()
    {
        RuleFor(c => c.ReceiverName).MaximumLength(200);
        RuleFor(c => c.ShortfallReason).MaximumLength(500);
        RuleForEach(c => c.Lines).ChildRules(l => l.RuleFor(x => x.Delivered).GreaterThanOrEqualTo(0));
        // KV2-RV (24): one entry per line - a repeated line would be counted (and wasted) twice.
        RuleFor(c => c.Lines).Must(ls => ls is null || ls.Select(l => l.LineId).Distinct().Count() == ls.Count)
            .WithMessage("لا يتكرر السطر في التسليم.");
    }
}

/// <summary>MD-6/MD-8: delivery - per line (default: as dispatched); servings dispatched but not delivered need a reason and become
/// waste (they had left their batches already, so MB-8 holds).</summary>
internal sealed class DeliverMealDistributionHandler(KitchenDbContext db, IKitchenContext kitchenContext, ICurrentUser currentUser, TimeProvider time)
    : ICommandHandler<DeliverMealDistributionCommand>
{
    public async Task<Result> HandleAsync(DeliverMealDistributionCommand command, CancellationToken ct = default)
    {
        Result<MealDistribution> loaded = await DistributionLoad.ForWriteAsync(db, kitchenContext, command.Id, ct);
        if (loaded.IsFailure)
        {
            return loaded.Error;
        }

        MealDistribution d = loaded.Value!;

        List<MealDistributionLine> lines = await db.MealDistributionLines.Where(l => l.DistributionId == d.Id).ToListAsync(ct);
        var given = (command.Lines ?? []).ToDictionary(l => l.LineId, l => l.Delivered);
        if (given.Keys.Any(k => lines.All(l => l.Id != k)))
        {
            return MealDistributionErrors.LineNotFound;
        }

        int shortfall = 0;
        foreach (MealDistributionLine l in lines)
        {
            Result set = l.SetDelivered(given.GetValueOrDefault(l.Id, l.DispatchedQty));
            if (set.IsFailure)
            {
                return set;
            }

            shortfall += l.DispatchedQty - l.DeliveredQty!.Value;
        }

        if (shortfall > 0 && string.IsNullOrWhiteSpace(command.ShortfallReason))
        {
            return MealDistributionErrors.ShortfallReasonRequired;
        }

        Result delivered = d.Deliver(command.ActualDate ?? OrganizationCalendar.Today(time), command.ReceiverName, shortfall > 0 ? command.ShortfallReason : null);
        if (delivered.IsFailure)
        {
            return delivered;
        }

        DateTime now = time.GetUtcNow().UtcDateTime;
        List<MealDistributionAllocation> allocations = await db.MealDistributionAllocations.Where(a => a.DistributionId == d.Id).OrderByDescending(a => a.Id).ToListAsync(ct);
        foreach (MealDistributionLine l in lines.Where(l => l.DeliveredQty < l.DispatchedQty))
        {
            int missing = l.DispatchedQty - l.DeliveredQty!.Value;
            foreach (MealDistributionAllocation a in allocations.Where(a => a.LineId == l.Id))
            {
                if (missing == 0)
                {
                    break;
                }

                int qty = Math.Min(missing, a.Qty);
                MealBatch batch = await db.MealBatches.ApplyKitchenScope(kitchenContext).FirstAsync(b => b.Id == a.MealBatchId, ct);
                Result<MealWaste> w = await MealWasteWriter.WasteAsync(
                    db, batch, qty, MealWasteReason.Other, command.ShortfallReason, MealOutReads.Employee(currentUser), d.Id, takeFromBatch: false, now, ct);
                if (w.IsFailure)
                {
                    return w.Error;
                }

                missing -= qty;
            }
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>MD-9: cancel - a Draft or Approved one moved nothing; a Dispatched one needs a reason, and each allocation goes back to
/// its batch unless the batch has expired since, then it is waste (reason Expired).</summary>
internal sealed class CancelMealDistributionHandler(KitchenDbContext db, IKitchenContext kitchenContext, ICurrentUser currentUser, TimeProvider time)
    : ICommandHandler<CancelMealDistributionCommand>
{
    public async Task<Result> HandleAsync(CancelMealDistributionCommand command, CancellationToken ct = default)
    {
        Result<MealDistribution> loaded = await DistributionLoad.ForWriteAsync(db, kitchenContext, command.Id, ct);
        if (loaded.IsFailure)
        {
            return loaded.Error;
        }

        MealDistribution d = loaded.Value!;

        bool dispatched = d.Status == MealDistributionStatus.Dispatched;
        Result cancelled = d.Cancel(command.Reason);
        if (cancelled.IsFailure)
        {
            return cancelled;
        }

        if (dispatched)
        {
            DateTime now = time.GetUtcNow().UtcDateTime;
            Guid? employee = MealOutReads.Employee(currentUser);
            foreach (MealDistributionAllocation a in await db.MealDistributionAllocations.Where(x => x.DistributionId == d.Id).ToListAsync(ct))
            {
                MealBatch batch = await db.MealBatches.ApplyKitchenScope(kitchenContext).FirstAsync(b => b.Id == a.MealBatchId, ct);
                if (batch.IsExpired(now))
                {
                    Result<MealWaste> w = await MealWasteWriter.WasteAsync(
                        db, batch, a.Qty, MealWasteReason.Expired, command.Reason, employee, d.Id, takeFromBatch: false, now, ct);
                    if (w.IsFailure)
                    {
                        return w.Error;
                    }
                }
                else
                {
                    batch.Restore(a.Qty);
                    MealLedgerWriter.Record(db, batch.Id, a.Qty, MealTransactionType.Distributed, now, nameof(MealDistribution), d.Id, employee)
                        .SetLine(batch.ProductionLineId);
                }
            }
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class GetMealDistributionsValidator : AbstractValidator<GetMealDistributionsQuery>
{
    public GetMealDistributionsValidator()
    {
        RuleFor(q => q.Status).Must(s => s is null || EnumInput.TryParseDefined(s, out MealDistributionStatus _)).WithMessage("الحالة غير صالحة.");
        RuleFor(q => q.Mode).Must(s => s is null || EnumInput.TryParseDefined(s, out MealDistributionMode _)).WithMessage("نوع التوزيع غير صالح.");
    }
}

internal sealed class GetMealDistributionsHandler(KitchenDbContext db, IKitchenContext kitchenContext, ISupplierDirectory suppliers)
    : IQueryHandler<GetMealDistributionsQuery, IReadOnlyList<MealDistributionSummary>>
{
    public async Task<Result<IReadOnlyList<MealDistributionSummary>>> HandleAsync(GetMealDistributionsQuery query, CancellationToken ct = default)
    {
        IQueryable<MealDistribution> rows = db.MealDistributions.ApplyKitchenScope(kitchenContext);
        if (EnumInput.TryParseDefined(query.Status, out MealDistributionStatus status))
        {
            rows = rows.Where(d => d.Status == status);
        }

        if (EnumInput.TryParseDefined(query.Mode, out MealDistributionMode mode))
        {
            rows = rows.Where(d => d.Mode == mode);
        }

        if (query.SupplierId is { } supplier)
        {
            rows = rows.Where(d => db.MealDistributionLines.Any(l => l.DistributionId == d.Id && l.SupplierId == supplier));
        }

        return Result.Success(await MealOutReads.DistributionsAsync(db, kitchenContext, suppliers, rows.OrderByDescending(d => d.CreatedAtUtc).Take(500), ct));
    }
}

internal sealed class GetMealDistributionHandler(KitchenDbContext db, IKitchenContext kitchenContext, ISupplierDirectory suppliers) : IQueryHandler<GetMealDistributionQuery, MealDistributionSummary>
{
    public async Task<Result<MealDistributionSummary>> HandleAsync(GetMealDistributionQuery query, CancellationToken ct = default)
    {
        IReadOnlyList<MealDistributionSummary> rows = await MealOutReads.DistributionsAsync(
            db, kitchenContext, suppliers, db.MealDistributions.ApplyKitchenScope(kitchenContext).Where(d => d.Id == query.Id), ct);
        return rows.Count == 0 ? MealDistributionErrors.NotFound : rows[0];
    }
}

internal sealed class CreateMealWasteValidator : AbstractValidator<CreateMealWasteCommand>
{
    public CreateMealWasteValidator()
    {
        RuleFor(c => c.Quantity).InclusiveBetween(1, 1_000_000).WithMessage("عدد الحصص يجب أن يكون عددًا صحيحًا أكبر من صفر.");
        RuleFor(c => c.Reason).Must(r => EnumInput.TryParseDefined(r, out MealWasteReason _)).WithMessage("سبب الهالك غير صالح.");
        RuleFor(c => c.Notes).MaximumLength(500);
    }
}

/// <summary>MB-7: waste servings of one batch by hand (not more than it has). Production rework (D10): or of one production line,
/// taken from its batches earliest use-by first (the same FEFO as a distribution); the answer is the first waste row's id.</summary>
internal sealed class CreateMealWasteHandler(KitchenDbContext db, IKitchenContext kitchenContext, ICurrentUser currentUser, TimeProvider time)
    : ICommandHandler<CreateMealWasteCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateMealWasteCommand command, CancellationToken ct = default)
    {
        if (command.MealBatchId is null == command.LineId is null)
        {
            return MealWasteErrors.SourceRequired;
        }

        EnumInput.TryParseDefined(command.Reason, out MealWasteReason reason);
        DateTime now = time.GetUtcNow().UtcDateTime;
        Guid? employee = MealOutReads.Employee(currentUser);
        if (command.MealBatchId is { } batchId)
        {
            MealBatch? batch = await db.MealBatches.ApplyKitchenScope(kitchenContext).FirstOrDefaultAsync(b => b.Id == batchId, ct);
            if (batch is null)
            {
                return MealWasteErrors.BatchNotFound;
            }

            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM kit.\"MealBatches\" WHERE \"Id\" = {batch.Id} FOR UPDATE", ct);
            await db.Entry(batch).ReloadAsync(ct);
            Result<MealWaste> waste = await MealWasteWriter.WasteAsync(
                db, batch, command.Quantity, reason, command.Notes, employee, null, takeFromBatch: true, now, ct);
            if (waste.IsFailure)
            {
                return waste.Error;
            }

            await db.SaveChangesAsync(ct);
            return waste.Value!.Id;
        }

        Guid lineId = command.LineId!.Value;
        if (!await db.ProductionLines.ApplyKitchenScope(kitchenContext).AnyAsync(l => l.Id == lineId, ct))
        {
            return MealWasteErrors.LineNotFound;
        }

        Guid[] ids = [.. await db.MealBatches.ApplyKitchenScope(kitchenContext)
            .Where(b => b.ProductionLineId == lineId && b.RemainingQty > 0).OrderBy(b => b.Id).Select(b => b.Id).ToListAsync(ct)];
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM kit.\"MealBatches\" WHERE \"Id\" = ANY({ids}) ORDER BY \"Id\" FOR UPDATE", ct);
        List<MealBatch> batches = await db.MealBatches.Where(b => ids.Contains(b.Id)).ToListAsync(ct);
        foreach (MealBatch b in batches)
        {
            await db.Entry(b).ReloadAsync(ct);
        }

        // Waste may take expired servings too (that is what they become), so allocate over every batch with servings left.
        List<MealBatch> ordered = [.. batches.Where(b => b.RemainingQty > 0).OrderBy(b => b.UseByUtc).ThenBy(b => b.ProducedAtUtc).ThenBy(b => b.Id)];
        if (ordered.Sum(b => b.RemainingQty) < command.Quantity)
        {
            return MealWasteErrors.InsufficientStock;
        }

        Guid? first = null;
        int left = command.Quantity;
        foreach (MealBatch b in ordered)
        {
            if (left == 0)
            {
                break;
            }

            int take = Math.Min(left, b.RemainingQty);
            Result<MealWaste> waste = await MealWasteWriter.WasteAsync(db, b, take, reason, command.Notes, employee, null, takeFromBatch: true, now, ct);
            if (waste.IsFailure)
            {
                return waste.Error;
            }

            first ??= waste.Value!.Id;
            left -= take;
        }

        await db.SaveChangesAsync(ct);
        return first!.Value;
    }
}

internal sealed class GetMealWasteHandler(KitchenDbContext db, IKitchenContext kitchenContext) : IQueryHandler<GetMealWasteQuery, IReadOnlyList<MealWasteSummary>>
{
    public async Task<Result<IReadOnlyList<MealWasteSummary>>> HandleAsync(GetMealWasteQuery query, CancellationToken ct = default)
    {
        IQueryable<MealWaste> rows = db.MealWaste.ApplyKitchenScope(kitchenContext);
        rows = query.MealBatchId is { } b ? rows.Where(w => w.MealBatchId == b) : rows;
        rows = query.LineId is { } line ? rows.Where(w => w.ProductionLineId == line) : rows;
        return await rows.AsNoTracking().OrderByDescending(w => w.CreatedAtUtc).Take(500)
            .Join(db.MealBatches, w => w.MealBatchId, x => x.Id, (w, x) => new MealWasteSummary(
                w.Id, w.Number, w.MealBatchId, x.Number, w.ProductionLineId, w.Quantity, w.Reason.ToString(), w.Notes, w.EmployeeId, w.SourceDistributionId,
                w.CreatedAtUtc))
            .ToListAsync(ct);
    }
}

/// <summary>MB-6 (Development only): the expiry job's logic as of an instant.</summary>
internal sealed class RunMealExpiryHandler(KitchenDbContext db) : ICommandHandler<RunMealExpiryCommand, int>
{
    public async Task<Result<int>> HandleAsync(RunMealExpiryCommand command, CancellationToken ct = default) =>
        await Infrastructure.Jobs.MealExpiryJob.RunAsync(db, command.AsOfUtc, ct);
}
