using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using SharedKernel;

namespace Kitchen.Domain.Lines;

/// <summary>A production line's status moved; one handler writes the history row (the KX/SE-A2 pattern).</summary>
internal sealed record ProductionLineStatusChanged(Guid LineId, ProductionLineStatus? From, ProductionLineStatus To, string? Note, bool BySystem) : IDomainEvent;

/// <summary>
/// KV2 (BRD PQ-2…12, §9.1): one meal of a production request, <c>KPO_</c>. The recipe version is frozen on the line. Estimates are
/// frozen at approval (R5). <see cref="PlannedServings"/> locks after the first confirmed run (PQ-9, R8).
/// <see cref="ProducedServings"/> is the sum of its confirmed runs, kept by the run confirm and the run delete.
/// </summary>
internal sealed class ProductionLine : Entity, IAuditable
{
    private ProductionLine()
    {
    }

    public const int NameMaxLength = 120;
    public const int NotesMaxLength = 500;

    public string Number { get; private set; } = null!;

    /// <summary>Optional human name (owner, 2026-12-02); a reader shows the meal name when it is null.</summary>
    public string? NameAr { get; private set; }

    /// <summary>Plan A2: optional notes (≤ 500), editable in any status.</summary>
    public string? Notes { get; private set; }
    /// <summary>The fund this line was once paid from. History only: Finance picks the fund that serves the kitchen.</summary>
    public Guid? FundId { get; private set; }

    /// <summary>PNK: the main warehouse materials come from at approval and leftovers go back to by default.</summary>
    public Guid? WarehouseId { get; private set; }

    public Guid? ApprovedByEmployeeId { get; private set; }
    public Guid MealId { get; private set; }
    public Guid? SponsorSupplierId { get; private set; }
    public Guid RecipeVersionId { get; private set; }
    public int PlannedServings { get; private set; }
    public DateOnly PlannedDate { get; private set; }
    public ProductionLineStatus Status { get; private set; }
    public string? ClosedReason { get; private set; }
    public decimal? EstCost { get; private set; }
    public decimal? EstPerServing { get; private set; }
    public DateOnly? EstReadyDate { get; private set; }
    public DateTime? ApprovedAtUtc { get; private set; }
    public int ProducedServings { get; private set; }
    public int RunCount { get; private set; }
    public DateTime? FirstRunAtUtc { get; private set; }
    public DateTime? LastRunAtUtc { get; private set; }
    public DateTime? ClosedAtUtc { get; private set; }

    /// <summary>When an order for this line's materials was cancelled or came short (association_docs#301): what it was to bring is no
    /// longer on its way. Cleared by readiness once nothing is left to buy.</summary>
    public DateTime? PurchaseCutShortAtUtc { get; private set; }

    public bool IsOpen => Status is not (ProductionLineStatus.Produced or ProductionLineStatus.ClosedShort or ProductionLineStatus.Cancelled);

    public bool IsApproved => ApprovedAtUtc is not null && IsOpen;

    public int OpenServings => IsOpen ? Math.Max(0, PlannedServings - ProducedServings) : 0;

