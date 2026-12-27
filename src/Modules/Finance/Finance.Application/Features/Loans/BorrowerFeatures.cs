using Beneficiaries.Contracts;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Persistence;
using BuildingBlocks.Validation;
using Finance.Contracts;
using Finance.Contracts.Loans;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Domain.Loans;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Finance.Application.Features.Loans;

// Rev. 2 L2 - borrowers «المستفيدون» (SR-5.6). A borrower is not money and has no fund, so the borrower table is not
// fund-scoped (plan §4); every route needs Finance.Loans.View, and the loan counts shown with a borrower go through
// ApplyFundScope. The national ID is 14 digits and unique per person (409 Loan.NationalIdTaken names the existing one).

internal static class BorrowerInput
{
    public static void Rules<T>(
        AbstractValidator<T> v, System.Linq.Expressions.Expression<Func<T, string>> fullName,
        System.Linq.Expressions.Expression<Func<T, string>> nationalId, System.Linq.Expressions.Expression<Func<T, string?>> phone,
        System.Linq.Expressions.Expression<Func<T, Guid>> centerId, System.Linq.Expressions.Expression<Func<T, Guid>> villageId,
        System.Linq.Expressions.Expression<Func<T, string?>> notes)
    {
        v.RuleFor(fullName).NotEmpty().WithMessage("اسم المستفيد مطلوب.").MaximumLength(150).WithMessage("الاسم حتى 150 حرفًا.");
        v.RuleFor(nationalId).Must(LoanMath.IsNationalId).WithMessage("الرقم القومي 14 رقمًا بالضبط.");
        v.RuleFor(phone).MaximumLength(20).WithMessage("رقم الهاتف حتى 20 حرفًا.");
        v.RuleFor(centerId).NotEmpty().WithMessage("المركز مطلوب.");
        v.RuleFor(villageId).NotEmpty().WithMessage("القرية مطلوبة.");
        v.RuleFor(notes).MaximumLength(500);
    }
}

internal sealed class CreateBorrowerValidator : AbstractValidator<CreateBorrowerCommand>
{
    public CreateBorrowerValidator() =>
        BorrowerInput.Rules(this, c => c.FullName, c => c.NationalId, c => c.Phone, c => c.CenterId, c => c.VillageId, c => c.Notes);
}

internal sealed class UpdateBorrowerValidator : AbstractValidator<UpdateBorrowerCommand>
{
    public UpdateBorrowerValidator() =>
        BorrowerInput.Rules(this, c => c.FullName, c => c.NationalId, c => c.Phone, c => c.CenterId, c => c.VillageId, c => c.Notes);
}

internal sealed class GetBorrowersPagingValidator : AbstractValidator<GetBorrowersQuery>
{
    public GetBorrowersPagingValidator()
    {
        this.ApplyOptionalPagingRules(q => q.Page, q => q.PageSize);
        RuleFor(q => q.Search).MaximumLength(100);
    }
}

/// <summary>Creates a borrower - used by <c>POST /borrowers</c> and by loan registration with a new borrower inline.</summary>
internal static class BorrowerRules
{
    public static async Task<Result<Borrower>> CreateAsync(
        FinanceDbContext db, IFamilyDirectory beneficiaries, string fullName, string nationalId, string? phone, Guid centerId,
        Guid villageId, Guid? beneficiaryId, string? notes, CancellationToken ct)
    {
        Guid? existing = await db.Borrowers.Where(b => b.NationalId == nationalId).Select(b => (Guid?)b.Id).FirstOrDefaultAsync(ct);
        if (existing is Guid id)
        {
            return Result.Failure<Borrower>(LoanErrors.NationalIdTaken(id));
        }

        Result village = await LoanSetupRules.VillageInCenterAsync(db, centerId, villageId, ct);
        if (village.IsFailure)
        {
            return Result.Failure<Borrower>(village.Error);
        }

        Result linked = await LinkedBeneficiaryAsync(db, beneficiaries, beneficiaryId, ct);
        if (linked.IsFailure)
        {
            return Result.Failure<Borrower>(linked.Error);
        }

        Result<Borrower> borrowerResult = Borrower.Create(fullName.Trim(), nationalId, phone?.Trim(), centerId, villageId, beneficiaryId, notes?.Trim()).AddTo(db.Borrowers);
        if (borrowerResult.IsFailure)
        {
            return borrowerResult.Error;
        }

        Borrower borrower = borrowerResult.Value!;
        return Result.Success(borrower);
    }

