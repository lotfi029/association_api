using Kitchen.Domain.Enums;
using Kitchen.Domain.Seasons;
using SharedKernel;

namespace Kitchen.Domain.Meals;

/// <summary>Plan §1. Confirmed as soon as it is created - no Draft state. <see cref="EmployeeId"/>
/// is nullable (D-KIT-16/R2, owner review): manual waste always carries a real employee; the
/// automatic <c>MealExpiryWriteOffJob</c> (K8) writes rows with a null employee id (system-
/// authored), matching <c>MealTransaction.EmployeeId</c>'s own asymmetry and the same K1 CHECK
/// shape (<c>EmployeeId IS NOT NULL OR Reason = Expired</c> is NOT the constraint here - the job
/// only ever uses reason Expired, but a human may also record Expired manually with a real
/// employee id, so the CHECK instead lives on the job's own insert path, not as a blanket
/// reason-based rule on this table).</summary>
internal sealed class MealWaste : Entity, IAuditable, ISeasonStamped
{
    private MealWaste()
    {
    }

    private MealWaste(string number, Guid kitchenId, Guid mealBatchId, decimal quantity, MealWasteReason reason, string? notes, Guid? employeeId)
    {
        Number = number;
        KitchenId = kitchenId;
        MealBatchId = mealBatchId;
        Quantity = quantity;
        Reason = reason;
        Notes = notes;
        EmployeeId = employeeId;
    }

    public string Number { get; private set; } = null!;
    public Guid KitchenId { get; private set; }

    /// <summary>SE-A1 (N3): the kitchen's Active season when this was created (stamped by
    /// <c>KitchenDbContext</c>); null only for rows the backfill could not place.</summary>
    public Guid? SeasonId { get; private set; }

    public void StampSeason(Guid seasonId) => SeasonId = seasonId;
    public Guid MealBatchId { get; private set; }
    public decimal Quantity { get; private set; }
    public MealWasteReason Reason { get; private set; }
    public string? Notes { get; private set; }
    public Guid? EmployeeId { get; private set; }

    public static MealWaste Create(string number, Guid kitchenId, Guid mealBatchId, decimal quantity, MealWasteReason reason, string? notes, Guid? employeeId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(number);

        if (kitchenId == Guid.Empty)
        {
            throw new ArgumentException("Kitchen id is required.", nameof(kitchenId));
        }

        if (mealBatchId == Guid.Empty)
        {
            throw new ArgumentException("Meal batch id is required.", nameof(mealBatchId));
        }

        if (quantity <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(quantity), "Quantity must be positive.");
        }

        return new MealWaste(number, kitchenId, mealBatchId, quantity, reason, notes, employeeId);
    }
}
