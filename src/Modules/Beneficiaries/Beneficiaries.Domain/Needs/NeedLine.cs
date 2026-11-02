using Beneficiaries.Domain.Errors;
using SharedKernel;

namespace Beneficiaries.Domain.Needs;

/// <summary>FC A2/A3 (schema v5 §4, H3): one item of a need, under a SELECTABLE node of the need's root. <see cref="TotalCost"/>
/// = quantity × unit cost, stored (<c>CK_NeedLines_Total</c>). The line carries the status (with its date and note); the
/// need's status is derived.</summary>
internal sealed class NeedLine : Entity, IAuditable
{
    public const int DescriptionMax = 300;
    public const int UnitMax = 30;
    public const int ProviderMax = 150;
    public const int StatusNoteMax = 300;
    public const int NotesMax = 1000;

    private NeedLine()
    {
    }

    public Guid NeedId { get; private set; }
    public Guid CategoryId { get; private set; }
    public string? Description { get; private set; }
    public decimal Quantity { get; private set; } = 1;
    public string? Unit { get; private set; }
    public decimal UnitCost { get; private set; }
    public decimal TotalCost { get; private set; }
    public NeedFrequency Frequency { get; private set; } = NeedFrequency.OneTime;
    public DateOnly? StartDate { get; private set; }
    public DateOnly? NeededBy { get; private set; }
    public string? ProviderOrPlace { get; private set; }
    public NeedPriority Priority { get; private set; } = NeedPriority.Normal;
    public NeedLineStatus Status { get; private set; } = NeedLineStatus.Open;
    public DateOnly StatusDate { get; private set; }
    public string? StatusNote { get; private set; }
    public string? Notes { get; private set; }

    public bool IsOpen => Status is NeedLineStatus.Open or NeedLineStatus.Waiting or NeedLineStatus.InProgress;

    public static NeedLine Create(Guid needId, Guid categoryId, DateOnly today) =>
        new() { NeedId = needId, CategoryId = categoryId, StatusDate = today };

    public Result Update(
        Guid categoryId, string? description, decimal quantity, string? unit, decimal unitCost, NeedFrequency frequency,
        DateOnly? startDate, DateOnly? neededBy, string? providerOrPlace, NeedPriority priority, string? notes)
    {
        if (quantity <= 0)
        {
            return DomainErrors.LineQuantityInvalid;
        }

        if (unitCost < 0)
        {
            return DomainErrors.LineUnitCostNegative;
        }

        CategoryId = categoryId;
        Description = Clean(description);
        Quantity = quantity;
        Unit = Clean(unit);
        UnitCost = unitCost;
        TotalCost = Math.Round(quantity * unitCost, 2, MidpointRounding.AwayFromZero);
        Frequency = frequency;
        StartDate = startDate;
        NeededBy = neededBy;
        ProviderOrPlace = Clean(providerOrPlace);
        Priority = priority;
        Notes = Clean(notes);
        Touch();
        return Result.Success();
    }

    /// <summary>ERD rule 10: a Fulfilled or Cancelled line keeps everything but its notes.</summary>
    public void SetNotes(string? notes)
    {
        Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        Touch();
    }

    public void ChangeStatus(NeedLineStatus status, DateOnly date, string? note)
    {
        Status = status;
        StatusDate = date;
        StatusNote = Clean(note);
        Touch();
    }

    /// <summary>A3: the line moves with its need when the person moves family (no field changes; recorded in the audit).</summary>
    public void MoveToNeed(Guid needId)
    {
        NeedId = needId;
        Touch();
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
