using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using SharedKernel;

namespace Kitchen.Domain.Meals;

/// <summary>KV2 (BRD MB-7): <c>KMX_</c>, whole servings of one batch: Expired / Spoiled / Leftover / Other. The expiry job
/// writes system rows (no employee).</summary>
internal sealed class MealWaste : Entity, IAuditable
{
    private MealWaste()
    {
    }

    public string Number { get; private set; } = null!;
    public Guid MealBatchId { get; private set; }
    public Guid? ProductionLineId { get; private set; }
    public int Quantity { get; private set; }
    public MealWasteReason Reason { get; private set; }
    public string? Notes { get; private set; }
    public Guid? EmployeeId { get; private set; }
    public Guid? SourceDistributionId { get; private set; }

    public static Result<MealWaste> Create(
        string number, MealBatch batch, int quantity, MealWasteReason reason, string? notes, Guid? employeeId, Guid? sourceDistributionId = null)
    {
        if (DomainErrors.Blank(number))
        {
            return DomainErrors.NumberRequired;
        }

        if (quantity <= 0)
        {
            return MealWasteErrors.QuantityMustBeWhole;
        }

        if (!Enum.IsDefined(reason))
        {
            return DomainErrors.ValueInvalid;
        }

        return new MealWaste
        {
            Number = number,
            MealBatchId = batch.Id,
            ProductionLineId = batch.ProductionLineId,
            Quantity = quantity,
            Reason = reason,
            Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim(),
            EmployeeId = employeeId,
            SourceDistributionId = sourceDistributionId,
        };
    }
}
