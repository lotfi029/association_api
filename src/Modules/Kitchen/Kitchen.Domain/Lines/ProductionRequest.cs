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

    public string Number { get; private set; } = null!;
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
        string number, Guid kitchenId, Guid seasonId, Guid? sponsorSupplierId, DateOnly requestedOn, DateOnly? from, DateOnly? to,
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
        Result set = r.Update(sponsorSupplierId, requestedOn, from, to, responsibleEmployeeId, notes);
        return set.IsFailure ? set.Error : r;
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
