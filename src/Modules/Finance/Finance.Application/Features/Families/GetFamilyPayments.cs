using Beneficiaries.Contracts;
using Beneficiaries.Contracts.Needs;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Validation;
using Finance.Application.Features.Parties;
using Finance.Contracts;
using Finance.Contracts.Families;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Domain.Transactions;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Finance.Application.Features.Families;

/// <summary>One document as one family sees it: <see cref="FamilyId"/> is the surviving family, <see cref="Amount"/> its own amount.</summary>
internal sealed record FamilyPaymentRow(
    Guid TransactionId, string Number, DateOnly Date, DateTime CreatedAtUtc, TransactionStatus Status, bool IsReversed, Guid FundId,
    Guid FamilyId, decimal Amount, string Source)
{
    /// <summary>Posted and not reversed. A document reversed in a later month is left out of its own month too.</summary>
    public bool Counted => Status == TransactionStatus.Approved && !IsReversed;

    public bool IsLoan => Source == FamilyPaymentSources.Loan;
}

/// <summary>
/// The one read of the money families received, for the family's page and «ما صُرف للأسر»: expenses only, never the party accounts.
/// A document gives a family one row, from the first of these that names it: a loan → the borrower's family; an order's own family
/// rows (<c>fin.TransactionFamilies</c>); the payee family.
/// <para>Without Members.Health the rule of the family's aid list (<c>GetFamilyAidHandler</c>) applies: an expense made for any
/// hidden need is absent, and so is a sponsorship line whose need is hidden or can't be checked.</para>
/// </summary>
internal sealed class FamilyPaymentReader(
    FinanceDbContext db, IFamilyDirectory families, INeedDirectory needs, ISponsorOrderLineDirectory orderLines, ICurrentUser currentUser)
{
    /// <param name="household">The surviving family first, then the families merged into it; null = every family.</param>
    /// <param name="countedOnly">Only posted documents that are not reversed.</param>
    public async Task<List<FamilyPaymentRow>> ReadAsync(
        PartyMoneyView view, IReadOnlyList<Guid>? household, DateOnly? from, DateOnly? to, bool countedOnly, CancellationToken ct)
    {
        IQueryable<FinancialTransaction> docs = db.FinancialTransactions.AsNoTracking().ApplyFundScope(view.FundContext, view.Money)
            .Where(t => t.Type == TransactionType.Expense)
            .Where(t => from == null || t.Date >= from)
            .Where(t => to == null || t.Date <= to);
        if (countedOnly)
        {
            docs = docs.Where(t => t.Status == TransactionStatus.Approved && t.ReversedByTransactionId == null);
        }

        bool all = household is null;
        Guid[] ids = [.. household ?? []];
        List<Named> loans = await docs.Where(t => t.LoanId != null)
            .Join(db.Loans, t => t.LoanId, l => l.Id, (t, l) => new { Doc = t, l.BorrowerId })
            .Join(db.Borrowers, x => x.BorrowerId, b => b.Id, (x, b) => new { x.Doc, b.FamilyId })
            .Where(x => x.FamilyId != null && (all || ids.Contains(x.FamilyId.Value)))
            .Select(x => new Named(x.Doc, x.FamilyId!.Value, x.Doc.Amount, null))
            .ToListAsync(ct);
        List<Named> orders = await docs.Where(t => t.LoanId == null)
            .Join(db.TransactionFamilies, t => t.Id, f => f.TransactionId, (t, f) => new { Doc = t, Family = f })
            .Where(x => all || ids.Contains(x.Family.FamilyId))
            .Select(x => new Named(x.Doc, x.Family.FamilyId, x.Family.Amount, x.Family.OrderLineId))
            .ToListAsync(ct);
        List<Named> payees = await docs.Where(t => t.LoanId == null && t.PayeeFamilyId != null && (all || ids.Contains(t.PayeeFamilyId.Value))
                && !db.TransactionFamilies.Any(f => f.TransactionId == t.Id))
            .Select(t => new Named(t, t.PayeeFamilyId!.Value, t.Amount, null))
            .ToListAsync(ct);

        Guid[] payeeDocs = [.. payees.Select(p => p.Doc.Id)];
        var links = payeeDocs.Length == 0 ? []
            : await db.TransactionNeeds.AsNoTracking().Where(n => payeeDocs.Contains(n.TransactionId))
                .Select(n => new { n.TransactionId, n.NeedId }).ToListAsync(ct);
        HashSet<Guid> fromNeeds = [.. links.Select(l => l.TransactionId)];

        if (!currentUser.HasPermission(BeneficiariesPermissions.Members.Health))
        {
            HashSet<Guid> visible = [.. (await needs.GetAsync([.. links.Select(l => l.NeedId).Distinct()], includeSensitive: false, ct)).Select(n => n.Id)];
            HashSet<Guid> hiddenDocs = [.. links.Where(l => !visible.Contains(l.NeedId)).Select(l => l.TransactionId)];
            HashSet<Guid> hiddenLines = [.. await orderLines.GetSensitiveAsync([.. orders.Select(o => o.OrderLineId).OfType<Guid>().Distinct()], ct)];
            payees = [.. payees.Where(p => !hiddenDocs.Contains(p.Doc.Id) && !p.Doc.IsSponsorshipDocument)];
            orders = [.. orders.Where(o => o.OrderLineId is Guid line && !hiddenLines.Contains(line))];
        }

        List<Named> named = [.. loans, .. orders, .. payees];
        IReadOnlyDictionary<Guid, Guid> survivors = household is [Guid survivor, ..]
            ? household.ToDictionary(id => id, _ => survivor)
            : await families.ResolveSurvivingFamiliesAsync([.. named.Select(n => n.FamilyId).Distinct()], ct);
        return [.. named
            .GroupBy(n => (n.Doc.Id, FamilyId: survivors[n.FamilyId]))
            .Select(g =>
            {
                FinancialTransaction doc = g.First().Doc;
                string source = doc.LoanId is not null ? FamilyPaymentSources.Loan
                    : doc.IsSponsorshipDocument ? FamilyPaymentSources.Sponsorship
                    : fromNeeds.Contains(doc.Id) ? FamilyPaymentSources.Need
                    : FamilyPaymentSources.Direct;
                return new FamilyPaymentRow(
                    doc.Id, doc.Number, doc.Date, doc.CreatedAtUtc, doc.Status, doc.ReversedByTransactionId is not null, doc.FundId,
                    g.Key.FamilyId, g.Sum(n => n.Amount), source);
            })];
    }

    private sealed record Named(FinancialTransaction Doc, Guid FamilyId, decimal Amount, Guid? OrderLineId);
}

