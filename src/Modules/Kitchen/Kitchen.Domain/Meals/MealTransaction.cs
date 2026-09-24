using Kitchen.Domain.Enums;
using SharedKernel;

namespace Kitchen.Domain.Meals;

/// <summary>
/// Mirrors <c>Kitchen.Domain.Stock.KitchenStockTransaction</c>'s own insert-only ledger shape, for
/// meal batches instead of raw materials. <see cref="EmployeeId"/> is nullable (K0 disagreement
/// 13/R2, owner review) - the sole exception in this module's ledgers, needed because
/// D-KIT-16's <c>MealExpiryWriteOffJob</c> (K8) writes a system-authored row with no acting
/// employee. K1's migration adds a CHECK: <c>EmployeeId IS NOT NULL OR Type = Wasted</c>, so only
/// a Wasted row may ever be system-authored - every Produced/Distributed row still requires a real
/// employee.
/// </summary>
internal sealed class MealTransaction : Entity
{
    private MealTransaction()
    {
    }

    private MealTransaction(
        Guid mealBatchId, decimal quantity, MealTransactionType transactionType, DateTime transactionDate,
        string sourceDocumentType, Guid sourceDocumentId, Guid? employeeId)
    {
        MealBatchId = mealBatchId;
        Quantity = quantity;
        TransactionType = transactionType;
        TransactionDate = transactionDate;
        SourceDocumentType = sourceDocumentType;
        SourceDocumentId = sourceDocumentId;
        EmployeeId = employeeId;
    }

    public Guid MealBatchId { get; private set; }

    /// <summary>Signed - positive for Produced, negative for Distributed/Wasted.</summary>
    public decimal Quantity { get; private set; }

    public MealTransactionType TransactionType { get; private set; }
    public DateTime TransactionDate { get; private set; }
    public string SourceDocumentType { get; private set; } = null!;
    public Guid SourceDocumentId { get; private set; }

    /// <summary>Null only for a system-authored <see cref="MealTransactionType.Wasted"/> row
    /// (the expiry write-off job, K8) - see this type's own doc comment.</summary>
    public Guid? EmployeeId { get; private set; }

    public static MealTransaction Record(
        Guid mealBatchId, decimal quantity, MealTransactionType transactionType, DateTime transactionDate,
        string sourceDocumentType, Guid sourceDocumentId, Guid? employeeId)
    {
        if (mealBatchId == Guid.Empty)
        {
            throw new ArgumentException("Meal batch id is required.", nameof(mealBatchId));
        }

        if (quantity == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(quantity), "A meal transaction cannot move zero quantity.");
        }

        if (employeeId is null && transactionType != MealTransactionType.Wasted)
        {
            throw new ArgumentException(
                "Only a Wasted transaction may be system-authored (null employee id).", nameof(employeeId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(sourceDocumentType);

        if (sourceDocumentId == Guid.Empty)
        {
            throw new ArgumentException("Source document id is required.", nameof(sourceDocumentId));
        }

        return new MealTransaction(mealBatchId, quantity, transactionType, transactionDate, sourceDocumentType, sourceDocumentId, employeeId);
    }
}
