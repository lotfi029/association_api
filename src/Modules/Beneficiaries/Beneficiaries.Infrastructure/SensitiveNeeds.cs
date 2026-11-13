using Microsoft.EntityFrameworkCore;

namespace Beneficiaries.Infrastructure;

/// <summary>F4 (RVF: moved here from Application so the endpoints use the same rule): a need line is SENSITIVE when its need's root category is (medical). Without <c>Members.Health</c>, an income
/// or expense line tied to one shows its type and amount only.</summary>
internal static class SensitiveNeeds
{
    public static IQueryable<Guid> LineIds(BeneficiariesDbContext db) =>
        from l in db.NeedLines
        join n in db.Needs on l.NeedId equals n.Id
        join c in db.NeedCategories on n.CategoryId equals c.Id
        where c.IsSensitive
        select l.Id;

    public static IQueryable<Guid> NeedIds(BeneficiariesDbContext db) =>
        from n in db.Needs
        join c in db.NeedCategories on n.CategoryId equals c.Id
        where c.IsSensitive
        select n.Id;
}
