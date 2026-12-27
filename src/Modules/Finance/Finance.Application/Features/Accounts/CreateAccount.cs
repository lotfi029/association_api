using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using Finance.Application.Features.Transactions;
using Finance.Contracts;
using Finance.Contracts.Accounts;
using Finance.Domain.Accounts;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using Finance.Infrastructure.Ledger;
using Finance.Infrastructure.Parties;
using FluentValidation;
using Hr.Contracts;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Finance.Application.Features.Accounts;

internal sealed class CreateAccountValidator : AbstractValidator<CreateAccountCommand>
{
    public CreateAccountValidator()
    {
        RuleFor(c => c.NameAr).NotEmpty().MaximumLength(150);
        RuleFor(c => c.Type).Must(t => EnumInput.TryParseDefined(t, out AccountType _)).WithMessage("نوع الحساب يجب أن يكون نقدي (Cash) أو بنكي (Bank).");
        RuleFor(c => c.FundId).NotEmpty().When(c => c.OpeningBalance > 0).WithMessage("اختر الصندوق الذي يخصه الرصيد الافتتاحي.");
        AccountRules.Common(this, c => c.BankName, c => c.BankBranch, c => c.AccountNumber, c => c.Iban, c => c.OpeningBalance, c => c.Notes);
        RuleFor(c => c.BankName).NotEmpty().When(c => c.Type == nameof(AccountType.Bank)).WithMessage("اسم البنك مطلوب للحساب البنكي.");
        RuleFor(c => c.AccountNumber).NotEmpty().When(c => c.Type == nameof(AccountType.Bank)).WithMessage("رقم الحساب مطلوب للحساب البنكي.");
    }
}

/// <summary>
/// Finance.Accounts.Manage. A new cash box or bank account; it carries money of any fund. A starting balance belongs to one fund,
/// in scope (404 otherwise) and active (409 <c>Finance.FundInactive</c>). With an opening balance, the account is saved first and then one <c>Opening</c> ledger row
/// is posted through <see cref="MoneyLedgerEngine"/> - both inside the command's one transaction (R1): a failed post rolls
/// the account back too. The account is not touched after the post (R6). The only active cash box is the main one (<see cref="MainBox"/>).
/// </summary>
internal sealed class CreateAccountHandler(
    FinanceDbContext db, IFundContext fundContext, IEmployeeDirectory employees, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<CreateAccountCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateAccountCommand command, CancellationToken ct = default)
    {
        Guid openingFund = command.FundId ?? await PartyAccounts.GeneralFundIdAsync(db, ct);
        if (command.FundId is not null || command.OpeningBalance > 0)
        {
            Result scope = await FundScopeGuard.EnsureFundInScopeAsync(db, fundContext, openingFund, ct);
            scope = scope.IsFailure ? scope : await PocketRules.CheckOpeningAsync(db, fundContext, openingFund, ct);
            if (scope.IsFailure)
            {
                return Result.Failure<Guid>(scope.Error);
            }
        }

        if (command.OpeningDate > OrganizationCalendar.Today(timeProvider))
        {
            return Result.Failure<Guid>(FinanceErrors.FutureDate);
        }

        AccountType type = EnumInput.TryParseDefined(command.Type, out AccountType t) ? t : AccountType.Cash;
        Guid? custodian = type == AccountType.Cash ? command.CustodianEmployeeId : null;
        if (custodian is Guid custodianId && (await employees.GetAsync([custodianId], ct)).Count == 0)
        {
            return Result.Failure<Guid>(FinanceErrors.CustodianNotFound);
        }

        await MainBox.LockAsync(db, ct);
        string number = await DocumentNumbering.NextAsync(db, "fac", "FAC", ct);
        Result<FinancialAccount> accountResult = FinancialAccount.Create(
            number, command.NameAr.Trim(), type, openingFund, command.BankName, command.BankBranch, command.AccountNumber,
            command.Iban, custodian, command.OpeningBalance, command.OpeningDate, command.Notes).AddTo(db.FinancialAccounts);
        if (accountResult.IsFailure)
        {
            return accountResult.Error;
        }

        FinancialAccount account = accountResult.Value!;
        Result main = await MainBox.MarkIfOnlyAsync(db, fundContext, account, ct);
        if (main.IsFailure)
        {
            return Result.Failure<Guid>(main.Error);
        }

        await db.SaveChangesAsync(ct);

        if (command.OpeningBalance > 0)
        {
            // The fund is the last lock: stopping it at the same moment either finds this money or comes first and is seen here.
            await MoneyLedgerEngine.LockFundsAsync(db, [openingFund], ct);
            if (!await db.Funds.AnyAsync(f => f.Id == openingFund && f.IsActive, ct))
            {
                return Result.Failure<Guid>(FinanceErrors.FundInactive);
            }

            Result posted = await MoneyLedgerEngine.PostAsync(
                db, [new Posting(account.Id, account.FundId, command.OpeningBalance, LedgerEntryType.Opening, null, command.OpeningDate, null)],
                Guid.Parse(currentUser.UserId!), timeProvider.GetUtcNow().UtcDateTime, ct);
            if (posted.IsFailure)
            {
                return Result.Failure<Guid>(posted.Error);
            }

            await PartyLedgerWriter.StageOpeningAsync(
                db, account.FundId, command.OpeningBalance, command.OpeningDate, Guid.Parse(currentUser.UserId!), timeProvider.GetUtcNow().UtcDateTime, ct);
            await db.SaveChangesAsync(ct);
        }

        return Result.Success(account.Id);
    }
}

/// <summary>The field rules create and update share.</summary>
internal static class AccountRules
{
    public const decimal MaxAmount = 100_000_000m;

    public static void Common<T>(
        AbstractValidator<T> v, System.Linq.Expressions.Expression<Func<T, string?>> bankName, System.Linq.Expressions.Expression<Func<T, string?>> bankBranch,
        System.Linq.Expressions.Expression<Func<T, string?>> accountNumber, System.Linq.Expressions.Expression<Func<T, string?>> iban,
        System.Linq.Expressions.Expression<Func<T, decimal>> openingBalance, System.Linq.Expressions.Expression<Func<T, string?>> notes)
    {
        v.RuleFor(bankName).MaximumLength(150);
        v.RuleFor(bankBranch).MaximumLength(150);
        v.RuleFor(accountNumber).MaximumLength(50);
        v.RuleFor(iban).MaximumLength(34);
        v.RuleFor(notes).MaximumLength(500);
        v.RuleFor(openingBalance).GreaterThanOrEqualTo(0).WithMessage("الرصيد الافتتاحي لا يمكن أن يكون سالبًا.");
        v.RuleFor(openingBalance).LessThanOrEqualTo(MaxAmount).WithMessage("الرصيد الافتتاحي لا يتجاوز 100,000,000.");
        v.RuleFor(openingBalance).PrecisionScale(18, 2, true).WithMessage("الرصيد الافتتاحي لا يتجاوز منزلتين عشريتين.");
    }
}
