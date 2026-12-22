using Beneficiaries.Contracts.Needs;
using Beneficiaries.Infrastructure.Needs;
using BuildingBlocks.Messaging;
using Finance.Contracts.Funds;
using Inventory.Contracts;
using SharedKernel;

namespace Beneficiaries.Application.Features.Needs;

internal sealed class GetNeedDefaultsHandler(NeedSources sources) : IQueryHandler<GetNeedDefaultsQuery, NeedDefaults>
{
    public async Task<Result<NeedDefaults>> HandleAsync(GetNeedDefaultsQuery query, CancellationToken ct = default)
    {
        WarehouseRef? warehouse = await sources.Warehouses.GetNeedsDefaultAsync(ct);
        AccountRef? account = await sources.Accounts.GetNeedsDefaultAsync(ct);
        ExpenseCategoryRef? category = await sources.ExpenseCategories.GetNeedsDefaultAsync(ct);
        return new NeedDefaults(warehouse?.Id, warehouse?.NameAr, account?.Id, account?.NameAr, category?.Id, category?.NameAr);
    }
}
