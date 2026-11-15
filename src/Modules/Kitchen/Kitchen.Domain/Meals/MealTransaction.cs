using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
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

    /// <summary>KV2 (plan §C.2): the line the batch was produced for (sponsor and line reports).</summary>
    public Guid? ProductionLineId { get; private set; }

    public void SetLine(Guid? lineId) => ProductionLineId = lineId;

    public static Result<MealTransaction> Record(
        Guid mealBatchId, decimal quantity, MealTransactionType transactionType, DateTime transactionDate,
        string sourceDocumentType, Guid sourceDocumentId, Guid? employeeId)
    {
        if (mealBatchId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (quantity == 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        if (employeeId is null && transactionType != MealTransactionType.Wasted)
        {
            return DomainErrors.ValueRequired;
        }

        if (DomainErrors.Blank(sourceDocumentType))
        {
            return DomainErrors.ValueRequired;
        }

        if (sourceDocumentId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        return new MealTransaction(mealBatchId, quantity, transactionType, transactionDate, sourceDocumentType, sourceDocumentId, employeeId);
    }
}
