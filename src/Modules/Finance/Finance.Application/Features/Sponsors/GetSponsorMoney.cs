using BuildingBlocks;
using BuildingBlocks.Messaging;
using Finance.Application.Features.Parties;
using Finance.Contracts;
using Finance.Contracts.Sponsors;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Domain.Transactions;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Finance.Application.Features.Sponsors;

/// <summary><c>GET /api/finance/sponsors/{supplierId}/money</c>, from the documents alone. No share of a program's spending is worked out for
/// one sponsor: what they paid is the program's money once it is in its pocket.</summary>
internal sealed class GetSponsorMoneyHandler(FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, ISupplierDirectory suppliers)
    : IQueryHandler<GetSponsorMoneyQuery, SponsorMoney>
{
    public async Task<Result<SponsorMoney>> HandleAsync(GetSponsorMoneyQuery query, CancellationToken ct = default)
    {
        if ((await suppliers.GetAsync([query.SupplierId], ct)).Count == 0)
        {
            return TransactionErrors.SupplierNotFound;
        }

        var view = PartyMoneyView.For(currentUser, fundContext);
        IQueryable<FinancialTransaction> docs = db.FinancialTransactions.AsNoTracking().ApplyFundScope(fundContext, view.Money);
        var paid = await docs
            .Where(t => t.Type == TransactionType.Income && t.SourceSupplierId == query.SupplierId && t.ReversedByTransactionId == null)
            .Where(t => t.Status == TransactionStatus.Approved || t.Status == TransactionStatus.Draft || t.Status == TransactionStatus.PendingApproval)
            .Select(t => new { t.FundId, t.Amount, t.Date, Posted = t.Status == TransactionStatus.Approved })
            .ToListAsync(ct);
        Guid[] fundIds = [.. paid.Where(p => p.Posted).Select(p => p.FundId).Distinct()];
        var funds = await db.Funds.AsNoTracking().Where(f => fundIds.Contains(f.Id)).OrderBy(f => f.NameAr).ThenBy(f => f.Id)
            .Select(f => new { f.Id, f.Code, f.NameAr, f.IsActive, IsProgram = f.ParentFundId != null }).ToListAsync(ct);
        Guid[] programs = [.. funds.Where(f => f.IsProgram).Select(f => f.Id)];
        Dictionary<Guid, decimal> spent = await docs
            .Where(t => t.Type == TransactionType.Expense && t.Status == TransactionStatus.Approved && t.ReversedByTransactionId == null
                && programs.Contains(t.FundId))
            .GroupBy(t => t.FundId).Select(g => new { g.Key, Sum = g.Sum(t => t.Amount) }).ToDictionaryAsync(x => x.Key, x => x.Sum, ct);

        return new SponsorMoney(
            query.SupplierId, view.Amount(paid.Where(p => p.Posted).Sum(p => p.Amount)), view.Amount(paid.Where(p => !p.Posted).Sum(p => p.Amount)),
            paid.Where(p => p.Posted).Max(p => (DateOnly?)p.Date),
            [.. funds.Select(f => new SponsorFundMoney(
                f.Id, f.Code, f.NameAr, f.IsProgram, f.IsActive, view.Amount(paid.Where(p => p.Posted && p.FundId == f.Id).Sum(p => p.Amount)),
                f.IsProgram ? view.Amount(spent.GetValueOrDefault(f.Id)) : null))]);
    }
}
