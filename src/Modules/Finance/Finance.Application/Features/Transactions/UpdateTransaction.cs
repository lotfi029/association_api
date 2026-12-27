using Beneficiaries.Contracts;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using Finance.Application.Features.Loans;
using Finance.Contracts;
using Finance.Contracts.Transactions;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Domain.Transactions;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Finance.Application.Features.Transactions;

internal sealed class UpdateTransactionValidator : AbstractValidator<UpdateTransactionCommand>
{
    public UpdateTransactionValidator()
    {
        TransactionInput.DraftAmount(this, c => c.Amount);
        TransactionInput.Texts(this, c => c.PaymentMethod, c => c.Reference, c => c.Notes);
        RuleFor(c => c.SourceText).MaximumLength(200);
        RuleFor(c => c.PayeeText).MaximumLength(200);
        RuleFor(c => c).Must(c => c.PayeeSupplierId is null || c.PayeeFamilyId is null)
            .WithMessage("اختر المستفيد من الصرف: مورد أو مستفيد، وليس الاثنين.");
    }
}

/// <summary>
/// Finance.Transactions.Create. Edits a Draft (FR-49: 409 <c>Finance.NotEditable</c> once submitted). The creator edits their
/// own draft; any Create holder may complete a system-generated draft (D-FIN-20: the accountant picks the paying account of
/// a vendor-receipt draft) - anyone else gets 403 <c>Finance.NotCreator</c>. The same rules as create run again
/// (<see cref="TransactionRules.CheckDraftAsync"/>), on the fund the edit names, else the one it has; what is still missing is asked
/// for by submit. A document whose fund is its record's keeps it (<see cref="FinancialTransaction.KeepsFundBecause"/>). A transfer's
/// edit is <see cref="TransferRules"/> (F4), one between funds <see cref="FundTransferRules"/>.
/// </summary>
internal sealed class UpdateTransactionHandler(
    FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider timeProvider,
    ISupplierDirectory suppliers, IFamilyDirectory beneficiaries)
    : ICommandHandler<UpdateTransactionCommand>
{
    public async Task<Result> HandleAsync(UpdateTransactionCommand command, CancellationToken ct = default)
    {
        await TransactionLock.LockAsync(db, command.Id, ct);
        FinancialTransaction? doc = await db.FinancialTransactions.ApplyFundScope(fundContext).FirstOrDefaultAsync(t => t.Id == command.Id, ct);
        if (doc is null)
        {
            return Result.Failure(TransactionErrors.NotFound);
        }

        if (doc.Status != TransactionStatus.Draft)
        {
            return Result.Failure(TransactionErrors.NotEditable);
        }

        var caller = Guid.Parse(currentUser.UserId!);
        if (doc.CreatedBy != caller && !doc.IsSystemGenerated)
        {
            return Result.Failure(TransactionErrors.NotCreator);
        }

        PaymentMethod? method = TransactionInput.Method(command.PaymentMethod);
        switch (doc.Type)
        {
            case TransactionType.Income or TransactionType.Expense:
                {
                    // association_docs#154: a loan's waiting payout - the account, date and texts may change, never the rest.
                    Result loanKept = LoanDocuments.CheckEdit(doc, command);
                    if (loanKept.IsFailure)
                    {
                        return loanKept;
                    }

                    Result<DocumentPlace> checkd = await TransactionRules.CheckDraftAsync(
                        db, fundContext, timeProvider, new TransactionRefs(suppliers, beneficiaries), doc.Type,
                        command.Date, command.AccountId, command.FundId ?? doc.FundId, command.CategoryId, method,
                        doc.Type == TransactionType.Income ? command.SourceSupplierId : null,
                        doc.Type == TransactionType.Expense ? command.PayeeSupplierId : null,
                        doc.Type == TransactionType.Expense ? command.PayeeFamilyId : null,
                        allowReservedCategory: TransactionRules.UsesSystemPath(doc), ct);
                    if (checkd.IsFailure)
                    {
                        return checkd;
                    }

                    if (checkd.Value!.FundId != doc.FundId && doc.KeepsFundBecause is Error kept)
                    {
                        return Result.Failure(kept);
                    }

                    // Rev. 2: a settlement keeps its settlement category.
                    if (doc.SettlesEntryId is not null && command.CategoryId != doc.CategoryId)
                    {
                        return Result.Failure(TransactionErrors.CategoryMismatch);
                    }

                    // INT-1: a sponsorship's payment or cash order - the amount is the sponsorship's, never changed here.
                    if (doc.IsSponsorshipDocument && command.Amount != doc.Amount)
                    {
                        return Result.Failure(TransactionErrors.SponsorshipDocumentLocked);
                    }

                    // An expense made from needs: the account, date, category and texts may change, never who receives how much.
                    if ((command.Amount != doc.Amount || command.PayeeFamilyId != doc.PayeeFamilyId || command.PayeeSupplierId != doc.PayeeSupplierId)
                        && await db.TransactionNeeds.AnyAsync(n => n.TransactionId == doc.Id, ct))
                    {
                        return Result.Failure(NeedExpenseErrors.DocumentLocked);
                    }

                    // KOC: a kitchen cost's expense - the amount is changed in the kitchen, never here.
                    if (doc.IsKitchenCost && command.Amount != doc.Amount)
                    {
                        return Result.Failure(TransactionErrors.KitchenCostLocked);
                    }

                    Result updateIncomeOrExpenseDraftResult = doc.UpdateIncomeOrExpenseDraft(
                        command.Date, command.Amount, command.AccountId, checkd.Value!.FundId, checkd.Value!.FundKind, command.CategoryId, method,
                        command.SourceSupplierId, command.SourceText, command.PayeeSupplierId, command.PayeeFamilyId, command.PayeeText,
                        command.Reference, command.Notes);
                    if (updateIncomeOrExpenseDraftResult.IsFailure)
                    {
                        return updateIncomeOrExpenseDraftResult.Error;
                    }

                    break;
                }

            case TransactionType.Transfer:
                {
                    Result<DocumentPlace> checkd = await TransferRules.CheckAsync(
                        db, fundContext, timeProvider, command.Date, command.FromAccountId, command.ToAccountId, command.FundId ?? doc.FundId,
                        complete: false, ct);
                    if (checkd.IsFailure)
                    {
                        return checkd;
                    }

                    DocumentPlace place = checkd.Value!;
                    Result updateTransferDraftResult = doc.UpdateTransferDraft(
                        command.Date, command.Amount, command.FromAccountId, place.FundId, place.FundKind, command.ToAccountId,
                        command.ToAccountId is null ? null : place.FundId, method, command.Reference, command.Notes);
                    if (updateTransferDraftResult.IsFailure)
                    {
                        return updateTransferDraftResult.Error;
                    }

                    break;
                }

            case TransactionType.FundTransfer:
                {
                    Result<DocumentPlace> checkd = await FundTransferRules.CheckAsync(
                        db, fundContext, timeProvider, command.Date, command.AccountId, command.FundId ?? doc.FundId, command.ToFundId ?? doc.ToFundId!.Value,
                        complete: false, ct);
                    if (checkd.IsFailure)
                    {
                        return checkd;
                    }

                    Result edited = doc.UpdateFundTransferDraft(
                        command.Date, command.Amount, command.AccountId, checkd.Value!.FundId, checkd.Value!.FundKind,
                        command.ToFundId ?? doc.ToFundId!.Value, command.Reference, command.Notes);
                    if (edited.IsFailure)
                    {
                        return edited;
                    }

                    break;
                }

            default:
                return Result.Failure(TransactionErrors.NotEditable);
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
