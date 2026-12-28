using Kitchen.Domain.Errors;
using SharedKernel;

namespace Kitchen.Domain.Lines;

/// <summary>
/// KOC / PNK (owner, 2026-12-04): «تكلفة أخرى» of a production line - labour, gas, transport... a name, a unit amount and a quantity.
/// It adds to the line's meal cost and is paid from the fund that serves the kitchen: <see cref="ExpenseId"/> is the id of the Draft expense Finance records for it (pre-assigned here, so a replayed event
/// finds it). Removing one is a soft remove (BR-007).
/// </summary>
internal sealed class LineOtherCost : Entity, IAuditable
{
    public const int NameMaxLength = 120;
    public const int NoteMaxLength = 500;
    public const decimal MaxAmount = 10_000_000m;

    private LineOtherCost()
    {
    }

    public Guid LineId { get; private set; }
    public string NameAr { get; private set; } = string.Empty;
    public decimal UnitAmount { get; private set; }
    public decimal Quantity { get; private set; }
    public decimal Total { get; private set; }
    public string? Note { get; private set; }
    public Guid ExpenseId { get; private set; }
    public Guid? ByEmployeeId { get; private set; }
    public DateTime AtUtc { get; private set; }
    public Guid? RemovedByEmployeeId { get; private set; }
    public DateTime? RemovedAtUtc { get; private set; }

    public static Result<LineOtherCost> Create(
        Guid lineId, string nameAr, decimal unitAmount, decimal quantity, string? note, Guid? by, DateTime atUtc)
    {
        if (lineId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        LineOtherCost c = new() { LineId = lineId, ExpenseId = Guid.CreateVersion7() };
        Result set = c.Set(nameAr, unitAmount, quantity, note, by, atUtc);
        return set.IsFailure ? set.Error : c;
    }

    public Result Set(string nameAr, decimal unitAmount, decimal quantity, string? note, Guid? by, DateTime atUtc)
    {
        if (DomainErrors.Blank(nameAr))
        {
            return DomainErrors.NameRequired;
        }

        decimal total = Math.Round(Math.Round(unitAmount, 2) * Math.Round(quantity, 3), 2);
        if (nameAr.Trim().Length > NameMaxLength || note is { Length: > NoteMaxLength }
            || unitAmount <= 0 || unitAmount > MaxAmount || quantity <= 0 || quantity > 1_000_000m || total <= 0 || total > MaxAmount)
        {
            return DomainErrors.ValueOutOfRange;
        }

        NameAr = nameAr.Trim();
        UnitAmount = Math.Round(unitAmount, 2);
        Quantity = Math.Round(quantity, 3);
        Total = total;
        Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        ByEmployeeId = by;
        AtUtc = atUtc;
        return Result.Success();
    }

    /// <summary>The expense was rejected, cancelled or reversed: the cost is sent to the fund again as a new expense.</summary>
    public void NewExpense() => ExpenseId = Guid.CreateVersion7();

    public void Remove(Guid? by, DateTime atUtc)
    {
        RemovedByEmployeeId = by;
        RemovedAtUtc = atUtc;
        SetActive(false);
    }
}
