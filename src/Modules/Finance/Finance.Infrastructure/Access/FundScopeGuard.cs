using Finance.Contracts;
using Finance.Domain.Errors;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Finance.Infrastructure.Access;

/// <summary>
/// The by-id gate, the <c>KitchenScopeGuard</c> shape: a write path that loads a tracked document, then checks its fund here
/// before doing anything with it. <c>NotFound</c>, never <c>Forbidden</c> - a fund outside scope must be indistinguishable
/// from one that does not exist (D-FIN-19, "route claims 403 → scope 404 → state 409").
/// </summary>
internal static class FundScopeGuard
{
    public static async Task<Result> EnsureFundInScopeAsync(FinanceDbContext db, IFundContext fundContext, Guid fundId, CancellationToken ct)
    {
        bool inScope = fundContext.CanAccess(fundId) && await db.Funds.AnyAsync(f => f.Id == fundId, ct);
        return inScope ? Result.Success() : Result.Failure(FinanceErrors.FundNotFound);
    }
}
