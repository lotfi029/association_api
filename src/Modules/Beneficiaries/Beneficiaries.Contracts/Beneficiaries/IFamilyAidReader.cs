namespace Beneficiaries.Contracts;

/// <summary>
/// The families list's «آخر مساعدة»: a module that gives a family something registers one of these (scoped), and the list shows
/// the latest date any of them knows. Only what really reached the family counts: a draft, cancelled or reversed document
/// doesn't. <b>Dates only</b>, org-wide: no document, amount, item or fund leaves. A family that got nothing is absent.
/// </summary>
public interface IFamilyAidReader
{
    Task<IReadOnlyDictionary<Guid, DateOnly>> LastAidAsync(IReadOnlyCollection<Guid> familyIds, CancellationToken ct = default);
}
