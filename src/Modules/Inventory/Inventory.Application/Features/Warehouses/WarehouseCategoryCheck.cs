using Inventory.Domain.Errors;
using Inventory.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Warehouses;

/// <summary>D12: the category must exist, and be active unless the warehouse already has it.</summary>
internal static class WarehouseCategoryCheck
{
    public static async Task<Result> RunAsync(InventoryDbContext db, Guid categoryId, Guid? current, CancellationToken ct)
    {
        bool? active = await db.WarehouseCategories.Where(c => c.Id == categoryId).Select(c => (bool?)c.IsActive).FirstOrDefaultAsync(ct);
        return active == true || active == false && categoryId == current ? Result.Success() : Result.Failure(WarehouseErrors.CategoryInvalid);
    }
}
