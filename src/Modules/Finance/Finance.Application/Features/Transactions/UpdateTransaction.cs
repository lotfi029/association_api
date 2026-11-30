using Beneficiaries.Contracts;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using Finance.Contracts;
using Finance.Contracts.Transactions;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Domain.Transactions;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using FluentValidation;
using Kitchen.Contracts;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Finance.Application.Features.Transactions;

internal sealed class UpdateTransactionValidator : AbstractValidator<UpdateTransactionCommand>
{
    public UpdateTransactionValidator()
    {
        TransactionInput.Amount(this, c => c.Amount);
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
/// (<see cref="TransactionRules"/>), with the document's own fund re-derived from the chosen account. A transfer's edit is
/// <see cref="TransferRules"/> (F4).
/// </summary>
internal sealed class UpdateTransactionHandler(
    FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider timeProvider,
    ISupplierDirectory suppliers, IFamilyDirectory beneficiaries, IKitchenDirectory kitchens, IKitchenSeasonReader seasons)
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

        if (doc.IsSponsorPayment)
        {
            // SPM (S5): a sponsor payment's amount and source are recorded with its month split - reject or reverse it and
            // record it again from «لوحة الكفالات».
            return Result.Failure(TransactionErrors.SponsorPaymentLocked);
        }

        if (doc.ProgramId is not null)
        {
            // SE-3: a program contribution or payout is recorded from the program - reject or reverse it there.
            return Result.Failure(ProgramErrors.ProgramDocumentLocked);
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
                    Result<ResolvedAccount> checkd = await TransactionRules.CheckIncomeOrExpenseAsync(
                        db, fundContext, timeProvider, new TransactionRefs(suppliers, beneficiaries, kitchens, seasons), doc.Type,
                        command.Date, command.AccountId, command.CategoryId, method,
                        doc.Type == TransactionType.Income ? command.SourceSupplierId : null,
                        doc.Type == TransactionType.Expense ? command.PayeeSupplierId : null,
                        doc.Type == TransactionType.Expense ? command.PayeeFamilyId : null,
                        command.KitchenId, command.SeasonId, allowReservedCategory: TransactionRules.UsesSystemPath(doc), ct);
                    if (checkd.IsFailure)
                    {
                        return checkd;
                    }

                    // A sponsorship payment keeps its sponsorship's fund and category (F5); rev. 2: a settlement keeps its entry's fund
                    // and its settlement category.
                    if ((doc.SponsorshipId is not null || doc.SettlesEntryId is not null) && (checkd.Value!.FundId != doc.FundId || command.CategoryId != doc.CategoryId))
                    {
                        return Result.Failure(TransactionErrors.CategoryMismatch);
                    }

                    Result updateIncomeOrExpenseDraftResult = doc.UpdateIncomeOrExpenseDraft(
                        command.Date, command.Amount, command.AccountId, checkd.Value!.FundId, checkd.Value!.FundKind, command.CategoryId, method,
                        command.SourceSupplierId, command.SourceText, command.PayeeSupplierId, command.PayeeFamilyId, command.PayeeText,
                        command.Reference, command.Notes, command.KitchenId, command.SeasonId);
                    if (updateIncomeOrExpenseDraftResult.IsFailure)
                    {
                        return updateIncomeOrExpenseDraftResult.Error;
                    }

                    break;
                }

            case TransactionType.Transfer:
                {
                    Result<TransferAccounts> checkd = await TransferRules.CheckAsync(
                        db, fundContext, timeProvider, command.Date, command.FromAccountId, command.ToAccountId, method, ct);
                    if (checkd.IsFailure)
                    {
                        return checkd;
                    }

                    TransferAccounts t = checkd.Value!;
                    Result updateTransferDraftResult = doc.UpdateTransferDraft(
                        command.Date, command.Amount, t.From.Id, t.From.FundId, t.From.FundKind, t.To.Id, t.To.FundId, method, command.Reference, command.Notes);
                    if (updateTransferDraftResult.IsFailure)
                    {
                        return updateTransferDraftResult.Error;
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
