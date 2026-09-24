using Beneficiaries.Domain.Enums;
using SharedKernel;

namespace Beneficiaries.Domain;

/// <summary>FR-NED-001. A requirement, never a stock movement - Inventory's own
/// <c>NeedDueEvaluator</c> (N5, stays in Inventory per D-SPL-10) reads a snapshot of this
/// alongside confirmed distributions to compute what is still owed.</summary>
internal sealed class BeneficiaryNeed : Entity, IAuditable
{
    private BeneficiaryNeed()
    {
    }

    private BeneficiaryNeed(
        Guid beneficiaryId, Guid productId, decimal requiredQuantity, NeedFrequency frequency,
        DateOnly startDate, DateOnly? endDate, string? notes)
    {
        BeneficiaryId = beneficiaryId;
        ProductId = productId;
        RequiredQuantity = requiredQuantity;
        Frequency = frequency;
        StartDate = startDate;
        EndDate = endDate;
        Status = NeedStatus.Active;
        Notes = notes;
    }

    public Guid BeneficiaryId { get; private set; }
    public Guid ProductId { get; private set; }
    public decimal RequiredQuantity { get; private set; }
    public NeedFrequency Frequency { get; private set; }
    public DateOnly StartDate { get; private set; }
    public DateOnly? EndDate { get; private set; }
    public NeedStatus Status { get; private set; }
    public string? Notes { get; private set; }
    public string? CancellationReason { get; private set; }

    public static BeneficiaryNeed Create(
        Guid beneficiaryId, Guid productId, decimal requiredQuantity, NeedFrequency frequency,
        DateOnly startDate, DateOnly? endDate, string? notes)
    {
        if (beneficiaryId == Guid.Empty)
        {
            throw new ArgumentException("Beneficiary id is required.", nameof(beneficiaryId));
        }

        if (productId == Guid.Empty)
        {
            throw new ArgumentException("Product id is required.", nameof(productId));
        }

        if (requiredQuantity <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(requiredQuantity), "Required quantity must be positive.");
        }

        return new BeneficiaryNeed(beneficiaryId, productId, requiredQuantity, frequency, startDate, endDate, notes);
    }

    public void Update(decimal requiredQuantity, DateOnly? endDate, string? notes)
    {
        if (requiredQuantity <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(requiredQuantity), "Required quantity must be positive.");
        }

        RequiredQuantity = requiredQuantity;
        EndDate = endDate;
        Notes = notes;
    }

    public void Pause() => Status = NeedStatus.Paused;

    public void Resume() => Status = NeedStatus.Active;

    public void Complete() => Status = NeedStatus.Completed;

    /// <summary>FR-NED-003: terminal, requires a reason.</summary>
    public void Cancel(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        Status = NeedStatus.Cancelled;
        CancellationReason = reason;
    }
}
