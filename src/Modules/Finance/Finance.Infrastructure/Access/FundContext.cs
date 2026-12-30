using BuildingBlocks;
using Finance.Contracts;

namespace Finance.Infrastructure.Access;

/// <summary><see cref="IFundContext"/>'s implementation - the <c>KitchenContext</c> shape: the access rows are read with
/// one synchronous EF call the first time they are needed and cached for the request; <see cref="HasAllFunds"/> is a
/// permission check with no database read.</summary>
internal sealed class FundContext(FinanceDbContext db, ICurrentUser currentUser) : IFundContext
{
    private List<Guid>? _accessibleFundIds;

    public IReadOnlyCollection<Guid> AccessibleFundIds => _accessibleFundIds ??= Load();

    public bool HasAllFunds => currentUser.HasPermission(FinancePermissions.Funds.AllFunds);

    public bool CanAccess(Guid fundId) => HasAllFunds || AccessibleFundIds.Contains(fundId);

    public bool CanSeeMoney(Guid fundId) => currentUser.HasPermission(FinancePermissions.Transactions.View) && CanAccess(fundId);

    public bool CanTakeFromPockets => currentUser.HasPermission(FinancePermissions.Funds.AllowNegative);

    private List<Guid> Load() =>
        Guid.TryParse(currentUser.UserId, out Guid employeeId) ? [.. FundGrants.Of(db, [employeeId]).AsEnumerable().Select(g => g.FundId)] : [];
}
