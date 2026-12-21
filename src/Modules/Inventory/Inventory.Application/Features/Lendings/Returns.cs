using Beneficiaries.Contracts;
using BuildingBlocks;
using BuildingBlocks.Documents;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using BuildingBlocks.Persistence;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Events;
using Inventory.Contracts.Lending;
using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using Inventory.Domain.Lending;
using Inventory.Domain.Stock;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Inventory.Infrastructure.Lendings;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using SharedKernel;
using LendingEntity = Inventory.Domain.Lending.Lending;

namespace Inventory.Application.Features.Lendings;

internal sealed class RecordLendingReturnValidator : AbstractValidator<RecordLendingReturnCommand>
{
    public RecordLendingReturnValidator()
    {
        RuleFor(c => c.LendingId).NotEmpty();
        RuleFor(c => c.WarehouseId).NotEmpty();
        RuleFor(c => c.ReturnedByName).NotEmpty().WithMessage("اسم من أعاد الأجهزة مطلوب.").MaximumLength(LendingReturn.NameMax);
        RuleFor(c => c.Notes).MaximumLength(1000);
        RuleFor(c => c.Lines).NotEmpty().WithMessage("حدد جهازًا واحدًا على الأقل.");
        RuleForEach(c => c.Lines).ChildRules(l =>
        {
            l.RuleFor(x => x.ConditionIn).Must(s => EnumInput.TryParseDefined<UnitCondition>(s, out _)).WithMessage("الحالة عند الإرجاع غير صالحة.");
            l.RuleFor(x => x.Outcome).Must(s => EnumInput.TryParseDefined<ReturnLineOutcome>(s, out _)).WithMessage("نتيجة الإرجاع غير صالحة.");
            l.RuleFor(x => x.Note).MaximumLength(500);
        });
    }
}

/// <summary>
/// Inventory.Lending.Manage «استلام مرتجع إعارة» (plan §5 "Return", "End date", D14), ONE transaction:
/// <list type="bullet">
/// <item>lines must be open lines of this lending, each once (409 <c>LendingReturn.LineNotOpen</c> / <c>DuplicateLine</c>);</item>
/// <item><c>returnedOn</c> ≥ lent on and ≤ today (400 <c>LendingReturn.InvalidDate</c>);</item>
/// <item>the return warehouse is main and in the caller's write scope (may differ from the issuing one);</item>
/// <item>ToStock / ToMaintenance / ToRetirement → stock +1 (<c>LendingReturn</c> ledger row) in the return warehouse; Lost → no
/// stock change, the unit leaves every warehouse;</item>
/// <item>each line gets <c>returned_on</c>; when no line stays open the lending is Returned with <c>actual_end_date</c>;</item>
/// <item>ToRetirement / Lost lines create ONE Pending retirement request for this return (D14).</item>
/// </list>
/// </summary>
internal sealed class RecordLendingReturnHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<RecordLendingReturnCommand, LendingReturnCreated>
{
    public async Task<Result<LendingReturnCreated>> HandleAsync(RecordLendingReturnCommand command, CancellationToken ct = default)
    {
        LendingEntity? lending = await db.Lendings.ApplyWarehouseScope(warehouseContext).FirstOrDefaultAsync(l => l.Id == command.LendingId, ct);
        if (lending is null)
        {
            return LendingErrors.NotFound;
        }

        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, command.WarehouseId, ct);
        if (scope.IsFailure)
        {
            return scope.Error;
        }

        Result active = await WarehouseActiveRule.EnsureActiveAsync(db, command.WarehouseId, ct); // RVF: never into an inactive warehouse
        if (active.IsFailure)
        {
            return active.Error;
        }

        if (await LendingWrites.EnsureMainWarehouseAsync(db, command.WarehouseId, ct) is { IsFailure: true } main)
        {
            return main.Error;
        }

        if (!lending.IsOut)
        {
            return LendingErrors.NotActive;
        }

        if (command.Lines.Select(l => l.LendingItemId).Distinct().Count() != command.Lines.Count)
        {
            return LendingReturnErrors.DuplicateLine;
        }

        DateOnly today = OrganizationCalendar.Today(timeProvider);
        if (command.ReturnedOn < lending.LentOn || command.ReturnedOn > today)
        {
            return LendingReturnErrors.InvalidDate;
        }

