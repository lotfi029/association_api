using Beneficiaries.Contracts;
using Finance.Contracts;
using Finance.Contracts.Transactions;
using Finance.Domain.Enums;
using Finance.Domain.Parties;
using Finance.Domain.Transactions;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using Suppliers.Contracts;

namespace Finance.Application.Features.Transactions;

/// <summary>
/// The sponsor or the family a document names, from its own fields: an income's sponsor; the family of a loan's borrower, else the
/// families an order pays, else the family payee. A reversal names its original's. A fixed number of queries per page.
/// </summary>
internal static class TransactionParties
{
    /// <summary>Sponsor or Family, as the API writes them.</summary>
    public static bool TryParse(string? value, out PartyType type) =>
        Enum.TryParse(value, ignoreCase: true, out type) && type is PartyType.Sponsor or PartyType.Family;

    /// <summary>The documents that name one family. <paramref name="household"/>: the family with the ones merged into it.</summary>
#pragma warning disable AMS0002 // narrows the caller's own fund-scoped documents; a loan is only looked up by the document's id
    public static IQueryable<FinancialTransaction> OfFamily(
        FinanceDbContext db, IQueryable<FinancialTransaction> documents, IReadOnlyList<Guid> household)
    {
        Guid[] ids = [.. household];
        return documents.Where(x => x.PayeeFamilyId != null && ids.Contains(x.PayeeFamilyId.Value)
            || db.TransactionFamilies.Any(f => f.TransactionId == x.Id && ids.Contains(f.FamilyId))
            || x.LoanId != null && db.Borrowers.Any(b => b.FamilyId != null && ids.Contains(b.FamilyId.Value)
                && db.Loans.Any(l => l.Id == x.LoanId && l.BorrowerId == b.Id)));
    }
#pragma warning restore AMS0002

    /// <summary>One party per row. An order for many families names one of them and says there are more («وأسر أخرى»); the document's
    /// page lists them all. The register's search (<see cref="TransactionSearch"/>) finds the same names: change both together.</summary>
    public static async Task<Dictionary<Guid, TransactionParty>> ForAsync(
        FinanceDbContext db, IFundContext fundContext, ISupplierDirectory suppliers, IFamilyDirectory families,
        IReadOnlyList<FinancialTransaction> page, CancellationToken ct)
    {
        Guid[] originalIds = [.. page.Select(t => t.ReversesTransactionId).OfType<Guid>().Distinct()];
        Dictionary<Guid, FinancialTransaction> originals = originalIds.Length == 0 ? []
            : await db.FinancialTransactions.AsNoTracking().ApplyFundScope(fundContext).Where(t => originalIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, ct);
        List<(Guid Row, FinancialTransaction Doc)> named =
            [.. page.Select(t => (t.Id, t.ReversesTransactionId is Guid o && originals.TryGetValue(o, out FinancialTransaction? original) ? original : t))];

        Guid[] docIds = [.. named.Select(n => n.Doc.Id).Distinct()];
        ILookup<Guid, Guid> ordered = (await db.TransactionFamilies.AsNoTracking().Where(f => docIds.Contains(f.TransactionId))
            .Select(f => new { f.TransactionId, f.FamilyId }).Distinct().ToListAsync(ct)).ToLookup(f => f.TransactionId, f => f.FamilyId);
        Guid[] loanIds = [.. named.Select(n => n.Doc.LoanId).OfType<Guid>().Distinct()];
        Dictionary<Guid, Guid> borrowers = loanIds.Length == 0 ? []
            : await db.Loans.AsNoTracking().ApplyFundScope(fundContext).Where(l => loanIds.Contains(l.Id))
                .Join(db.Borrowers.Where(b => b.FamilyId != null), l => l.BorrowerId, b => b.Id, (l, b) => new { l.Id, FamilyId = b.FamilyId!.Value })
                .ToDictionaryAsync(x => x.Id, x => x.FamilyId, ct);
        Guid[] sources = [.. named.Select(n => n.Doc.SourceSupplierId).OfType<Guid>().Distinct()];
        Dictionary<Guid, string> sponsors = sources.Length == 0 ? []
            : (await suppliers.GetAsync(sources, ct)).Where(s => s.Allows(SupplierFeatures.Sponsorship)).ToDictionary(s => s.Id, s => s.NameAr);

        Guid[] Families(FinancialTransaction doc) =>
            doc.LoanId is Guid loan ? borrowers.TryGetValue(loan, out Guid family) ? [family] : []
            : ordered.Contains(doc.Id) ? [.. ordered[doc.Id].Order()]
            : doc.PayeeFamilyId is Guid payee ? [payee] : [];

        Guid[] familyIds = [.. named.SelectMany(n => Families(n.Doc)).Distinct()];
        Dictionary<Guid, string> familyNames = familyIds.Length == 0 ? []
            : (await families.GetAsync(familyIds, ct)).ToDictionary(f => f.Id, f => f.FullNameAr);

        Dictionary<Guid, TransactionParty> parties = [];
        foreach ((Guid row, FinancialTransaction doc) in named)
        {
            if (doc.SourceSupplierId is Guid source && sponsors.TryGetValue(source, out string? sponsor))
            {
                parties[row] = new TransactionParty(nameof(PartyType.Sponsor), source, sponsor);
            }
            else if (Families(doc) is [Guid first, ..] all)
            {
                parties[row] = new TransactionParty(
                    nameof(PartyType.Family), first, familyNames.GetValueOrDefault(first) + (all.Length > 1 ? " وأسر أخرى" : string.Empty));
            }
        }

        return parties;
    }

    /// <summary>The families an order pays, on the order's document and on its reversal; null on any other document.</summary>
    public static async Task<IReadOnlyList<TransactionFamilyItem>?> FamiliesAsync(
        FinanceDbContext db, IFamilyDirectory families, FinancialTransaction doc, CancellationToken ct)
    {
        Guid id = doc.ReversesTransactionId ?? doc.Id;
        List<TransactionFamily> rows = await db.TransactionFamilies.AsNoTracking().Where(f => f.TransactionId == id).ToListAsync(ct);
        if (rows.Count == 0)
        {
            return null;
        }

        var names = (await families.GetAsync([.. rows.Select(r => r.FamilyId).Distinct()], ct)).ToDictionary(f => f.Id, f => f.FullNameAr);
        return [.. rows.GroupBy(r => r.FamilyId)
            .Select(g => new TransactionFamilyItem(g.Key, names.GetValueOrDefault(g.Key) ?? g.First().NameAr ?? string.Empty, g.Sum(r => r.Amount)))
            .OrderBy(f => f.NameAr, StringComparer.Ordinal).ThenBy(f => f.FamilyId)];
    }
}
