namespace Beneficiaries.Contracts;

/// <summary>association_docs#297: a person was recorded as dead, or as having left the family, while holding lent devices (the family
/// history's «وفاة أو مغادرة فرد لديه عهدة»). <see cref="Died"/> is false for one who left.</summary>
public sealed record MemberDeparture(Guid MemberId, bool Died, DateTime AtUtc);

/// <summary>What Inventory finds the loans by. The family's history names the person, never the loan.</summary>
public interface IMemberDepartureReader
{
    /// <summary>Those recorded from <paramref name="sinceUtc"/> on, in the order they were. Org-wide: the caller gates what it shows.</summary>
    Task<IReadOnlyList<MemberDeparture>> GetWithLendingAsync(DateTime sinceUtc, CancellationToken ct = default);
}
