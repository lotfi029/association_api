using SharedKernel;

namespace Beneficiaries.Domain.CaseData;

/// <summary>FC A2 (schema v5 §5): «بيانات السكن», one row per family; its id IS the family id (the column is
/// <c>FamilyId</c>).</summary>
internal sealed class FamilyHousing : Entity, IAuditable
{
    public const int NotesMax = 500;

    private FamilyHousing()
    {
    }

    private FamilyHousing(Guid familyId)
        : base(familyId)
    {
    }

    public DwellingType? DwellingType { get; private set; }
    public HousingTenure? Tenure { get; private set; }
    public short? FloorsCount { get; private set; }
    public short? RoomsCount { get; private set; }
    public BathroomKind? Bathroom { get; private set; }
    public RoofKind? Roof { get; private set; }
    public WallsKind? Walls { get; private set; }
    public FlooringKind? Flooring { get; private set; }
    public PaintKind? Paint { get; private set; }
    public HousingCondition? OverallCondition { get; private set; }
    public string? Notes { get; private set; }

    public static FamilyHousing For(Guid familyId) => new(familyId);

    public void Update(
        DwellingType? dwellingType, HousingTenure? tenure, short? floorsCount, short? roomsCount, BathroomKind? bathroom,
        RoofKind? roof, WallsKind? walls, FlooringKind? flooring, PaintKind? paint, HousingCondition? overallCondition, string? notes)
    {
        DwellingType = dwellingType;
        Tenure = tenure;
        FloorsCount = floorsCount;
        RoomsCount = roomsCount;
        Bathroom = bathroom;
        Roof = roof;
        Walls = walls;
        Flooring = flooring;
        Paint = paint;
        OverallCondition = overallCondition;
        Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        Touch();
    }
}

/// <summary>FC A2 (schema v5 §5): «رأي الباحث والمراجعة» - information only (it changes no status), one row per family.</summary>
internal sealed class FamilyResearch : Entity, IAuditable
{
    public const int NameMax = 150;
    public const int NotesMax = 2000;

    private FamilyResearch()
    {
    }

    private FamilyResearch(Guid familyId)
        : base(familyId)
    {
    }

    public string? ResearcherName { get; private set; }
    public DateOnly? ResearchDate { get; private set; }
    public ResearcherOpinion? ResearcherOpinion { get; private set; }
    public bool AidInKind { get; private set; }
    public bool AidCash { get; private set; }
    public string? ResearcherNotes { get; private set; }
    public string? ReviewerName { get; private set; }
    public DateOnly? ReviewDate { get; private set; }
    public string? ReviewerNotes { get; private set; }

    public static FamilyResearch For(Guid familyId) => new(familyId);

    public void Update(
        string? researcherName, DateOnly? researchDate, ResearcherOpinion? opinion, bool aidInKind, bool aidCash,
        string? researcherNotes, string? reviewerName, DateOnly? reviewDate, string? reviewerNotes)
    {
        ResearcherName = Clean(researcherName);
        ResearchDate = researchDate;
        ResearcherOpinion = opinion;
        AidInKind = aidInKind;
        AidCash = aidCash;
        ResearcherNotes = Clean(researcherNotes);
        ReviewerName = Clean(reviewerName);
        ReviewDate = reviewDate;
        ReviewerNotes = Clean(reviewerNotes);
        Touch();
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
