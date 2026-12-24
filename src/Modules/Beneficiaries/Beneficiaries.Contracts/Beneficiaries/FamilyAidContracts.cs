using Beneficiaries.Contracts.Needs;
using BuildingBlocks.Messaging;

namespace Beneficiaries.Contracts;

/// <summary>The kinds of <see cref="FamilyAidItem"/>.</summary>
public static class FamilyAidKinds
{
    public const string Need = "Need";
    public const string Sponsorship = "Sponsorship";
    public const string Distribution = "Distribution";
    public const string Lending = "Lending";
}

/// <summary>
/// One row of the family file's «المساعدات»: a need, a sponsorship payment, a stock issue or a lent device.
/// <see cref="Id"/> is the need, the disbursement line, the document or the lending line; <see cref="OpenId"/> the record it opens.
/// <see cref="State"/> by kind: the need's status; <c>Pending</c> | <c>Delivered</c> | <c>NotReceived</c>; <c>Submitted</c> |
/// <c>Cancelled</c> | <c>Returned</c>; <c>Open</c> | <c>Overdue</c> | <c>Closed</c> (then <see cref="OutcomeAr"/> says how).
/// <see cref="Need"/> is the whole need, for its live state. <see cref="DueDate"/> is the period a sponsorship payment is for.
/// <see cref="WarehouseId"/> is a stock issue's or a lending's, whose page opens only inside the reader's scope. No amount of any kind but the
/// need's own.
/// </summary>
public sealed record FamilyAidItem(
    string Kind, Guid Id, Guid OpenId, string Number, string TitleAr, DateOnly On, string State, string? OutcomeAr = null,
    DateOnly? DueDate = null, Guid? WarehouseId = null, NeedDto? Need = null);

/// <summary><c>GET /api/families/{id}/aid</c>: everything given to the family (and to a family merged into it), newest first.</summary>
public sealed record GetFamilyAidQuery(Guid FamilyId, int? Page = null, int? PageSize = null) : IQuery<IReadOnlyList<FamilyAidItem>>;
