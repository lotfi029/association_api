using System.Globalization;
using System.Text.RegularExpressions;
using Beneficiaries.Contracts;
using BuildingBlocks.Persistence;
using Finance.Contracts;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Domain.Parties;
using Finance.Domain.Transactions;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Finance.Application.Features.Transactions;

/// <summary>
/// The register's one search box: the number, the reference, the statement, the other party's name, or an amount.
/// <para>
/// A name is found only where the row shows it to this caller, so a hit never tells more than the row does: the counterparty of
/// <see cref="TransactionMap"/> (an income's source, an expense's payee, a reversal's original's), the party of <see cref="TransactionParties"/> (the same
/// choice, from the same fund-scoped rows), and the borrower of a loan in scope. A supplier's or a family's name is looked up in its
/// own directory first and matched here by id, so the filter stays on the raw rows and the total, the page and a count agree.
/// </para>
/// </summary>
internal static partial class TransactionSearch
{
    /// <summary>The most names one search takes from each directory, far above what the association holds. Above it the search is
    /// refused: a part of the names would give a list that looks whole and is not.</summary>
    public const int MaxNames = 20_000;

    public static async Task<Result<IQueryable<FinancialTransaction>>> ApplyAsync(
        FinanceDbContext db, IFundContext fundContext, ISupplierDirectory suppliers, IFamilyDirectory families,
        IQueryable<FinancialTransaction> documents, string? search, CancellationToken ct)
    {
        if (LikePattern.Contains(search) is not string pattern)
        {
            return Result.Success(documents);
        }

        Guid[] supplierIds = [.. await suppliers.SearchIdsByNameAsync(search, MaxNames + 1, ct)];
        Guid[] familyIds = [.. await families.SearchIdsByNameAsync(search, MaxNames + 1, ct)];
        if (supplierIds.Length > MaxNames || familyIds.Length > MaxNames)
        {
            return Result.Failure<IQueryable<FinancialTransaction>>(TransactionErrors.SearchTooBroad);
        }

        decimal? amount = Amount(search);
        Guid[] partyIds = [.. supplierIds, .. familyIds];
        bool anyParty = partyIds.Length > 0;

        IQueryable<Guid> loans = db.Loans.AsNoTracking().ApplyFundScope(fundContext)
            .Where(l => db.Borrowers.Any(b => b.Id == l.BorrowerId && EF.Functions.ILike(b.FullName, pattern, LikePattern.EscapeChar)))
            .Select(l => l.Id);
        var posted = db.PartyLedger.AsNoTracking().ApplyFundScope(fundContext)
            .Join(db.PartyAccounts.AsNoTracking().Where(a => a.PartyType != PartyType.Association), e => e.PartyAccountId, a => a.Id,
                (e, a) => new { e.TransactionId, a.PartyType, a.PartyId });
        IQueryable<TransactionPartyLine> planned = db.TransactionPartyLines.AsNoTracking().Where(l => l.PartyType != PartyType.Association);

        // The documents whose counterparty has the name: the free text only when no supplier or family stands before it.
        IQueryable<Guid> named = db.FinancialTransactions.AsNoTracking().ApplyFundScope(fundContext)
            .Where(x => x.Type == TransactionType.Income
                    && (x.SourceSupplierId != null && supplierIds.Contains(x.SourceSupplierId.Value)
                        || x.SourceSupplierId == null && x.SourceText != null && EF.Functions.ILike(x.SourceText, pattern, LikePattern.EscapeChar))
                || x.Type == TransactionType.Expense
                    && (x.PayeeSupplierId != null && supplierIds.Contains(x.PayeeSupplierId.Value)
                        || x.PayeeSupplierId == null && x.PayeeFamilyId != null && familyIds.Contains(x.PayeeFamilyId.Value)
                        || x.PayeeSupplierId == null && x.PayeeFamilyId == null && x.PayeeText != null
                            && EF.Functions.ILike(x.PayeeText, pattern, LikePattern.EscapeChar)))
            .Select(x => x.Id);

        return Result.Success(documents.Where(x =>
            EF.Functions.ILike(x.Number, pattern, LikePattern.EscapeChar)
            || x.Reference != null && EF.Functions.ILike(x.Reference, pattern, LikePattern.EscapeChar)
            || x.Notes != null && EF.Functions.ILike(x.Notes, pattern, LikePattern.EscapeChar)
            || amount != null && x.Amount == amount

            // The row's counterparty: its own, or for a reversal its original's.
            || named.Contains(x.Id)
            || x.Type == TransactionType.Reversal && x.ReversesTransactionId != null && named.Contains(x.ReversesTransactionId.Value)
            || x.LoanId != null && loans.Contains(x.LoanId.Value)

            // One of the families an order paid: the row says there are others, and the document's page names them all.
            || db.TransactionFamilies.Any(f => f.TransactionId == x.Id && familyIds.Contains(f.FamilyId))

            // The row's one party: a posted row in scope, else a planned line, else the family payee; a sponsor before a family.
            // (A sponsor who is an income's source is already its counterparty.)
            || anyParty && partyIds.Contains(posted.Where(p => p.TransactionId == x.Id)
                    .OrderBy(p => p.PartyType == PartyType.Sponsor ? 0 : 1).ThenBy(p => p.PartyId).Select(p => p.PartyId).FirstOrDefault()
                ?? planned.Where(p => p.TransactionId == x.Id)
                    .OrderBy(p => p.PartyType == PartyType.Sponsor ? 0 : 1).ThenBy(p => p.PartyId).Select(p => p.PartyId).FirstOrDefault()
                ?? x.PayeeFamilyId ?? Guid.Empty)));
    }

    /// <summary>The amount a search text writes, or null when it is not one: «1500», «1,500», «1500.50», and the same in
    /// Arabic-Indic or Persian digits with their own separators («١٬٥٠٠٫٥٠»). A comma only groups thousands.</summary>
    public static decimal? Amount(string? search)
    {
        if (search is null)
        {
            return null;
        }

        string text = string.Concat(search.Trim().Select(c => c switch
        {
            >= '٠' and <= '٩' => (char)('0' + (c - '٠')),
            >= '۰' and <= '۹' => (char)('0' + (c - '۰')),
            '٬' or '،' => ',',
            '٫' => '.',
            _ => c,
        }));
        return AmountText().IsMatch(text)
            && decimal.TryParse(text.Replace(",", ""), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal amount)
                ? amount
                : null;
    }

    [GeneratedRegex(@"^(?:[0-9]+|[0-9]{1,3}(?:,[0-9]{3})+)(?:\.[0-9]+)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex AmountText();
}