    /// <summary>BS-A4: a borrower's linked beneficiary (optional) goes through the link guard - it exists (404
    /// <c>Finance.BeneficiaryNotFound</c>; there was no check at all before), it is active (409
    /// <c>Finance.BeneficiaryInactive</c>), and a concurrent delete can't slip in.</summary>
    public static async Task<Result> LinkedBeneficiaryAsync(FinanceDbContext db, IFamilyDirectory beneficiaries, Guid? beneficiaryId, CancellationToken ct)
    {
        if (beneficiaryId is not Guid id)
        {
            return Result.Success();
        }

        return await FamilyLinkGuard.CheckAsync(db, beneficiaries, id, ct) switch
        {
            FamilyLinkState.NotFound => Result.Failure(TransactionErrors.BeneficiaryNotFound),
            FamilyLinkState.Inactive => Result.Failure(TransactionErrors.BeneficiaryInactive),
            _ => Result.Success(),
        };
    }
}

internal sealed class CreateBorrowerHandler(FinanceDbContext db, IFamilyDirectory beneficiaries) : ICommandHandler<CreateBorrowerCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateBorrowerCommand command, CancellationToken ct = default)
    {
        Result<Borrower> created = await BorrowerRules.CreateAsync(
            db, beneficiaries, command.FullName, command.NationalId, command.Phone, command.CenterId, command.VillageId, command.FamilyId,
            command.Notes, ct);
        if (created.IsFailure)
        {
            return Result.Failure<Guid>(created.Error);
        }

        await db.SaveChangesAsync(ct);
        return Result.Success(created.Value!.Id);
    }
}

