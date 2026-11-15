using Inventory.Domain.Errors;
using SharedKernel;

namespace Inventory.Domain.Stock;

/// <summary>INV3 (ERD §5): what wrote a ledger row - a document type (1-5) or a lending step (6-9). Never renumbered.</summary>
internal enum VoucherType : byte
{
    OpeningBalance = 1,
    PurchaseReceipt = 2,
    StockIssue = 3,
    StockTransfer = 4,
    StockAdjustment = 5,
    LendingOut = 6,
    LendingReturn = 7,
    Retirement = 8,
    Found = 9,
}

/// <summary>
/// INV3 (ERD §5): the balance of one item in one warehouse, in the item's stock unit. One row per (item, warehouse);
/// <c>ActualQty &gt;= 0</c> is the CHECK backstop of D5. Written only by <c>StockPoster</c>, under a FOR UPDATE lock.
/// <see cref="ValuationRate"/> is the moving average; when the quantity reaches zero the value is zero and the last rate
/// is kept for the next incoming row (WORKFLOWS §10).
/// </summary>
internal sealed class StockBalance
{
    private StockBalance()
    {
    }

    public Guid ItemId { get; private set; }
    public Guid WarehouseId { get; private set; }
    public decimal ActualQty { get; private set; }
    public decimal ValuationRate { get; private set; }
    public decimal StockValue { get; private set; }
    public DateTime UpdatedAtUtc { get; private set; }

    public MovingAverage.State Current => new(ActualQty, StockValue, ValuationRate);

    public void Apply(MovingAverage.State state, DateTime nowUtc)
    {
        ActualQty = state.Qty;
        StockValue = state.Value;
        ValuationRate = state.Rate;
        UpdatedAtUtc = nowUtc;
    }
}

/// <summary>
/// INV3 (ERD §5): one stock movement - insert-only (an immutability trigger plus REVOKE UPDATE, DELETE). No IsActive, no
/// xmin. A cancelled document is never edited: its reversal rows point back with <see cref="ReversalOfId"/>.
/// </summary>
internal sealed class StockLedgerEntry
{
    private StockLedgerEntry()
    {
    }

    public Guid Id { get; private set; }
    public Guid ItemId { get; private set; }
    public Guid WarehouseId { get; private set; }
    public DateOnly PostingDate { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public VoucherType VoucherType { get; private set; }
    public Guid VoucherId { get; private set; }
    public string VoucherNo { get; private set; } = null!;
    public Guid? VoucherLineId { get; private set; }
    public decimal ActualQty { get; private set; }
    public decimal QtyAfter { get; private set; }
    public decimal IncomingRate { get; private set; }
    public decimal ValuationRate { get; private set; }
    public decimal StockValueDifference { get; private set; }
    public decimal StockValueAfter { get; private set; }
    public bool IsReversal { get; private set; }
    public Guid? ReversalOfId { get; private set; }
    public Guid? EmployeeId { get; private set; }

    public static StockLedgerEntry Create(
        Guid itemId, Guid warehouseId, DateOnly postingDate, DateTime createdAtUtc, VoucherType voucherType, Guid voucherId,
        string voucherNo, Guid? voucherLineId, decimal actualQty, MovingAverage.State after, decimal incomingRate,
        decimal valueDifference, Guid? reversalOfId, Guid? employeeId) => new()
        {
            Id = Guid.CreateVersion7(),
            ItemId = itemId,
            WarehouseId = warehouseId,
            PostingDate = postingDate,
            CreatedAtUtc = createdAtUtc,
            VoucherType = voucherType,
            VoucherId = voucherId,
            VoucherNo = voucherNo,
            VoucherLineId = voucherLineId,
            ActualQty = actualQty,
            QtyAfter = after.Qty,
            IncomingRate = incomingRate,
            ValuationRate = after.Rate,
            StockValueDifference = valueDifference,
            StockValueAfter = after.Value,
            IsReversal = reversalOfId is not null,
            ReversalOfId = reversalOfId,
            EmployeeId = employeeId,
        };
}

/// <summary>
/// INV3 (plan §5, D2), pure - no DbContext, no clock. Moving average per (item, warehouse), in the stock unit.
/// <list type="bullet">
/// <item>In at a rate r: value += round(q × r, 2); qty += q; rate = round(value ÷ qty, 6).</item>
/// <item>Out: value −= round(q × rate, 2) - at the current rate, or at a given one (a return at the original rate,
/// which then moves the average); the rate is unchanged at the current rate. Reaching zero: value = 0, the last rate is
/// kept for the next incoming row.</item>
/// </list>
/// Quantities are 3 decimals, rates 6, values 2. An outgoing move never takes more than the balance (D5).
/// </summary>
internal static class MovingAverage
{
    public const int QtyScale = 3;
    public const int RateScale = 6;
    public const int ValueScale = 2;

    public readonly record struct State(decimal Qty, decimal Value, decimal Rate);

    /// <summary>The new state and the value difference (≥ 0).</summary>
    public static (State After, decimal ValueDifference) In(State before, decimal qty, decimal rate)
    {
        decimal added = Round(qty * rate, ValueScale);
        decimal newQty = before.Qty + qty;
        decimal newValue = before.Value + added;
        decimal newRate = newQty == 0 ? before.Rate : Round(newValue / newQty, RateScale);
        return (new State(newQty, newValue, newRate), added);
    }

    /// <summary>The new state and the value difference (≤ 0); a failure when the balance holds less than
    /// <paramref name="qty"/>. <paramref name="atRate"/> null = the current rate.</summary>
    public static Result<(State After, decimal ValueDifference)> Out(State before, decimal qty, decimal? atRate = null)
    {
        if (qty > before.Qty)
        {
            return StockErrors.InsufficientPlain;
        }

        decimal newQty = before.Qty - qty;
        decimal removed = newQty == 0 ? before.Value : Math.Min(before.Value, Round(qty * (atRate ?? before.Rate), ValueScale));
        decimal newValue = newQty == 0 ? 0 : before.Value - removed;
        decimal newRate = newQty == 0 || atRate is null ? before.Rate : Round(newValue / newQty, RateScale);
        return (new State(newQty, newValue, newRate), -removed);
    }

    public static decimal Round(decimal value, int scale) => Math.Round(value, scale, MidpointRounding.AwayFromZero);
}
