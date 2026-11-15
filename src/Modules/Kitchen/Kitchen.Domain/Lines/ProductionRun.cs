using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Seasons;
using SharedKernel;

namespace Kitchen.Domain.Lines;

/// <summary>
/// KV2 (BRD PR-1…8): one confirmed production run of a line, <c>KRN_</c>. Confirming posts the consumption (V3 SI) and the
/// waste (V3 SA) in the kitchen transaction (ADR-KV2-1) and creates one meal batch (MB-1). Cost = Σ consumed × the V3 rate
/// (PR-7); waste cost separately.
/// </summary>
internal sealed class ProductionRun : Entity, IAuditable, IKitchenScoped
{
    private ProductionRun()
    {
    }

    public string Number { get; private set; } = null!;
    public Guid LineId { get; private set; }
    public Guid KitchenId { get; private set; }
    public Guid SeasonId { get; private set; }
    public DateOnly RunDate { get; private set; }
    public DateTime StartAtUtc { get; private set; }
    public DateTime EndAtUtc { get; private set; }
    public int Servings { get; private set; }
    public decimal Cost { get; private set; }
    public decimal WasteCost { get; private set; }
    public Guid? EmployeeId { get; private set; }
    public ProductionRunStatus Status { get; private set; }
    public Guid? SiDocumentId { get; private set; }
    public string? SiDocumentNumber { get; private set; }
    public Guid? SaDocumentId { get; private set; }
    public string? SaDocumentNumber { get; private set; }
    public Guid? BatchId { get; private set; }
    public string? Notes { get; private set; }

    public static Result<ProductionRun> Create(
        string number, ProductionLine line, DateOnly runDate, DateTime startAtUtc, DateTime endAtUtc, int servings, Guid? employeeId, string? notes)
    {
        if (DomainErrors.Blank(number))
        {
            return DomainErrors.NumberRequired;
        }

        if (servings <= 0)
        {
            return RunErrors.ServingsRequired;
        }

        if (endAtUtc <= startAtUtc)
        {
            return RunErrors.TimesInvalid;
        }

        return new ProductionRun
        {
            Number = number,
            LineId = line.Id,
            KitchenId = line.KitchenId,
            SeasonId = line.SeasonId,
            RunDate = runDate,
            StartAtUtc = startAtUtc,
            EndAtUtc = endAtUtc,
            Servings = servings,
            EmployeeId = employeeId,
            Status = ProductionRunStatus.Confirmed,
            Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim(),
        };
    }

    public void SetPosting(Guid? siId, string? siNumber, Guid? saId, string? saNumber, decimal cost, decimal wasteCost)
    {
        SiDocumentId = siId;
        SiDocumentNumber = siNumber;
        SaDocumentId = saId;
        SaDocumentNumber = saNumber;
        Cost = decimal.Round(cost, 2);
        WasteCost = decimal.Round(wasteCost, 2);
    }

    public void SetBatch(Guid batchId) => BatchId = batchId;

    public decimal Hours => (decimal)(EndAtUtc - StartAtUtc).TotalHours;
}

/// <summary>KV2 (BRD PR-1/PR-5): one ingredient of a run: planned (for these servings), consumed, wasted, the V3 rate, the
/// variance reason, and how much came from shared store stock (SU-6).</summary>
internal sealed class ProductionRunLine : Entity
{
    private ProductionRunLine()
    {
    }

    public Guid RunId { get; private set; }
    public Guid ItemId { get; private set; }
    public decimal Planned { get; private set; }
    public decimal Consumed { get; private set; }
    public decimal Wasted { get; private set; }
    public decimal Rate { get; private set; }
    public decimal FromShared { get; private set; }
    public string? VarianceReason { get; private set; }

    public static Result<ProductionRunLine> Create(Guid runId, Guid itemId, decimal planned, decimal consumed, decimal wasted, string? varianceReason)
    {
        if (runId == Guid.Empty || itemId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (consumed < 0 || wasted < 0 || planned < 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        return new ProductionRunLine
        {
            RunId = runId,
            ItemId = itemId,
            Planned = planned,
            Consumed = consumed,
            Wasted = wasted,
            VarianceReason = string.IsNullOrWhiteSpace(varianceReason) ? null : varianceReason.Trim(),
        };
    }

    public void SetRate(decimal rate) => Rate = rate;

    public void SetFromShared(decimal qty) => FromShared = qty;
}

/// <summary>
/// KV2 (BRD §12.3, R3): one movement of a line's materials: Received (a transfer or purchase receipt referencing the line),
/// FromShared (a run took shared store stock), Returned (KM-2a), Consumed, Wasted (run waste or a referencing write-off),
/// Released (KM-5 retain → shared). Retained = Received + FromShared − Returned − Consumed − Wasted − Released.
/// </summary>
internal sealed class LineMaterialMovement : Entity
{
    private LineMaterialMovement()
    {
    }

    public Guid LineId { get; private set; }
    public Guid KitchenId { get; private set; }
    public Guid ItemId { get; private set; }
    public LineMaterialKind Kind { get; private set; }
    public decimal Qty { get; private set; }
    public decimal Value { get; private set; }
    public Guid? InvDocumentId { get; private set; }
    public string? InvDocumentNumber { get; private set; }
    public Guid? SourceId { get; private set; }
    public string? SourceType { get; private set; }
    public DateTime AtUtc { get; private set; }

    public static Result<LineMaterialMovement> Create(
        Guid lineId, Guid kitchenId, Guid itemId, LineMaterialKind kind, decimal qty, decimal value, Guid? invDocumentId, string? invDocumentNumber,
        string? sourceType, Guid? sourceId, DateTime atUtc)
    {
        if (lineId == Guid.Empty || itemId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (qty <= 0 || !Enum.IsDefined(kind))
        {
            return DomainErrors.ValueOutOfRange;
        }

        return new LineMaterialMovement
        {
            LineId = lineId,
            KitchenId = kitchenId,
            ItemId = itemId,
            Kind = kind,
            Qty = decimal.Round(qty, 3),
            Value = decimal.Round(value, 2),
            InvDocumentId = invDocumentId,
            InvDocumentNumber = invDocumentNumber,
            SourceType = sourceType,
            SourceId = sourceId,
            AtUtc = atUtc,
        };
    }

    /// <summary>+1 for what adds to the line's retained stock, −1 for what removes it.</summary>
    public static int SignOf(LineMaterialKind kind) => kind is LineMaterialKind.Received or LineMaterialKind.FromShared ? 1 : -1;
}

/// <summary>KV2 (BRD P9, §9.1): the frozen line card, written when the line closes.</summary>
internal sealed class LineSnapshot
{
    private LineSnapshot()
    {
    }

    public Guid Id { get; private set; }
    public Guid LineId { get; private set; }
    public string Json { get; private set; } = null!;
    public DateTime FrozenAtUtc { get; private set; }

    public static LineSnapshot Freeze(Guid lineId, string json, DateTime atUtc) =>
        new() { Id = Guid.CreateVersion7(), LineId = lineId, Json = json, FrozenAtUtc = atUtc };
}
