using BuildingBlocks.Messaging;

namespace Finance.Contracts.Families;

/// <summary><c>GET /api/finance/reports/family-received</c> «ما صُرف للأسر»: what each family received (posted documents, not reversed,
/// without loans) in the period, by payer. <see cref="FamilyId"/> narrows to one family. The total of a family =
/// <c>FamilyPayments.Received</c> of its page for the same period and caller.</summary>
public sealed record GetFamilyReceivedReportQuery(DateOnly? From, DateOnly? To, Guid? FamilyId) : IQuery<FamilyReceivedReport>;

public sealed record FamilyReceivedReport(DateOnly From, DateOnly To, Guid? FamilyId, IReadOnlyList<FamilyReceivedLine> Lines, decimal Total);

/// <summary>One family × payer. <see cref="PayerType"/> is Program or Association. The money of a program is all its sponsors', so a
/// program pays, never one of them; <see cref="SponsorshipNumber"/> is then its pocket's code.</summary>
public sealed record FamilyReceivedLine(
    Guid FamilyId, string FamilyNumber, string FamilyNameAr, string? SponsorshipNumber, string PayerType, string PayerNameAr, decimal Amount);
