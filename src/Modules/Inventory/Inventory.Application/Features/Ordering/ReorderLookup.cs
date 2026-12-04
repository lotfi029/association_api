using BuildingBlocks.Messaging;
using Inventory.Contracts.Ordering;
using Inventory.Domain.Errors;
using Inventory.Domain.Items;
using Inventory.Domain.Lookups;
using Inventory.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Ordering;

/// <summary>J (D-7): applies a new display order to rows of one lookup scope in the command's one transaction. The rows not
/// named keep their order; the deferred unique constraint checks the final state at commit.</summary>
internal sealed class ReorderLookupHandler(InventoryDbContext db) : ICommandHandler<ReorderLookupCommand>
{
    public async Task<Result> HandleAsync(ReorderLookupCommand command, CancellationToken ct = default)
    {
        Result shape = LookupOrder.CheckPayload(command.Items);
        if (shape.IsFailure)
        {
            return shape;
        }

        var wanted = command.Items.ToDictionary(i => i.Id, i => i.SortOrder);
        List<Guid> ids = [.. wanted.Keys];
        switch (command.Lookup)
        {
            case "Units":
                {
                    await LookupOrder.LockAsync(db, LookupOrder.UnitsKey, ct);
                    List<UnitOfMeasure> rows = await db.UnitsOfMeasure.Where(u => ids.Contains(u.Id)).ToListAsync(ct);
                    if (rows.Count != ids.Count)
                    {
                        return LookupErrors.ReorderScope;
                    }

                    foreach (UnitOfMeasure? row in rows)
                    {
                        row.SetSortOrder(wanted[row.Id]);
                    }

                    break;
                }

            case "ItemGroups":
                {
                    await LookupOrder.LockAsync(db, LookupOrder.GroupsKey, ct);
                    List<ItemGroup> rows = await db.ItemGroups.Where(g => ids.Contains(g.Id)).ToListAsync(ct);
                    if (rows.Count != ids.Count || rows.Select(g => g.ParentId).Distinct().Count() != 1)
                    {
                        return LookupErrors.ReorderScope;
                    }

                    foreach (ItemGroup? row in rows)
                    {
                        row.SetSortOrder(wanted[row.Id]);
                    }

                    break;
                }

            case "ItemAttributes":
                {
                    await LookupOrder.LockAsync(db, LookupOrder.AttributesKey, ct);
                    List<ItemAttribute> rows = await db.ItemAttributes.Where(a => ids.Contains(a.Id)).ToListAsync(ct);
                    if (rows.Count != ids.Count)
                    {
                        return LookupErrors.ReorderScope;
                    }

                    foreach (ItemAttribute? row in rows)
                    {
                        row.SetSortOrder(wanted[row.Id]);
                    }

                    break;
                }

            case "AttributeValues":
                {
                    await LookupOrder.LockAsync(db, LookupOrder.AttributeValuesKey, ct);
                    List<ItemAttributeValue> rows = await db.ItemAttributeValues.Where(v => ids.Contains(v.Id)).ToListAsync(ct);
                    if (rows.Count != ids.Count || rows.Any(v => v.AttributeId != command.ScopeId))
                    {
                        return LookupErrors.ReorderScope;
                    }

                    foreach (ItemAttributeValue? row in rows)
                    {
                        row.SetSortOrder(wanted[row.Id]);
                    }

                    break;
                }

            case "WarehouseCategories":
                {
                    await LookupOrder.LockAsync(db, LookupOrder.WarehouseCategoriesKey, ct);
                    List<Domain.Warehouses.WarehouseCategory> rows = await db.WarehouseCategories.Where(c => ids.Contains(c.Id)).ToListAsync(ct);
                    if (rows.Count != ids.Count)
                    {
                        return LookupErrors.ReorderScope;
                    }

                    foreach (Domain.Warehouses.WarehouseCategory row in rows)
                    {
                        Result set = row.SetSortOrder(wanted[row.Id]);
                        if (set.IsFailure)
                        {
                            return set;
                        }
                    }

                    break;
                }

            default:
                return Error.Unexpected($"Unknown lookup {command.Lookup}.");
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
