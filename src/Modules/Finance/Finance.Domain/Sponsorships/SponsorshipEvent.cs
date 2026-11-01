namespace Finance.Domain.Sponsorships;

/// <summary>FAM-A4: which family event touched a sponsorship.</summary>
internal enum SponsorshipEventKind : byte
{
    MemberMoved = 1,
    FamilyMerged = 2,
}

/// <summary>FAM-A4: what the Finance handler did with one candidate sponsorship.</summary>
internal enum SponsorshipEventOutcome : byte
{
    Applied = 1,
    Skipped = 2,
}

/// <summary>
/// FAM-A4 (owner decision): the sponsorship's history of family changes - one row per (sponsorship, source family event),
/// written by the <c>FamilyMembersMoved</c> / <c>FamilyMerged</c> handlers, including a <see cref="SponsorshipEventOutcome.Skipped"/>
/// row when the sponsorship was not moved (finished, or already elsewhere - R3), so the reason is never lost. The unique
/// (SponsorshipId, SourceEventId) index makes a replayed event a no-op. Insert-only: the migration adds the triggers that
/// refuse UPDATE, DELETE and TRUNCATE (the <c>TransactionStatusHistory</c> shape).
/// </summary>
internal sealed class SponsorshipEvent
{
    public const int NoteMax = 300;

    private SponsorshipEvent()
    {
    }

    public Guid Id { get; private set; }
    public Guid SponsorshipId { get; private set; }

    /// <summary>The Beneficiaries <c>FamilyEvent</c> id carried by the integration event.</summary>
    public Guid SourceEventId { get; private set; }

    public SponsorshipEventKind Kind { get; private set; }
    public Guid FromBeneficiaryId { get; private set; }
    public Guid ToBeneficiaryId { get; private set; }
    public Guid? MemberId { get; private set; }
    public SponsorshipEventOutcome Outcome { get; private set; }
    public string? Note { get; private set; }
    public DateTime AtUtc { get; private set; }

    public static SponsorshipEvent Record(
        Guid sponsorshipId, Guid sourceEventId, SponsorshipEventKind kind, Guid fromBeneficiaryId, Guid toBeneficiaryId, Guid? memberId,
        SponsorshipEventOutcome outcome, string? note, DateTime atUtc) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            SponsorshipId = sponsorshipId,
            SourceEventId = sourceEventId,
            Kind = kind,
            FromBeneficiaryId = fromBeneficiaryId,
            ToBeneficiaryId = toBeneficiaryId,
            MemberId = memberId,
            Outcome = outcome,
            Note = note is { Length: > NoteMax } ? note[..NoteMax] : note,
            AtUtc = atUtc,
        };
}
