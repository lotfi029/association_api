using Beneficiaries.Contracts;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Domain.Transactions;
using Finance.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Finance.Application.Features.Transactions;

/// <summary>
/// New money is refused for a stopped sponsor or a stopped family (409 <c>Party.Inactive</c>; a suspended family is only a warning).
/// Who they are comes from the document: an income's sponsor, the families an order pays, the family payee, the family of a loan's
/// borrower. A merged family is stopped, so it is resolved to its survivor before it is checked.
/// <para>Never refused: a reversal, because it is the only way to undo posted money, and a loan's collection, because it repays an
/// existing debt.</para>
/// </summary>
internal static class PartyRules
{
    public static async Task<Result> CheckAsync(
        FinanceDbContext db, FinancialTransaction doc, ISupplierDirectory? suppliers, IFamilyDirectory? families, CancellationToken ct)
    {
        if (doc.Type == TransactionType.Income && doc.LoanId is null && doc.SourceSupplierId is Guid supplierId)
        {
            ISupplierDirectory directory = suppliers
                ?? throw new InvalidOperationException("A supplier-sourced income is posted only by a caller that passes the supplier directory.");
            return (await directory.GetAsync([supplierId], ct)).Any(s =>
                !s.IsActive && (doc.IsSponsorshipDocument || s.Allows(SupplierFeatures.Sponsorship)))
                ? PartyErrors.Inactive
                : Result.Success();
        }

        if (doc.Type != TransactionType.Expense)
        {
            return Result.Success();
        }

        Guid[] paid = await PaidFamiliesAsync(db, doc, ct);
        if (paid.Length == 0)
        {
            return Result.Success();
        }

        IFamilyDirectory households = families
            ?? throw new InvalidOperationException("A document that pays a family is posted only by a caller that passes the family directory.");
        IReadOnlyDictionary<Guid, Guid> survivors = await households.ResolveSurvivingFamiliesAsync(paid, ct);
        return (await households.GetAsync([.. survivors.Values.Distinct()], ct)).Any(f => !f.IsActive) ? PartyErrors.Inactive : Result.Success();
    }

    private static async Task<Guid[]> PaidFamiliesAsync(FinanceDbContext db, FinancialTransaction doc, CancellationToken ct)
    {
        if (doc.LoanId is Guid loanId)
        {
#pragma warning disable AMS0002 // the borrower's family of the document's own loan; the caller checked the document's fund
            return await db.Loans.AsNoTracking().Where(l => l.Id == loanId)
                .Join(db.Borrowers, l => l.BorrowerId, b => b.Id, (l, b) => b.FamilyId)
                .Where(id => id != null).Select(id => id!.Value).ToArrayAsync(ct);
#pragma warning restore AMS0002
        }

        Guid[] ordered = await db.TransactionFamilies.AsNoTracking().Where(f => f.TransactionId == doc.Id)
            .Select(f => f.FamilyId).Distinct().ToArrayAsync(ct);
        return ordered.Length > 0 ? ordered : doc.PayeeFamilyId is Guid payee ? [payee] : [];
    }
}
