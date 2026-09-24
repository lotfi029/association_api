using Kitchen.Domain.Enums;
using SharedKernel;

namespace Kitchen.Domain.Distributions;

/// <summary>Plan §1. <see cref="Mode"/> is copied from the header at create time (never set
/// independently) and forms half of the composite FK to <c>MealDistributions(Id, Mode)</c> - the
/// mechanism that enforces "every line's Mode matches its header's Mode" at the database layer,
/// alongside the CHECK constraints below. Beneficiaries mode requires <see cref="BeneficiaryId"/>
/// non-null; Bulk mode requires it null (K1's migration CHECK).</summary>
internal sealed class MealDistributionLine : Entity
{
    private MealDistributionLine()
    {
    }

    private MealDistributionLine(Guid distributionId, MealDistributionMode mode, Guid mealId, int qty, Guid? beneficiaryId)
    {
        DistributionId = distributionId;
        Mode = mode;
        MealId = mealId;
        Qty = qty;
        BeneficiaryId = beneficiaryId;
    }

    public Guid DistributionId { get; private set; }
    public MealDistributionMode Mode { get; private set; }
    public Guid MealId { get; private set; }
    public int Qty { get; private set; }
    public Guid? BeneficiaryId { get; private set; }

    public static MealDistributionLine Create(Guid distributionId, MealDistributionMode mode, Guid mealId, int qty, Guid? beneficiaryId)
    {
        if (distributionId == Guid.Empty)
        {
            throw new ArgumentException("Distribution id is required.", nameof(distributionId));
        }

        if (mealId == Guid.Empty)
        {
            throw new ArgumentException("Meal id is required.", nameof(mealId));
        }

        if (qty <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(qty), "Quantity must be positive.");
        }

        if (mode == MealDistributionMode.Beneficiaries && beneficiaryId is null)
        {
            throw new ArgumentException("Beneficiary id is required in Beneficiaries mode.", nameof(beneficiaryId));
        }

        if (mode == MealDistributionMode.Bulk && beneficiaryId is not null)
        {
            throw new ArgumentException("Beneficiary id must be null in Bulk mode.", nameof(beneficiaryId));
        }

        return new MealDistributionLine(distributionId, mode, mealId, qty, beneficiaryId);
    }
}
