using Kitchen.Domain.Errors;
using Kitchen.Domain.Seasons;
using SharedKernel;

namespace Kitchen.Domain.Lines;

/// <summary>KV2 (BRD PQ-1): <c>KPQ_</c>, kitchen and season both mandatory (P7), the requested date, an optional
/// production period, an optional sponsor (the default for its lines, D2), the responsible employee. Its status is derived
/// from its lines (PQ-5), never stored.</summary>
internal sealed class ProductionRequest : Entity, IAuditable, IKitchenScoped
{
    private ProductionRequest()
    {
    }

    public const int NameMaxLength = 120;

    public string Number { get; private set; } = null!;

    /// <summary>The request's human name (owner, 2026-12-02), shown before its number everywhere.</summary>
    public string NameAr { get; private set; } = null!;
    public Guid KitchenId { get; private set; }
    public Guid SeasonId { get; private set; }
    public Guid? SponsorSupplierId { get; private set; }
    public DateOnly RequestedOn { get; private set; }
    public DateOnly? PeriodFrom { get; private set; }
    public DateOnly? PeriodTo { get; private set; }
    public Guid? ResponsibleEmployeeId { get; private set; }
    public string? Notes { get; private set; }
    public Guid? CreatedByEmployeeId { get; private set; }

    public static Result<ProductionRequest> Create(
        string number, string nameAr, Guid kitchenId, Guid seasonId, Guid? sponsorSupplierId, DateOnly requestedOn, DateOnly? from, DateOnly? to,
        Guid? responsibleEmployeeId, string? notes, Guid? createdBy)
    {
        if (DomainErrors.Blank(number))
        {
            return DomainErrors.NumberRequired;
        }

        if (kitchenId == Guid.Empty || seasonId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        ProductionRequest r = new() { Number = number, KitchenId = kitchenId, SeasonId = seasonId, CreatedByEmployeeId = createdBy };
        Result named = r.Rename(nameAr);
        if (named.IsFailure)
        {
            return named.Error;
        }

        Result set = r.Update(sponsorSupplierId, requestedOn, from, to, responsibleEmployeeId, notes);
        return set.IsFailure ? set.Error : r;
    }

    public Result Rename(string? nameAr)
    {
        if (DomainErrors.Blank(nameAr))
        {
            return DomainErrors.NameRequired;
        }

        string name = nameAr.Trim();
        if (name.Length > NameMaxLength)
        {
            return DomainErrors.ValueOutOfRange;
        }

        NameAr = name;
        return Result.Success();
    }

    public Result Update(Guid? sponsorSupplierId, DateOnly requestedOn, DateOnly? from, DateOnly? to, Guid? responsibleEmployeeId, string? notes)
    {
        if (from is { } f && to is { } t && t < f)
        {
            return ProductionRequestErrors.PeriodInvalid;
        }

        SponsorSupplierId = sponsorSupplierId;
        RequestedOn = requestedOn;
        PeriodFrom = from;
        PeriodTo = to;
        ResponsibleEmployeeId = responsibleEmployeeId;
        Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        return Result.Success();
    }
}

/// <summary>KD-5 (owner, 2026-12-01): the kitchen's own price for one item of one production request - costing only (the
/// materials table, the request's estimated and frozen cost sheet); it never changes a V3 rate, a stock value or a PO estimate.
/// One per (request, item). Removing one is a recorded BR-007 configuration exception (the audit log keeps it).</summary>
internal sealed class ProductionRequestPriceOverride : Entity, IAuditable
{
    public const int NoteMaxLength = 500;

    private ProductionRequestPriceOverride()
    {
    }

    public Guid RequestId { get; private set; }
    public Guid ItemId { get; private set; }
    public decimal Price { get; private set; }
    public string? Note { get; private set; }
    public Guid? ByEmployeeId { get; private set; }
    public DateTime AtUtc { get; private set; }

    public static Result<ProductionRequestPriceOverride> Create(Guid requestId, Guid itemId, decimal price, string? note, Guid? by, DateTime atUtc)
    {
        if (requestId == Guid.Empty || itemId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        ProductionRequestPriceOverride o = new() { RequestId = requestId, ItemId = itemId };
        Result set = o.Set(price, note, by, atUtc);
        return set.IsFailure ? set.Error : o;
    }

    public Result Set(decimal price, string? note, Guid? by, DateTime atUtc)
    {
        if (price <= 0 || price > 10_000_000m)
        {
            return DomainErrors.ValueOutOfRange;
        }

        if (note is { Length: > NoteMaxLength })
        {
            return DomainErrors.ValueOutOfRange;
        }

        Price = Math.Round(price, 6);
        Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        ByEmployeeId = by;
        AtUtc = atUtc;
        return Result.Success();
    }
}

/// <summary>KD-5: the cost sheet of a production request, frozen once every line is closed (Produced, ClosedShort or
/// Cancelled). The JSON is the whole sheet with its money - redacted on read, never stored redacted.</summary>
internal sealed class ProductionRequestCostSheet
{
    private ProductionRequestCostSheet()
    {
    }

    public Guid Id { get; private set; }
    public Guid RequestId { get; private set; }
    public string Json { get; private set; } = null!;
    public DateTime FrozenAtUtc { get; private set; }

    public static ProductionRequestCostSheet Freeze(Guid requestId, string json, DateTime atUtc) =>
        new() { Id = Guid.CreateVersion7(), RequestId = requestId, Json = json, FrozenAtUtc = atUtc };
}
