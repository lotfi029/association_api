using Beneficiaries.Domain;
using BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Beneficiaries.Infrastructure;

/// <summary>
/// FAM-A2 (plan §6): the ONE family search rule - the list, <see cref="FamilyDirectory.SearchAsync"/> and the global
/// search all use it. A family matches on its own name or <c>BEN_</c> number, or when ANY of its members (any status)
/// matches on name, <c>BEN_FAM_</c> number, national id or phone (the family's own phone too). The national id is compared NORMALISED
/// (<see cref="EgyptianNationalId.Normalize"/>), and only when the text is a number (digits in any script, spaces and
/// dashes) - so «BEN_0001» never matches every id containing 0001. A phone needs <see cref="PhoneDigits"/> of them, and is
/// compared without its spaces and dashes. Escaped like every search (B1's
/// <see cref="LikePattern"/>).
/// </summary>
internal static class FamilySearch
{
    private const int PhoneDigits = 5;

    public sealed record Pattern(string Like, string? NationalIdLike, string? PhoneLike);

    public static Pattern? For(string? text)
    {
        string? like = LikePattern.Contains(text);
        if (like is null)
        {
            return null;
        }

        string? digits = IsNumber(text!) ? EgyptianNationalId.Normalize(text) : null;
        string? contains = digits is null ? null : $"%{digits}%";
        return new Pattern(like, contains, digits?.Length >= PhoneDigits ? contains : null);
    }

    public static IQueryable<Family> Apply(BeneficiariesDbContext db, IQueryable<Family> families, Pattern pattern) =>
        families.Where(b =>
            EF.Functions.ILike(b.NameAr, pattern.Like, LikePattern.EscapeChar)
            || EF.Functions.ILike(b.FamilyNumber, pattern.Like, LikePattern.EscapeChar)
            || pattern.PhoneLike != null && b.Phone != null && EF.Functions.Like(b.Phone.Replace(" ", "").Replace("-", ""), pattern.PhoneLike)
            || db.Beneficiaries.Any(m => m.FamilyId == b.Id
                && (EF.Functions.ILike(m.FullNameAr, pattern.Like, LikePattern.EscapeChar)
                    || m.Nickname != null && EF.Functions.ILike(m.Nickname, pattern.Like, LikePattern.EscapeChar)
                    || EF.Functions.ILike(m.BeneficiaryNumber, pattern.Like, LikePattern.EscapeChar)
                    || pattern.PhoneLike != null && m.Phone != null && EF.Functions.Like(m.Phone.Replace(" ", "").Replace("-", ""), pattern.PhoneLike)
                    || pattern.NationalIdLike != null && m.NationalId != null && EF.Functions.Like(m.NationalId, pattern.NationalIdLike))));

    /// <summary>The member each family matched on - only for families whose own name and number did NOT match; the first
    /// match by member number. One query for the whole page.</summary>
    public static async Task<Dictionary<Guid, (Guid Id, string Number, string FullNameAr)>> MatchedBeneficiariesAsync(
        BeneficiariesDbContext db, IReadOnlyCollection<Guid> familyIds, Pattern pattern, CancellationToken ct)
    {
        var rows = await db.Beneficiaries.AsNoTracking()
            .Where(m => familyIds.Contains(m.FamilyId)
                && (EF.Functions.ILike(m.FullNameAr, pattern.Like, LikePattern.EscapeChar)
                    || m.Nickname != null && EF.Functions.ILike(m.Nickname, pattern.Like, LikePattern.EscapeChar)
                    || EF.Functions.ILike(m.BeneficiaryNumber, pattern.Like, LikePattern.EscapeChar)
                    || pattern.PhoneLike != null && m.Phone != null && EF.Functions.Like(m.Phone.Replace(" ", "").Replace("-", ""), pattern.PhoneLike)
                    || pattern.NationalIdLike != null && m.NationalId != null && EF.Functions.Like(m.NationalId, pattern.NationalIdLike))
                && !db.Families.Any(b => b.Id == m.FamilyId
                    && (EF.Functions.ILike(b.NameAr, pattern.Like, LikePattern.EscapeChar)
                        || EF.Functions.ILike(b.FamilyNumber, pattern.Like, LikePattern.EscapeChar)
                        || pattern.PhoneLike != null && b.Phone != null && EF.Functions.Like(b.Phone.Replace(" ", "").Replace("-", ""), pattern.PhoneLike))))
            .OrderBy(m => m.BeneficiaryNumber)
            .Select(m => new { m.FamilyId, m.Id, m.BeneficiaryNumber, m.FullNameAr })
            .ToListAsync(ct);
        return rows.GroupBy(r => r.FamilyId).ToDictionary(g => g.Key, g => (g.First().Id, g.First().BeneficiaryNumber, g.First().FullNameAr));
    }

    private static bool IsNumber(string text) =>
        text.Any(char.IsDigit) && text.All(c => char.IsDigit(c) || c is ' ' or '-');
}
