using BuildingBlocks;
using BuildingBlocks.Messaging;
using Finance.Contracts;
using Finance.Contracts.Transactions;
using Finance.Domain.Enums;
using Finance.Domain.Transactions;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using FluentValidation;
using SharedKernel;

namespace Finance.Application.Features.Transactions;

/// <summary>Shared input rules of a money document (D-FIN-6: an amount &gt; 0, ≤ 100,000,000, 2 decimals).</summary>
internal static class TransactionInput
{
    public const decimal MaxAmount = FinancialTransaction.MaxAmount;

    public static bool MethodIsValid(string? method) => method is null || EnumInput.TryParseDefined(method, out PaymentMethod _);

    public static PaymentMethod? Method(string? method) =>
        method is not null && EnumInput.TryParseDefined(method, out PaymentMethod m) ? m : null;

    public static void Amount<T>(AbstractValidator<T> v, System.Linq.Expressions.Expression<Func<T, decimal>> amount)
    {
        v.RuleFor(amount).GreaterThan(0).WithMessage("المبلغ يجب أن يكون أكبر من صفر.");
        v.RuleFor(amount).LessThanOrEqualTo(MaxAmount).WithMessage("المبلغ لا يتجاوز 100,000,000.");
        v.RuleFor(amount).PrecisionScale(18, 2, true).WithMessage("المبلغ لا يتجاوز منزلتين عشريتين.");
    }

    public static void Texts<T>(
        AbstractValidator<T> v, System.Linq.Expressions.Expression<Func<T, string?>> method, System.Linq.Expressions.Expression<Func<T, string?>> reference,
        System.Linq.Expressions.Expression<Func<T, string?>> notes)
    {
        v.RuleFor(method).Must(MethodIsValid).WithMessage("طريقة الدفع يجب أن تكون Cash أو BankTransfer أو Cheque أو Card أو MobileWallet.");
        v.RuleFor(reference).MaximumLength(100);
        v.RuleFor(notes).MaximumLength(1000);
    }
}

internal sealed class CreateIncomeValidator : AbstractValidator<CreateIncomeCommand>
{
    public CreateIncomeValidator()
    {
        TransactionInput.Amount(this, c => c.Amount);
        TransactionInput.Texts(this, c => c.PaymentMethod, c => c.Reference, c => c.Notes);
        RuleFor(c => c.AccountId).NotEmpty();
        RuleFor(c => c.CategoryId).NotEmpty();
        RuleFor(c => c.SourceText).MaximumLength(200);
    }
}

/// <summary>Finance.Transactions.Create. A Draft income (FR-10..13). Every rule of <see cref="TransactionRules"/> is
/// checked now, so a bad draft is refused at once; submit checks again. The «كفالات» category is reserved: a sponsorship
/// payment is recorded on the sponsorship (F5), never as a plain income.</summary>
internal sealed class CreateIncomeHandler(
    FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider timeProvider,
    Suppliers.Contracts.ISupplierDirectory suppliers, Beneficiaries.Contracts.IBeneficiaryDirectory beneficiaries,
    Kitchen.Contracts.IKitchenDirectory kitchens, Kitchen.Contracts.IKitchenSeasonReader seasons)
    : ICommandHandler<CreateIncomeCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateIncomeCommand command, CancellationToken ct = default)
    {
        PaymentMethod? method = TransactionInput.Method(command.PaymentMethod);
        Result<ResolvedAccount> checkd = await TransactionRules.CheckIncomeOrExpenseAsync(
            db, fundContext, timeProvider, new TransactionRefs(suppliers, beneficiaries, kitchens, seasons), TransactionType.Income,
            command.Date, command.AccountId, command.CategoryId, method, command.SourceSupplierId, null, null,
            command.KitchenId, command.SeasonId, allowReservedCategory: false, ct);
        if (checkd.IsFailure)
        {
            return Result.Failure<Guid>(checkd.Error);
        }

        // The new document's fund is the account's - checked explicitly, the gate every money write names (AMS0002).
        Result scope = await FundScopeGuard.EnsureFundInScopeAsync(db, fundContext, checkd.Value!.FundId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<Guid>(scope.Error);
        }

        string number = await DocumentNumbering.NextAsync(db, "inc", "INC", ct);
        var income = FinancialTransaction.NewIncome(
            number, command.Date, command.Amount, command.AccountId, checkd.Value!.FundId, checkd.Value!.FundKind, command.CategoryId, method,
            command.SourceSupplierId, command.SourceText, command.Reference, command.Notes, command.KitchenId, command.SeasonId,
            sponsorshipId: null, Guid.Parse(currentUser.UserId!));
        db.FinancialTransactions.Add(income);
        await db.SaveChangesAsync(ct);
        return Result.Success(income.Id);
    }
}

