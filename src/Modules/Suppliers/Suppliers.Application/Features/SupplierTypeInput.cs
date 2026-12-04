using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Domain.Errors;
using Suppliers.Domain.Types;
using Suppliers.Infrastructure;

namespace Suppliers.Application.Features;

/// <summary>PNK D13: a supplier write names its type by id, else by code (case-insensitive). A new pick must be an active
/// type; a supplier keeps its current type even after that type was deactivated.</summary>
internal static class SupplierTypeInput
{
    public static async Task<Result<SupplierType>> ResolveAsync(
        SuppliersDbContext db, Guid? typeId, string? code, Guid? currentTypeId, CancellationToken ct)
    {
        SupplierType? type = null;
        if (typeId is { } id && id != Guid.Empty)
        {
            type = await db.SupplierTypes.FirstOrDefaultAsync(t => t.Id == id, ct);
        }
        else if (!string.IsNullOrWhiteSpace(code))
        {
            string key = code.Trim().ToLower();
            type = await db.SupplierTypes.FirstOrDefaultAsync(t => t.Code.ToLower() == key, ct);
        }

        if (type is null)
        {
            return SupplierErrors.TypeNotFound;
        }

        if (!type.IsActive && type.Id != currentTypeId)
        {
            return SupplierErrors.TypeInactive;
        }

        return type;
    }
}
