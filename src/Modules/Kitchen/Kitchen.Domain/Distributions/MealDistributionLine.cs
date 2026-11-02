using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using SharedKernel;

namespace Kitchen.Domain.Distributions;

/// <summary>Plan §1. <see cref="Mode"/> is copied from the header at create time (never set
/// independently) and forms half of the composite FK to <c>MealDistributions(Id, Mode)</c> - the
/// mechanism that enforces "every line's Mode matches its header's Mode" at the database layer,
/// alongside the CHECK constraints below. Beneficiaries mode requires <see cref="FamilyId"/>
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
        FamilyId = beneficiaryId;
    }

    public Guid DistributionId { get; private set; }
    public MealDistributionMode Mode { get; private set; }
    public Guid MealId { get; private set; }
    public int Qty { get; private set; }
    public Guid? FamilyId { get; private set; }

    public static Result<MealDistributionLine> Create(Guid distributionId, MealDistributionMode mode, Guid mealId, int qty, Guid? beneficiaryId)
    {
        if (distributionId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (mealId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (qty <= 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        if (mode == MealDistributionMode.Beneficiaries && beneficiaryId is null)
        {
            return DomainErrors.IdRequired;
        }

        if (mode == MealDistributionMode.Bulk && beneficiaryId is not null)
        {
            return DomainErrors.IdRequired;
        }

        return new MealDistributionLine(distributionId, mode, mealId, qty, beneficiaryId);
    }
}