        List<Guid> itemIds = [.. command.Lines.Select(l => l.LendingItemId)];
        Dictionary<Guid, LendingItem> items = await db.LendingItems.Where(i => itemIds.Contains(i.Id) && i.LendingId == lending.Id).ToDictionaryAsync(i => i.Id, ct);
        if (items.Count != itemIds.Count || items.Values.Any(i => !i.IsOpen))
        {
            return LendingReturnErrors.LineNotOpen;
        }

        var employeeId = Guid.Parse(currentUser.UserId!);
        DateTime now = timeProvider.GetUtcNow().UtcDateTime;
        string number = await DocumentNumbering.NextAsync(db, "lrt_seq", "LRT", 6, ct);
        LendingReturn ret = LendingReturn.Create(number, lending.Id, command.ReturnedOn, employeeId, command.ReturnedByName, command.WarehouseId, command.Notes).ValueOrThrow();
        db.LendingReturns.Add(ret);
        await db.SaveChangesAsync(ct);

        int daysOut = command.ReturnedOn.DayNumber - lending.LentOn.DayNumber;
        List<ReturnedLineRef> eventLines = [];
        List<(UnitSnapshot Unit, LendableUnitStatus Restore, Guid? RestoreWarehouse, bool Lost)> toRetire = [];
        foreach (ReturnLineInput line in command.Lines)
        {
            LendingItem item = items[line.LendingItemId];
            EnumInput.TryParseDefined(line.ConditionIn, out UnitCondition conditionIn);
            EnumInput.TryParseDefined(line.Outcome, out ReturnLineOutcome outcome);
            (LendableUnitStatus status, Guid? warehouse, UnitEventType type, LendingItemOutcome itemOutcome) = outcome switch
            {
                ReturnLineOutcome.ToStock => (LendableUnitStatus.Available, (Guid?)command.WarehouseId, UnitEventType.Returned, LendingItemOutcome.Returned),
                ReturnLineOutcome.ToMaintenance => (LendableUnitStatus.UnderMaintenance, command.WarehouseId, UnitEventType.ReturnedToMaintenance, LendingItemOutcome.Returned),
                ReturnLineOutcome.ToRetirement => (LendableUnitStatus.PendingRetirement, command.WarehouseId, UnitEventType.ReturnedForRetirement, LendingItemOutcome.Retired),
                _ => (LendableUnitStatus.PendingRetirement, null, UnitEventType.ReportedLost, LendingItemOutcome.Lost),
            };
            string note = $"المدة {daysOut} يومًا · {LendingLabels.Ar(conditionIn)}" + (string.IsNullOrWhiteSpace(line.Note) ? "" : $" · {line.Note}");
            Result<UnitSnapshot> changed = await LendableUnitWriter.ChangeAsync(
                db, item.UnitId, LendableUnitStatus.OnLoan, new UnitChange(status, conditionIn, SetWarehouse: true, WarehouseId: warehouse),
                new UnitEventContext(type, now, employeeId, note, lending.FamilyId, lending.BeneficiaryId, "LendingReturn", ret.Id, ret.Number),
                ct);
            if (changed.IsFailure)
            {
                return changed.Error;
            }

            UnitSnapshot unit = changed.Value!;
            if (warehouse is { } wh)
            {
                Result moved = await LendingStock.MoveAsync(
                    db, VoucherType.LendingReturn, ret.Id, ret.Number, command.ReturnedOn, employeeId, unit.ProductId, wh, 1, item.Id, now, ct);
                if (moved.IsFailure)
                {
                    return moved.Error;
                }
            }

            if (outcome is ReturnLineOutcome.ToRetirement or ReturnLineOutcome.Lost)
            {
                toRetire.Add((unit, LendableUnitStatus.UnderMaintenance, command.WarehouseId, outcome == ReturnLineOutcome.Lost));
            }

            item.Close(itemOutcome, command.ReturnedOn, ret.Id, now).ThrowIfFailed();
            db.LendingReturnItems.Add(LendingReturnItem.Create(ret.Id, item.Id, conditionIn, outcome, line.Note).ValueOrThrow());
            string productName = await db.Items.Where(p => p.Id == unit.ProductId).Select(p => p.NameAr).FirstAsync(ct);
            eventLines.Add(new ReturnedLineRef(unit.UnitNumber, productName, conditionIn.ToString(), LendingLabels.Ar(conditionIn), outcome.ToString(), daysOut));
        }

