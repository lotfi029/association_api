using SharedKernel;

namespace Beneficiaries.Domain.Needs;

/// <summary>FC A2/A3 (schema v5 §4, H2/H4): one need of a family or of one of its people, under a ROOT category. At most
/// one open need per (family, person, root) - <c>UX_Needs_OneOpenPerRoot</c>. Its status and stored costs are DERIVED
/// from its lines (<see cref="Recompute"/>), never set directly.</summary>
internal sealed class Need : Entity, IAuditable
{
    public const int NotesMax = 1000;

    private Need()
    {
    }

    public string NeedNumber { get; private set; } = null!;
    public Guid FamilyId { get; private set; }
    public Guid? BeneficiaryId { get; private set; }
    public Guid CategoryId { get; private set; }
    public NeedLineStatus Status { get; private set; } = NeedLineStatus.Open;
    public NeedPriority Priority { get; private set; } = NeedPriority.Normal;
    public DateOnly RequestedOn { get; private set; }
    public decimal OneTimeCost { get; private set; }
    public decimal MonthlyCost { get; private set; }
    public int LinesCount { get; private set; }
    public int OpenLinesCount { get; private set; }
    public string? Notes { get; private set; }

    public static Need Create(string needNumber, Guid familyId, Guid? beneficiaryId, Guid rootCategoryId, NeedPriority priority, DateOnly requestedOn) =>
        new()
        {
            NeedNumber = needNumber,
            FamilyId = familyId,
            BeneficiaryId = beneficiaryId,
            CategoryId = rootCategoryId,
            Priority = priority,
            RequestedOn = requestedOn,
        };

    public void Update(NeedPriority priority, string? notes)
    {
        Priority = priority;
        Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        Touch();
    }

    /// <summary>ERD rule 10: the need's status from its lines - any Open or InProgress line → Open; otherwise any Waiting →
    /// Waiting; all Cancelled (or none) → Cancelled; otherwise Fulfilled. Costs count the open lines (Open/Waiting/InProgress)
    /// only; a yearly line counts as a twelfth of its total per month (rule 11).</summary>
    public void Recompute(IReadOnlyCollection<NeedLine> lines)
    {
        LinesCount = lines.Count;
        List<NeedLine> open = [.. lines.Where(l => l.IsOpen)];
        OpenLinesCount = open.Count;
        OneTimeCost = open.Where(l => l.Frequency == NeedFrequency.OneTime).Sum(l => l.TotalCost);
        MonthlyCost = Math.Round(
            open.Where(l => l.Frequency == NeedFrequency.Monthly).Sum(l => l.TotalCost)
            + open.Where(l => l.Frequency == NeedFrequency.Yearly).Sum(l => l.TotalCost) / 12m, 2);
        Status = DeriveStatus(lines.Select(l => l.Status));
        Touch();
    }

    public static NeedLineStatus DeriveStatus(IEnumerable<NeedLineStatus> statuses)
    {
        var set = statuses.ToHashSet();
        return set.Contains(NeedLineStatus.Open) || set.Contains(NeedLineStatus.InProgress) ? NeedLineStatus.Open
            : set.Contains(NeedLineStatus.Waiting) ? NeedLineStatus.Waiting
            : set.Count == 0 || set.All(s => s == NeedLineStatus.Cancelled) ? NeedLineStatus.Cancelled
            : NeedLineStatus.Fulfilled;
    }

    public bool IsOpen => Status is NeedLineStatus.Open or NeedLineStatus.Waiting or NeedLineStatus.InProgress;

    /// <summary>A3 (lifecycle): a person moved to another family takes their needs with them.</summary>
    public void MoveToFamily(Guid familyId)
    {
        FamilyId = familyId;
        Touch();
    }
}