    public static Result<ProductionLine> Create(
        string number, Guid mealId, Guid? sponsorSupplierId, Guid recipeVersionId, int plannedServings, DateOnly plannedDate,
        Guid? warehouseId, string? nameAr = null)
    {
        if (DomainErrors.Blank(number))
        {
            return DomainErrors.NumberRequired;
        }

        if (mealId == Guid.Empty || recipeVersionId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (plannedServings <= 0)
        {
            return LineErrors.ServingsRequired;
        }

        ProductionLine line = new()
        {
            Number = number,
            MealId = mealId,
            SponsorSupplierId = sponsorSupplierId,
            WarehouseId = warehouseId,
            RecipeVersionId = recipeVersionId,
            PlannedServings = plannedServings,
            PlannedDate = plannedDate,
            Status = ProductionLineStatus.Draft,
        };
        Result named = line.Rename(nameAr);
        if (named.IsFailure)
        {
            return named.Error;
        }

        line.AddDomainEvent(new ProductionLineStatusChanged(line.Id, null, ProductionLineStatus.Draft, null, false));
        return line;
    }

    /// <summary>A label only: allowed in every status (null or blank clears it, the meal name shows).</summary>
    public Result Rename(string? nameAr)
    {
        string? name = string.IsNullOrWhiteSpace(nameAr) ? null : nameAr.Trim();
        if (name is { Length: > NameMaxLength })
        {
            return DomainErrors.ValueOutOfRange;
        }

        NameAr = name;
        return Result.Success();
    }

    public void MarkPurchaseCutShort(DateTime atUtc) => PurchaseCutShortAtUtc ??= atUtc;

    public void ClearPurchaseCutShort() => PurchaseCutShortAtUtc = null;

    /// <summary>Plan A2: the line's notes; blank clears them.</summary>
    public Result SetNotes(string? notes)
    {
        string? text = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        if (text is { Length: > NotesMaxLength })
        {
            return DomainErrors.ValueOutOfRange;
        }

        Notes = text;
        return Result.Success();
    }

    public Result UpdateDraft(int plannedServings, DateOnly plannedDate, Guid recipeVersionId)
    {
        if (Status != ProductionLineStatus.Draft)
        {
            return LineErrors.NotDraft;
        }

        if (plannedServings <= 0)
        {
            return LineErrors.ServingsRequired;
        }

        PlannedServings = plannedServings;
        PlannedDate = plannedDate;
        RecipeVersionId = recipeVersionId;
        return Result.Success();
    }

    /// <summary>PQ-9: the quantity locks after the first confirmed run.</summary>
    public Result SetPlannedServings(int plannedServings)
    {
        if (RunCount > 0)
        {
            return LineErrors.QuantityLocked;
        }

        if (!IsOpen)
        {
            return LineErrors.NotOpen;
        }

        if (plannedServings <= 0)
        {
            return LineErrors.ServingsRequired;
        }

        PlannedServings = plannedServings;
        return Result.Success();
    }

    public void SetSponsor(Guid? sponsorSupplierId) => SponsorSupplierId = sponsorSupplierId;

    /// <summary>PNK: the warehouse is changed until «إنتاج» (D3).</summary>
    public Result SetWarehouse(Guid? warehouseId)
    {
        if (!IsOpen)
        {
            return LineErrors.NotOpen;
        }

        if (Status == ProductionLineStatus.InProduction || RunCount > 0)
        {
            return LineErrors.SourcesLocked;
        }

        // KL-A6 (Q11): an approved line's materials are counted in its warehouse - the warehouse is fixed from approval on.
        if (ApprovedAtUtc != null && warehouseId != WarehouseId)
        {
            return LineErrors.WarehouseLocked;
        }

        WarehouseId = warehouseId;
        return Result.Success();
    }

    /// <summary>PQ-7 (R5): estimates frozen at approval.</summary>
    public Result Approve(decimal? estCost, DateOnly? estReadyDate, DateTime nowUtc, Guid? by = null)
    {
        if (Status != ProductionLineStatus.Draft)
        {
            return LineErrors.NotDraft;
        }

        if (WarehouseId is null)
        {
            return LineErrors.SourcesRequired;
        }

        ApprovedByEmployeeId = by;

        EstCost = estCost is null ? null : decimal.Round(estCost.Value, 2);
        EstPerServing = estCost is null ? null : decimal.Round(estCost.Value / PlannedServings, 4);
        EstReadyDate = estReadyDate;
        ApprovedAtUtc = nowUtc;
        ChangeStatus(ProductionLineStatus.AwaitingMaterials, "اعتُمد", bySystem: false);
        return Result.Success();
    }

    /// <summary>KPW: «إنتاج» - Ready → InProduction.</summary>
    public Result Start(DateTime nowUtc)
    {
        if (Status != ProductionLineStatus.Ready)
        {
            return LineErrors.NotReady;
        }

        FirstRunAtUtc ??= nowUtc;
        ChangeStatus(ProductionLineStatus.InProduction, null, bySystem: false);
        return Result.Success();
    }

    /// <summary>KPW: a line in production (or an older partly produced one) can be finished.</summary>
    public bool CanFinish => LineStatusView.Display(Status) == ProductionLineStatus.InProduction;

    public void SetEstReadyDate(DateOnly? date) => EstReadyDate = date;

    /// <summary>Every status change goes here - the history handler writes the row (G-6).</summary>
    public void ChangeStatus(ProductionLineStatus to, string? note, bool bySystem)
    {
        if (Status == to)
        {
            return;
        }

        ProductionLineStatus from = Status;
        Status = to;
        AddDomainEvent(new ProductionLineStatusChanged(Id, from, to, note, bySystem));
    }

    public void RunConfirmed(int servings, DateTime runAtUtc)
    {
        ProducedServings += servings;
        RunCount++;
        FirstRunAtUtc ??= runAtUtc;
        LastRunAtUtc = runAtUtc;
    }

    /// <summary>PR-8: a deleted run takes its servings back.</summary>
    public void RunRemoved(int servings, int remainingRuns, DateTime? firstRunAtUtc, DateTime? lastRunAtUtc)
    {
        ProducedServings = Math.Max(0, ProducedServings - servings);
        RunCount = remainingRuns;
        FirstRunAtUtc = firstRunAtUtc;
        LastRunAtUtc = lastRunAtUtc;
    }

    public Result CloseShort(string reason, DateTime nowUtc)
    {
        if (!IsOpen)
        {
            return LineErrors.NotOpen;
        }

        if (DomainErrors.Blank(reason))
        {
            return LineErrors.CloseReasonRequired;
        }

        ClosedReason = reason.Trim();
        ClosedAtUtc = nowUtc;
        ChangeStatus(ProductionLineStatus.ClosedShort, ClosedReason, bySystem: false);
        return Result.Success();
    }

    public void MarkProduced(DateTime nowUtc, bool bySystem)
    {
        ClosedAtUtc = nowUtc;
        ChangeStatus(ProductionLineStatus.Produced, null, bySystem);
    }

    public Result Cancel(string? reason, DateTime nowUtc)
    {
        if (!IsOpen)
        {
            return LineErrors.NotOpen;
        }

        if (RunCount > 0)
        {
            return LineErrors.HasRuns;
        }

        if (Status == ProductionLineStatus.InProduction)
        {
            return LineErrors.InProduction;
        }

        ClosedReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        ClosedAtUtc = nowUtc;
        ChangeStatus(ProductionLineStatus.Cancelled, ClosedReason, bySystem: false);
        return Result.Success();
    }

    /// <summary>A run delete reopens a closed line that no longer reaches its plan.</summary>
    public void Reopen(ProductionLineStatus to)
    {
        ClosedAtUtc = null;
        ClosedReason = null;
        ChangeStatus(to, "أُعيد فتحه", bySystem: true);
    }
}

/// <summary>KV2 (BRD G-6): insert-only line status history.</summary>
internal sealed class ProductionLineStatusHistory
{
    private ProductionLineStatusHistory()
    {
    }

