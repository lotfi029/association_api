using Finance.Contracts.Funds;
using Inventory.Domain.Errors;
using Inventory.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Warehouses;

/// <summary>KPW: every warehouse names the fund that pays for its purchase receipts. A given fund must exist and be active;
/// none given = the current one on an update, else the General fund (D12).</summary>
internal static class WarehouseFunds
{
    public static async Task<Result<Guid?>> ResolveAsync(
        IFundDirectory funds, Guid? requested, Guid? current, CancellationToken ct)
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
        return system.General;
    }

    /// <summary>D12: the category must exist, and be active unless the warehouse already has it.</summary>
    public static async Task<Result> CheckCategoryAsync(InventoryDbContext db, Guid categoryId, Guid? current, CancellationToken ct)
    {
        bool? active = await db.WarehouseCategories.Where(c => c.Id == categoryId).Select(c => (bool?)c.IsActive).FirstOrDefaultAsync(ct);
        return active == true || active == false && categoryId == current ? Result.Success() : Result.Failure(WarehouseErrors.CategoryInvalid);
    }
}
