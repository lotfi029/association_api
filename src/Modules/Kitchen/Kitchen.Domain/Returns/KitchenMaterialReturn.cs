using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Seasons;
using SharedKernel;

namespace Kitchen.Domain.Returns;

/// <summary>D-KIT-17/18 (owner amendment): returns to Inventory, built in v1. Draft, then Confirm
/// (writes the ledger and enqueues <c>MaterialsReturnedFromKitchen</c> in the same save, K6b) or
/// Cancel (Draft only).</summary>
internal sealed class KitchenMaterialReturn : Entity, IAuditable, ISeasonStamped
{
    private KitchenMaterialReturn()
    {
    }

    private KitchenMaterialReturn(string number, Guid kitchenId)
    {
        Number = number;
        KitchenId = kitchenId;
        Status = DocumentStatus.Draft;
    }

    public string Number { get; private set; } = null!;
    public Guid KitchenId { get; private set; }

    /// <summary>SE-A1 (N3): the kitchen's Active season when this was created (stamped by
    /// <c>KitchenDbContext</c>); null only for rows the backfill could not place.</summary>
    public Guid? SeasonId { get; private set; }

    public void StampSeason(Guid seasonId) => SeasonId = seasonId;
    public DocumentStatus Status { get; private set; }

    public static Result<KitchenMaterialReturn> Create(string number, Guid kitchenId)
    {
        if (DomainErrors.Blank(number))
        {
            return DomainErrors.NumberRequired;
        }

        if (kitchenId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        return new KitchenMaterialReturn(number, kitchenId);
    }

    public void Confirm() => Status = DocumentStatus.Confirmed;

    /// <summary>Draft only - the handler checks the status before calling.</summary>
    public void Cancel() => Status = DocumentStatus.Cancelled;

    public void MarkLinesChanged() => Touch();
}