internal sealed class CreateExpenseValidator : AbstractValidator<CreateExpenseCommand>
{
    public CreateExpenseValidator()
    {
        TransactionInput.Amount(this, c => c.Amount);
        TransactionInput.Texts(this, c => c.PaymentMethod, c => c.Reference, c => c.Notes);
        RuleFor(c => c.AccountId).NotEmpty();
        RuleFor(c => c.CategoryId).NotEmpty();
        RuleFor(c => c.PayeeText).MaximumLength(200);
        RuleFor(c => c).Must(c => c.PayeeSupplierId is null || c.PayeeBeneficiaryId is null)
            .WithMessage("اختر المستفيد من الصرف: مورد أو مستفيد، وليس الاثنين.");
    }
}

/// <summary>Finance.Transactions.Create. A Draft expense (FR-14..17): the payee is a supplier, a beneficiary or free text.
/// The balance is not checked here - submit reserves it, approval enforces it.</summary>
internal sealed class CreateExpenseHandler(
    FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider timeProvider,
    Suppliers.Contracts.ISupplierDirectory suppliers, Beneficiaries.Contracts.IBeneficiaryDirectory beneficiaries,
    Kitchen.Contracts.IKitchenDirectory kitchens, Kitchen.Contracts.IKitchenSeasonReader seasons)
    : ICommandHandler<CreateExpenseCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateExpenseCommand command, CancellationToken ct = default)
    {
        PaymentMethod? method = TransactionInput.Method(command.PaymentMethod);
        Result<ResolvedAccount> checkd = await TransactionRules.CheckIncomeOrExpenseAsync(
            db, fundContext, timeProvider, new TransactionRefs(suppliers, beneficiaries, kitchens, seasons), TransactionType.Expense,
            command.Date, command.AccountId, command.CategoryId, method, null, command.PayeeSupplierId, command.PayeeBeneficiaryId,
            command.KitchenId, command.SeasonId, allowReservedCategory: false, ct);
        if (checkd.IsFailure)
        {
            return Result.Failure<Guid>(checkd.Error);
        }

        // The new document's fund is the account's - checked explicitly, the gate every money write names (AMS0002).
        Result scope = await FundScopeGuard.EnsureFundInScopeAsync(db, fundContext, checkd.Value!.FundId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<Guid>(scope.Error);
        }

        string number = await DocumentNumbering.NextAsync(db, "exp", "EXP", ct);
        var expense = FinancialTransaction.NewExpense(
            number, command.Date, command.Amount, command.AccountId, checkd.Value!.FundId, checkd.Value!.FundKind, command.CategoryId, method,
            command.PayeeSupplierId, command.PayeeBeneficiaryId, command.PayeeText, command.Reference, command.Notes,
            command.KitchenId, command.SeasonId, sponsorshipId: null, command.ProductionOrderId, Guid.Parse(currentUser.UserId!));
        db.FinancialTransactions.Add(expense);
        await db.SaveChangesAsync(ct);
        return Result.Success(expense.Id);
    }
}
