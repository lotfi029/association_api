using Inventory.Domain.Errors;
using SharedKernel;

namespace Inventory.Domain.Warehouses;

/// <summary>D12: a warehouse category (فئة المخزن). Server code <c>WC-0001</c>, a unique display order, an active flag and
/// <see cref="OutsideMainStock"/> («خارج المخزون الرئيسي»): a warehouse in such a category is left out of the main inventory
/// lists and totals by default. The seeded «عام» (<see cref="GeneralCode"/>) is the default and can't be deactivated.</summary>
internal sealed class WarehouseCategory : Entity, IAuditable
{
    public const string GeneralCode = "WC-0001";

    private WarehouseCategory()
    {
    }

    private WarehouseCategory(string code, string nameAr, bool outsideMainStock, string? notes)
    {
        Code = code;
        NameAr = nameAr;
        OutsideMainStock = outsideMainStock;
        Notes = notes;
    }

    public string Code { get; private set; } = null!;
    public string NameAr { get; private set; } = null!;
    public bool OutsideMainStock { get; private set; }
    public string? Notes { get; private set; }
    public int SortOrder { get; private set; }

    public bool IsGeneral => Code == GeneralCode;

    public static Result<WarehouseCategory> Create(string code, string nameAr, bool outsideMainStock, string? notes)
    {
        if (DomainErrors.Blank(code))
        {
            return DomainErrors.NumberRequired;
        }

        return DomainErrors.Blank(nameAr) ? DomainErrors.NameRequired : new WarehouseCategory(code, nameAr.Trim(), outsideMainStock, notes);
    }

    public Result Update(string nameAr, bool outsideMainStock, string? notes)
    {
        if (DomainErrors.Blank(nameAr))
        {
            return DomainErrors.NameRequired;
        }

        NameAr = nameAr.Trim();
        OutsideMainStock = outsideMainStock;
        Notes = notes;
        return Result.Success();
    }

    public Result SetSortOrder(int sortOrder)
    {
        if (sortOrder < 1)
        {
            return DomainErrors.ValueOutOfRange;
        }

        SortOrder = sortOrder;
        return Result.Success();
    }

    public void Deactivate() => SetActive(false);

    public void Activate() => SetActive(true);
}
