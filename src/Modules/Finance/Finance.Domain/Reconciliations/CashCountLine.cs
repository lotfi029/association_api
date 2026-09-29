namespace Finance.Domain.Reconciliations;

/// <summary>Plan §1, table 12. One denomination of a cash count: <see cref="Denomination"/> × <see cref="Count"/>. The
/// lines of a Draft cash count are replaced as a set (a Draft line is not a business fact yet - the same BR-007 exception
/// as a Draft receipt line).</summary>
internal sealed class CashCountLine
{
    private CashCountLine()
    {
    }

    public Guid Id { get; private set; }
    public Guid ReconciliationId { get; private set; }
    public decimal Denomination { get; private set; }
    public int Count { get; private set; }

    public decimal Total => Denomination * Count;

    public static CashCountLine Create(Guid reconciliationId, decimal denomination, int count)
    {
        if (denomination <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(denomination), "A denomination is positive.");
        }

        if (count < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(count), "A count is zero or more.");
        }

        return new CashCountLine { Id = Guid.CreateVersion7(), ReconciliationId = reconciliationId, Denomination = denomination, Count = count };
    }
}