internal sealed class GetFamilyPaymentsValidator : AbstractValidator<GetFamilyPaymentsQuery>
{
    public GetFamilyPaymentsValidator()
    {
        RuleFor(q => q).Must(q => q.From is null || q.To is null || q.From <= q.To).WithName("From")
            .WithMessage("تاريخ البداية يجب أن يكون قبل تاريخ النهاية.");
        this.ApplyOptionalPagingRules(q => q.Page, q => q.PageSize);
    }
}

/// <summary><c>GET /api/finance/families/{familyId}/payments</c> - see <see cref="FamilyPaymentReader"/>. One family's history is short:
/// it is read whole, then the period and the page are cut in memory (the last movement ignores the period).</summary>
internal sealed class GetFamilyPaymentsHandler(
    FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, IFamilyDirectory families, INeedDirectory needs,
    ISponsorOrderLineDirectory orderLines) : IQueryHandler<GetFamilyPaymentsQuery, FamilyPayments>
{
    public async Task<Result<FamilyPayments>> HandleAsync(GetFamilyPaymentsQuery query, CancellationToken ct = default)
    {
        IReadOnlyList<Guid> household = await families.GetHouseholdIdsAsync(query.FamilyId, ct);
        if (household.Count == 0)
        {
            return Result.Failure<FamilyPayments>(TransactionErrors.BeneficiaryNotFound);
        }

        var view = PartyMoneyView.For(currentUser, fundContext);
        List<FamilyPaymentRow> rows = await new FamilyPaymentReader(db, families, needs, orderLines, currentUser)
            .ReadAsync(view, household, null, null, countedOnly: false, ct);
        List<FamilyPaymentRow> period = [.. rows
            .Where(r => (query.From is null || r.Date >= query.From) && (query.To is null || r.Date <= query.To))
            .OrderByDescending(r => r.Date).ThenByDescending(r => r.CreatedAtUtc).ThenBy(r => r.TransactionId)];
        Guid[] fundIds = [.. period.Select(r => r.FundId).Distinct()];
        Dictionary<Guid, string> funds = await db.Funds.AsNoTracking().Where(f => fundIds.Contains(f.Id)).ToDictionaryAsync(f => f.Id, f => f.NameAr, ct);

        IReadOnlyList<FamilyPaymentItem> items = [.. period.Select(r => new FamilyPaymentItem(
            r.TransactionId, r.Number, r.Date, r.Source, r.FundId, funds.GetValueOrDefault(r.FundId) ?? string.Empty, view.Amount(r.Amount),
            r.Status.ToString(), r.IsReversed, r.Counted))];
        return Result.Success(new FamilyPayments(
            household[0], query.From, query.To,
            view.Amount(period.Where(r => r.Counted && !r.IsLoan).Sum(r => r.Amount)),
            view.Amount(period.Where(r => r.Counted && r.IsLoan).Sum(r => r.Amount)),
            rows.Where(r => r.Counted).Max(r => (DateOnly?)r.Date),
            items.ToPagedList(query.Page, query.PageSize)));
    }
}
