using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Web.Results;
using Finance.Application.Features.Lookups;
using Finance.Contracts;
using Finance.Contracts.Transactions;
using Finance.Domain.Categories;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Domain.Transactions;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using Finance.Infrastructure.Ledger;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Finance.Application.Features.Transactions;

internal sealed class ChangeTransactionsFundValidator : AbstractValidator<ChangeTransactionsFundCommand>
{
    public const int MaxDocuments = 500;

    public ChangeTransactionsFundValidator()
    {
        RuleFor(c => c.FundId).NotEmpty().WithMessage("اختر الصندوق الجديد.");
        RuleFor(c => c).Must(c => c.FromFundId is null ? c.TransactionIds is { Count: > 0 } : c.TransactionIds is null)
            .OverridePropertyName(nameof(ChangeTransactionsFundCommand.TransactionIds)).WithMessage("اختر المستندات التي تنقلها.");
        RuleFor(c => c.TransactionIds).Must(ids => ids is null || ids.Count <= MaxDocuments).WithMessage($"انقل {MaxDocuments} مستند على الأكثر في المرة الواحدة.");
    }
}

/// <summary>
/// Finance.Transactions.Create or Finance.Funds.Manage. The new fund must run and be in scope (404 / 409 for the whole press);
/// then each document is its own case: a Draft in scope that the caller may change (<see cref="UpdateTransactionHandler"/>'s rule, or a
/// holder of Funds.Manage) and that does not keep its fund (<see cref="FinancialTransaction.KeepsFundBecause"/>) is moved, any other
/// is left with its reason. A Draft moves no money, so no account and no party is locked; the documents are, in the order of their ids.
/// One that posts at the same moment is either posted first, and refused here, or moved first, and refused there: it has no account.
/// </summary>
internal sealed class ChangeTransactionsFundHandler(FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser)
    : ICommandHandler<ChangeTransactionsFundCommand, ChangeFundResult>
{
    public async Task<Result<ChangeFundResult>> HandleAsync(ChangeTransactionsFundCommand command, CancellationToken ct = default)
    {
        var fund = await db.Funds.AsNoTracking().ApplyFundScope(fundContext)
            .Where(f => f.Id == command.FundId).Select(f => new { f.Id, f.Kind, f.IsActive }).FirstOrDefaultAsync(ct);
        if (fund is null)
        {
            return Result.Failure<ChangeFundResult>(FinanceErrors.FundNotFound);
        }

        if (!fund.IsActive)
        {
            return Result.Failure<ChangeFundResult>(FinanceErrors.FundInactive);
        }

        if (command.FromFundId is Guid from)
        {
            Result scope = await FundScopeGuard.EnsureFundInScopeAsync(db, fundContext, from, ct);
            if (scope.IsFailure)
            {
                return Result.Failure<ChangeFundResult>(scope.Error);
            }
        }

        Guid[] ids = command.FromFundId is Guid source
            ? await FundWaiting.On(db.FinancialTransactions.AsNoTracking().ApplyFundScope(fundContext), [source]).Select(t => t.Id).ToArrayAsync(ct)
            : [.. command.TransactionIds!.Distinct()];
        await TransactionLock.LockAsync(db, ids, ct);
        Dictionary<Guid, FinancialTransaction> documents = await db.FinancialTransactions.ApplyFundScope(fundContext)
            .Where(t => ids.Contains(t.Id)).ToDictionaryAsync(t => t.Id, ct);

        Guid[] categoryIds = [.. documents.Values.Select(d => d.CategoryId).OfType<Guid>().Distinct()];
        HashSet<Guid> fitting = [.. (await db.TransactionCategories.AsNoTracking().Where(c => categoryIds.Contains(c.Id))
            .Select(c => new { c.Id, c.AppliesTo }).ToListAsync(ct)).Where(c => CategoryRules.Fits(c.AppliesTo, fund.Kind)).Select(c => c.Id)];

        List<ChangeFundSkip> skipped = [];
        foreach (Guid id in ids)
        {
            FinancialTransaction? doc = documents.GetValueOrDefault(id);
            Result moved = doc is null ? Result.Failure(TransactionErrors.NotFound)
                : !MayChange(doc) ? Result.Failure(TransactionErrors.NotCreator)
                : doc.ChangeFund(fund.Id, fund.Kind, keepCategory: doc.CategoryId is Guid category && fitting.Contains(category));
            if (moved.IsFailure)
            {
                skipped.Add(new ChangeFundSkip(id, doc?.Number, moved.Error.Code, moved.Error.LocalizedMessage()));
            }
        }

        await db.SaveChangesAsync(ct);
        return Result.Success(new ChangeFundResult(ids.Length - skipped.Count, [.. skipped.OrderBy(s => s.Number, StringComparer.Ordinal).ThenBy(s => s.Id)]));
    }

    private bool MayChange(FinancialTransaction doc) =>
        currentUser.HasPermission(FinancePermissions.Funds.Manage)
        || currentUser.HasPermission(FinancePermissions.Transactions.Create)
            && (doc.IsSystemGenerated || doc.CreatedBy == Guid.Parse(currentUser.UserId!));
}
