using Finance.Contracts.Funds;
using Inventory.Domain.Errors;
using SharedKernel;

namespace Inventory.Application.Features.Warehouses;

/// <summary>KPW: every warehouse names the fund that pays for its purchase receipts. A given fund must exist and be active;
/// none given = the current one on an update, else the system fund (Kitchen for a kitchen store, General otherwise).</summary>
internal static class WarehouseFunds
{
    public static async Task<Result<Guid?>> ResolveAsync(
        IFundDirectory funds, Guid? requested, Guid? current, bool isKitchenStore, CancellationToken ct)
    {
        if (requested is { } fundId)
        {
            FundRef? fund = (await funds.GetAsync([fundId], ct)).FirstOrDefault();
            return fund is { IsActive: true } ? fundId : WarehouseErrors.FundInvalid;
        }

        if (current is not null)
        {
            return current;
        }

        SystemFundIds system = await funds.GetSystemFundsAsync(ct);
        return isKitchenStore ? system.Kitchen ?? system.General : system.General;
    }
}
