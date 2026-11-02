using BuildingBlocks.Persistence;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Meals;

namespace Kitchen.Infrastructure;

/// <summary>
/// K7. Mirrors <c>KitchenLedgerWriter</c>'s own shape - stages a <see cref="MealTransaction"/> row
/// without calling <c>SaveChangesAsync</c> itself, for meal batches instead of raw materials.
/// <para>
/// <b>AMS0002-exempt, per-method</b> - the same reasoning as <c>KitchenLedgerWriter</c>'s own
/// pragma: the caller already scope-checked the kitchen this transaction belongs to.
/// </para>
/// </summary>
internal static class MealLedgerWriter
{
#pragma warning disable AMS0002 // engine primitive - the caller already scope-checked this kitchen; see class doc comment
    public static MealTransaction Record(
        KitchenDbContext db, Guid mealBatchId, decimal signedQuantity, MealTransactionType transactionType,
        DateTime transactionDate, string sourceDocumentType, Guid sourceDocumentId, Guid? employeeId)
    {
        MealTransaction transaction = MealTransaction.Record(mealBatchId, signedQuantity, transactionType, transactionDate, sourceDocumentType, sourceDocumentId, employeeId).ValueOrThrow();
        db.MealTransactions.Add(transaction);
        return transaction;
    }
#pragma warning restore AMS0002
}