        bool anyOpen = await db.LendingItems.AnyAsync(i => i.LendingId == lending.Id && i.HandedOverAtUtc != null && i.ClosedAtUtc == null && !itemIds.Contains(i.Id), ct);
        lending.ApplyReturn(anyOpen, command.ReturnedOn).ThrowIfFailed();

        RetirementRequest? request = null;
        if (toRetire.Count > 0)
        {
            bool onlyLost = toRetire.All(r => r.Lost);
            request = RetirementRequest.Create(
                await DocumentNumbering.NextAsync(db, "rtr_seq", "RTR", 6, ct), command.WarehouseId,
                onlyLost ? RetirementReason.Lost : RetirementReason.Damaged,
                $"{(onlyLost ? "مفقود" : "تالف")} عند الإرجاع - {lending.Number} / {ret.Number}", null, employeeId, now, ret.Id).ValueOrThrow();
            db.RetirementRequests.Add(request);
            foreach ((UnitSnapshot unit, LendableUnitStatus restore, Guid? restoreWarehouse, bool _) in toRetire)
            {
                db.RetirementRequestItems.Add(RetirementRequestItem.ForUnit(request.Id, unit.Id, restore, restoreWarehouse, unit.UnitValue).ValueOrThrow());
                Result<UnitSnapshot> requested = await LendableUnitWriter.ChangeAsync(
                    db, unit.Id, LendableUnitStatus.PendingRetirement, new UnitChange(LendableUnitStatus.PendingRetirement),
                    new UnitEventContext(UnitEventType.RetirementRequested, now, employeeId, LendingLabels.Ar(request.Reason), lending.FamilyId,
                        lending.BeneficiaryId, "RetirementRequest", request.Id, request.Number),
                    ct);
                if (requested.IsFailure)
                {
                    return requested.Error;
                }
            }
        }

        db.Outbox().Enqueue(new LendingItemsReturned(
            Guid.CreateVersion7(), timeProvider.GetUtcNow(), lending.Id, lending.Number, ret.Id, ret.Number, lending.FamilyId, ret.ReturnedOn,
            eventLines, lending.Status == LendingStatus.Returned, lending.ActualEndDate, employeeId,
            lending.NeedId, lending.NeedId is null ? null : lending.Status == LendingStatus.Returned));
        await db.SaveChangesAsync(ct);
        return new LendingReturnCreated(ret.Id, ret.Number, lending.Status.ToString(), request?.Id, request?.Number);
    }
}

internal sealed class GetLendingReturnHandler(InventoryDbContext db, IWarehouseContext warehouseContext)
    : IQueryHandler<GetLendingReturnQuery, LendingReturnDetail>
{
    public async Task<Result<LendingReturnDetail>> HandleAsync(GetLendingReturnQuery q, CancellationToken ct = default)
    {
        LendingReturn? r = await db.LendingReturns.ApplyWarehouseScope(db.Lendings, warehouseContext).AsNoTracking().FirstOrDefaultAsync(x => x.Id == q.Id, ct);
        if (r is null)
        {
            return Result.Failure<LendingReturnDetail>(LendingReturnErrors.NotFound);
        }

        var lending = await db.Lendings.Where(l => l.Id == r.LendingId).Select(l => new { l.Number, l.FamilyId }).FirstAsync(ct);
        return Result.Success(new LendingReturnDetail(
            r.Id, r.Number, r.LendingId, lending.Number, lending.FamilyId, r.ReturnedOn, r.ReturnedByName, r.WarehouseId, r.ReceivedByEmployeeId, r.Notes,
            await ReturnLines.ReadAsync(db, r.Id, ct)));
    }
}

