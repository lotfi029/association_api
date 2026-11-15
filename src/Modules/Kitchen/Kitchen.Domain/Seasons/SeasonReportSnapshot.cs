namespace Kitchen.Domain.Seasons;

/// <summary>
/// SE-A3 (F9): the R2 season report frozen at close - written once, in the close transaction, so later edits to
/// sponsors or prices never change a report already sent. <see cref="Section"/> is <c>Summary</c> (the whole
/// report) or <c>Sponsor</c> (one sponsor's block, <see cref="SupplierId"/> set; null for «بدون راعٍ»).
/// <see cref="PayloadJson"/> is the JSON the report endpoint would have returned live. Never updated, except the KV2 stale flag.
/// </summary>
internal sealed class SeasonReportSnapshot
{
    public const string SummarySection = "Summary";
    public const string SponsorSection = "Sponsor";

    private SeasonReportSnapshot()
    {
    }

    private SeasonReportSnapshot(Guid seasonId, string section, Guid? supplierId, string payloadJson, DateTime createdAtUtc)
    {
        Id = Guid.CreateVersion7();
        SeasonId = seasonId;
        Section = section;
        SupplierId = supplierId;
        PayloadJson = payloadJson;
        CreatedAtUtc = createdAtUtc;
    }

    public Guid Id { get; private set; }
    public Guid SeasonId { get; private set; }
    public string Section { get; private set; } = null!;
    public Guid? SupplierId { get; private set; }
    public string PayloadJson { get; private set; } = null!;
    public DateTime CreatedAtUtc { get; private set; }

    /// <summary>KV2 (BRD §19.3): a D8 delete inside a closed season marks the frozen snapshot stale; it is rebuilt on read.</summary>
    public bool IsStale { get; private set; }

    public void MarkStale() => IsStale = true;

    public static SeasonReportSnapshot Write(Guid seasonId, string section, Guid? supplierId, string payloadJson, DateTime createdAtUtc) =>
        new(seasonId, section, supplierId, payloadJson, createdAtUtc);
}