    public Guid Id { get; private set; }
    public Guid LineId { get; private set; }
    public ProductionLineStatus? FromStatus { get; private set; }
    public ProductionLineStatus ToStatus { get; private set; }
    public string? Note { get; private set; }
    public Guid? EmployeeId { get; private set; }
    public DateTime AtUtc { get; private set; }

    public static ProductionLineStatusHistory Record(Guid lineId, ProductionLineStatus? from, ProductionLineStatus to, string? note, Guid? employeeId, DateTime atUtc) =>
        new() { Id = Guid.CreateVersion7(), LineId = lineId, FromStatus = from, ToStatus = to, Note = note, EmployeeId = employeeId, AtUtc = atUtc };
}

/// <summary>KV2 (BRD PQ-10): the line's ingredients, copied from the recipe version (stock units): the planned total and per
/// serving. Approved extras add rows with <see cref="IsExtra"/>.</summary>
internal sealed class ProductionLineIngredient : Entity
{
    private ProductionLineIngredient()
    {
    }

    public Guid LineId { get; private set; }
    public Guid ItemId { get; private set; }
    public decimal PlannedPerServing { get; private set; }
    public decimal PlannedTotal { get; private set; }
    public bool IsExtra { get; private set; }
    public Guid? ExtraId { get; private set; }
    public bool ChargeToOverhead { get; private set; }

    public static Result<ProductionLineIngredient> Create(Guid lineId, Guid itemId, decimal plannedTotal, int servings, bool isExtra, Guid? extraId, bool chargeToOverhead)
    {
        if (lineId == Guid.Empty || itemId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (plannedTotal <= 0 || servings <= 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        return new ProductionLineIngredient
        {
            LineId = lineId,
            ItemId = itemId,
            PlannedTotal = decimal.Round(plannedTotal, 3),
            PlannedPerServing = decimal.Round(plannedTotal / servings, 6),
            IsExtra = isExtra,
            ExtraId = extraId,
            ChargeToOverhead = chargeToOverhead,
        };
    }

    public void Rescale(decimal plannedTotal, int servings)
    {
        PlannedTotal = decimal.Round(plannedTotal, 3);
        PlannedPerServing = decimal.Round(plannedTotal / servings, 6);
    }
}
