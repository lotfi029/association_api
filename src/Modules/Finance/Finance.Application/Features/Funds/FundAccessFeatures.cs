using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using Finance.Contracts;
using Finance.Contracts.Funds;
using Finance.Domain.Errors;
using Finance.Domain.Funds;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using FluentValidation;
using Hr.Contracts;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Finance.Application.Features.Funds;

/// <summary>Finance.Funds.AssignAccess. The employees who can see and operate this fund without <c>AllFunds</c>
/// (D-FIN-19), named through <see cref="IEmployeeDirectory"/> in one batch call.</summary>
internal sealed class GetFundAccessHandler(FinanceDbContext db, IFundContext fundContext, IEmployeeDirectory employees)
    : IQueryHandler<GetFundAccessQuery, IReadOnlyList<FundAccessItem>>
{
    public async Task<Result<IReadOnlyList<FundAccessItem>>> HandleAsync(GetFundAccessQuery query, CancellationToken ct = default)
    {
        Result scope = await FundScopeGuard.EnsureFundInScopeAsync(db, fundContext, query.FundId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<IReadOnlyList<FundAccessItem>>(scope.Error);
        }

        List<FundAccess> rows = await db.FundAccess.AsNoTracking().Where(a => a.FundId == query.FundId).ToListAsync(ct);
        var names = (await employees.GetAsync([.. rows.Select(r => r.EmployeeId)], ct)).ToDictionary(e => e.Id);

        return Result.Success<IReadOnlyList<FundAccessItem>>([.. rows
            .Select(r => names.TryGetValue(r.EmployeeId, out EmployeeDirectoryRef? e)
                ? new FundAccessItem(r.EmployeeId, e.EmployeeNumber, e.FullNameAr, e.IsActive, r.GrantedBy, r.GrantedAtUtc)
                : new FundAccessItem(r.EmployeeId, string.Empty, string.Empty, false, r.GrantedBy, r.GrantedAtUtc))
            .OrderBy(i => i.EmployeeNumber)]);
    }
}

internal sealed class SetFundAccessValidator : AbstractValidator<SetFundAccessCommand>
{
    public SetFundAccessValidator()
    {
        RuleFor(c => c.EmployeeIds).NotNull();
        RuleFor(c => c.EmployeeIds).Must(ids => ids is null || ids.Count <= 500).WithMessage("لا يمكن تحديد أكثر من 500 موظف.");
        RuleForEach(c => c.EmployeeIds).NotEqual(Guid.Empty).WithMessage("معرّف الموظف غير صالح.");
    }
}

/// <summary>Finance.Funds.AssignAccess. Replaces the fund's access list: rows no longer listed are removed (an access row is
/// a grant, not a business fact - the same as a Kitchen staff removal), new ones are added. Every id must be an existing
/// employee (<see cref="IEmployeeDirectory"/>), else 404 <c>Finance.EmployeeNotFound</c>. The change reaches a user's scope
/// on their next request (the context reads the rows per request); no token refresh is needed.</summary>
internal sealed class SetFundAccessHandler(FinanceDbContext db, IFundContext fundContext, IEmployeeDirectory employees, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<SetFundAccessCommand>
{
    public async Task<Result> HandleAsync(SetFundAccessCommand command, CancellationToken ct = default)
    {
        Result scope = await FundScopeGuard.EnsureFundInScopeAsync(db, fundContext, command.FundId, ct);
        if (scope.IsFailure)
        {
            return scope;
        }

        // A pocket has no list of its own: whoever may use its fund may use it.
        if (await db.Funds.ApplyFundScope(fundContext).AnyAsync(f => f.Id == command.FundId && f.ParentFundId != null, ct))
        {
            return Result.Failure(FinanceErrors.PocketSettings);
        }

        HashSet<Guid> wanted = [.. command.EmployeeIds];
        IReadOnlyList<EmployeeDirectoryRef> known = await employees.GetAsync([.. wanted], ct);
        if (known.Count != wanted.Count)
        {
            return Result.Failure(FinanceErrors.EmployeeNotFound);
        }

        List<FundAccess> current = await db.FundAccess.Where(a => a.FundId == command.FundId).ToListAsync(ct);
        db.FundAccess.RemoveRange(current.Where(a => !wanted.Contains(a.EmployeeId)));

        var grantedBy = Guid.Parse(currentUser.UserId!);
        DateTime now = timeProvider.GetUtcNow().UtcDateTime;
        foreach (Guid employeeId in wanted.Where(id => current.All(a => a.EmployeeId != id)))
        {
            Result<FundAccess> grant = FundAccess.Grant(command.FundId, employeeId, grantedBy, now).AddTo(db.FundAccess);
            if (grant.IsFailure)
            {
                return grant.Error;
            }

        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