/// <para><b>AMS0002 (non-handler list):</b> the caller scoped the return first; its own lines only.</para>
internal static class ReturnLines
{
#pragma warning disable AMS0002 // the caller scoped the return; its own lines only
    public static async Task<List<LendingReturnLineDetail>> ReadAsync(InventoryDbContext db, Guid returnId, CancellationToken ct)
    {
        var rows = await db.LendingReturnItems.Where(i => i.ReturnId == returnId)
            .Join(db.LendingItems, ri => ri.LendingItemId, li => li.Id, (ri, li) => new { ri, li })
            .Join(db.LendableUnits, x => x.li.UnitId, u => u.Id, (x, u) => new { x.ri, x.li, u })
            .Join(db.Items, x => x.u.ProductId, p => p.Id, (x, p) => new
            {
                x.li.Id,
                x.li.UnitId,
                x.u.UnitNumber,
                p.NameAr,
                x.li.ConditionOut,
                x.ri.ConditionIn,
                x.ri.Outcome,
                x.ri.NotesIn,
            })
            .OrderBy(x => x.UnitNumber).ToListAsync(ct);
        return [.. rows.Select(x => new LendingReturnLineDetail(
            x.Id, x.UnitId, x.UnitNumber, x.NameAr, x.ConditionOut.ToString(), x.ConditionIn.ToString(), LendingLabels.Ar(x.ConditionIn),
            x.Outcome.ToString(), LendingLabels.Ar(x.Outcome), x.NotesIn))];
    }
#pragma warning restore AMS0002
}

/// <summary>Plan §10 «إيصال استلام مرتجع»: units, condition in, outcome.</summary>
internal sealed class GetLendingReturnReceiptPdfHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, IFamilyDirectory families, IOrganizationBrandingSource brandingSource,
    ICurrentUser currentUser, TimeProvider timeProvider)
    : IQueryHandler<GetLendingReturnReceiptPdfQuery, LendingFile>
{
    public async Task<Result<LendingFile>> HandleAsync(GetLendingReturnReceiptPdfQuery q, CancellationToken ct = default)
    {
        LendingReturn? r = await db.LendingReturns.ApplyWarehouseScope(db.Lendings, warehouseContext).AsNoTracking().FirstOrDefaultAsync(x => x.Id == q.Id, ct);
        if (r is null)
        {
            return Result.Failure<LendingFile>(LendingReturnErrors.NotFound);
        }

        var lending = await db.Lendings.Where(l => l.Id == r.LendingId).Select(l => new { l.Number, l.FamilyId, l.LentOn }).FirstAsync(ct);
        FamilyRef? family = (await families.GetAsync([lending.FamilyId], ct)).FirstOrDefault();
        List<LendingReturnLineDetail> lines = await ReturnLines.ReadAsync(db, r.Id, ct);
        var model = new DocumentModel(
            new PdfPageInfo("إيصال استلام مرتجع إعارة", r.Number, r.Number, $"{r.Number} · {lending.Number}", "مستند داخلي",
                currentUser.DisplayName, timeProvider.GetUtcNow().UtcDateTime),
            [
                new DocTitle("إيصال استلام مرتجع إعارة", []),
                new DocKeyValues([
                    ("رقم المرتجع", r.Number), ("رقم الإعارة", lending.Number),
                    ("المستفيد", family is null ? "—" : $"{family.Number} - {family.FullNameAr}"), ("أعادها", r.ReturnedByName),
                    ("من", LendingWrites.Date(lending.LentOn)), ("إلى", LendingWrites.Date(r.ReturnedOn)),
                    ("المدة", $"{r.ReturnedOn.DayNumber - lending.LentOn.DayNumber} يومًا"), ("ملاحظات", r.Notes ?? "—"),
                ]),
                new DocTable(
                    [new PdfColumn("رقم الجهاز", 2), new PdfColumn("الصنف", 3), new PdfColumn("الحالة عند الإرجاع", 2), new PdfColumn("النتيجة", 2)],
                    [.. lines.Select(l => (IReadOnlyList<string>)[l.UnitNumber, l.ProductNameAr, l.ConditionInAr, l.OutcomeAr])]),
                new DocColumns([
                    [new DocText("توقيع من أعاد الأجهزة: ........................")],
                    [new DocText("توقيع أمين المخزن: ........................")],
                ]),
            ]);
        return Result.Success(new LendingFile(PdfDocumentRenderer.Render(model, await brandingSource.GetAsync(ct)), "application/pdf", $"مرتجع-{r.Number}.pdf"));
    }
}