internal sealed class UpdateBorrowerHandler(FinanceDbContext db, IFamilyDirectory beneficiaries) : ICommandHandler<UpdateBorrowerCommand>
{
    public async Task<Result> HandleAsync(UpdateBorrowerCommand command, CancellationToken ct = default)
    {
        Borrower? borrower = await db.Borrowers.FirstOrDefaultAsync(b => b.Id == command.Id, ct);
        if (borrower is null)
        {
            return Result.Failure(LoanErrors.BorrowerNotFound);
        }

        Guid? other = await db.Borrowers.Where(b => b.Id != borrower.Id && b.NationalId == command.NationalId).Select(b => (Guid?)b.Id).FirstOrDefaultAsync(ct);
        if (other is Guid id)
        {
            return Result.Failure(LoanErrors.NationalIdTaken(id));
        }

        if (borrower.CenterId != command.CenterId || borrower.VillageId != command.VillageId)
        {
            Result village = await LoanSetupRules.VillageInCenterAsync(db, command.CenterId, command.VillageId, ct);
            if (village.IsFailure)
            {
                return village;
            }
        }

        // BS-A4: a CHANGED linked beneficiary goes through the link guard; an unchanged one stays as it is.
        if (command.FamilyId != borrower.FamilyId)
        {
            Result linked = await BorrowerRules.LinkedBeneficiaryAsync(db, beneficiaries, command.FamilyId, ct);
            if (linked.IsFailure)
            {
                return linked;
            }
        }

        Result updateResult = borrower.Update(command.FullName.Trim(), command.NationalId, command.Phone?.Trim(), command.CenterId, command.VillageId,
            command.FamilyId, command.Notes?.Trim());
        if (updateResult.IsFailure)
        {
            return updateResult.Error;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class SetBorrowerActiveHandler(FinanceDbContext db) : ICommandHandler<SetBorrowerActiveCommand>
{
    public async Task<Result> HandleAsync(SetBorrowerActiveCommand command, CancellationToken ct = default)
    {
        Borrower? borrower = await db.Borrowers.FirstOrDefaultAsync(b => b.Id == command.Id, ct);
        if (borrower is null)
        {
            return Result.Failure(LoanErrors.BorrowerNotFound);
        }

        borrower.SetActiveState(command.IsActive);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class GetBorrowersHandler(FinanceDbContext db, IFundContext fundContext) : IQueryHandler<GetBorrowersQuery, IReadOnlyList<BorrowerItem>>
{
    public async Task<Result<IReadOnlyList<BorrowerItem>>> HandleAsync(GetBorrowersQuery query, CancellationToken ct = default)
    {
        string? pattern = LikePattern.Contains(query.Search);
        IQueryable<Borrower> borrowers = db.Borrowers
            .Where(b => query.IncludeInactive || b.IsActive)
            .Where(b => query.CenterId == null || b.CenterId == query.CenterId)
            .Where(b => query.VillageId == null || b.VillageId == query.VillageId)
            .Where(b => pattern == null
                || EF.Functions.ILike(b.FullName, pattern, LikePattern.EscapeChar)
                || EF.Functions.ILike(b.NationalId, pattern, LikePattern.EscapeChar)
                || b.Phone != null && EF.Functions.ILike(b.Phone, pattern, LikePattern.EscapeChar));
        return Result.Success<IReadOnlyList<BorrowerItem>>(await BorrowerReads.Query(db, fundContext, borrowers).ToPagedListAsync(query.Page, query.PageSize, ct));
    }
}

/// <summary>A borrower row with its names and its loan counts (over the loans in the caller's funds).</summary>
internal static class BorrowerReads
{
    public static IQueryable<BorrowerItem> Query(FinanceDbContext db, IFundContext fundContext, IQueryable<Borrower> borrowers)
    {
        IQueryable<Loan> loans = db.Loans.AsNoTracking().ApplyFundScope(fundContext);
        return borrowers.AsNoTracking()
            .Join(db.LoanCenters, b => b.CenterId, c => c.Id, (b, c) => new { b, Center = c.NameAr })
            .Join(db.LoanVillages, x => x.b.VillageId, v => v.Id, (x, v) => new { x.b, x.Center, Village = v.NameAr })
            .OrderBy(x => x.b.FullName).ThenBy(x => x.b.Id)
            .Select(x => new BorrowerItem(
                x.b.Id, x.b.FullName, x.b.NationalId, x.b.Phone, x.b.CenterId, x.Center, x.b.VillageId, x.Village, x.b.FamilyId,
                x.b.Notes, x.b.IsActive,
                loans.Count(l => l.BorrowerId == x.b.Id),
                loans.Count(l => l.BorrowerId == x.b.Id && (l.Status == LoanStatus.Active || l.Status == LoanStatus.PayoutPending))));
    }
}

// ---------------- the loans officer's lookups ----------------

/// <summary>Active accounts of the active loan fund, in the caller's scope - the loans officer never needs
/// <c>Accounts.View</c> (plan §4). An officer with no FundAccess to the loan fund gets an empty list.</summary>
internal sealed class GetLoanAccountLookupHandler(FinanceDbContext db, IFundContext fundContext)
    : IQueryHandler<GetLoanAccountLookupQuery, IReadOnlyList<LoanAccountLookupItem>>
{
    public async Task<Result<IReadOnlyList<LoanAccountLookupItem>>> HandleAsync(GetLoanAccountLookupQuery query, CancellationToken ct = default) =>
        Result.Success<IReadOnlyList<LoanAccountLookupItem>>(await db.FinancialAccounts.AsNoTracking().ApplyFundScope(fundContext)
            .Where(a => a.IsActive)
            .Join(db.Funds.Where(f => f.Kind == FundKind.Loan && f.IsActive), a => a.FundId, f => f.Id, (a, f) => a)
            .OrderByDescending(a => a.IsMain).ThenBy(a => a.Number)
            .Select(a => new LoanAccountLookupItem(a.Id, a.Number, a.NameAr, a.Type.ToString(), a.IsMain))
            .ToListAsync(ct));
}

internal sealed class GetLoanProductLookupHandler(FinanceDbContext db) : IQueryHandler<GetLoanProductLookupQuery, IReadOnlyList<LoanProductLookupItem>>
{
    public async Task<Result<IReadOnlyList<LoanProductLookupItem>>> HandleAsync(GetLoanProductLookupQuery query, CancellationToken ct = default) =>
        Result.Success<IReadOnlyList<LoanProductLookupItem>>(await db.LoanProducts.AsNoTracking()
            .Where(p => p.IsActive)
            .OrderBy(p => p.NameAr).ThenBy(p => p.Id)
            .Select(p => new LoanProductLookupItem(p.Id, p.NameAr, p.Amount, p.DiscountRate, p.Months, p.NetDue, p.Installment, p.LastInstallment))
            .ToListAsync(ct));
}
