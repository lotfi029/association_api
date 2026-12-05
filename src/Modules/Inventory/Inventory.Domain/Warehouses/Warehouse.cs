using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using SharedKernel;

namespace Inventory.Domain.Warehouses;

/// <summary>FR-WHS-001.</summary>
internal sealed class Warehouse : Entity, IAuditable
{
    private Warehouse()
    {
    }

    private Warehouse(string code, string nameAr, WarehouseType warehouseType, string? address, string? notes)
    {
        Code = code;
        NameAr = nameAr;
        WarehouseType = warehouseType;
        Address = address;
        Notes = notes;
    }

    public string Code { get; private set; } = null!;
    public string NameAr { get; private set; } = null!;
    public WarehouseType WarehouseType { get; private set; }
    public string? Address { get; private set; }
    public string? Notes { get; private set; }

    /// <summary>Production without kitchens (D7): the one hidden system warehouse that holds the purchase surplus of
    /// production lines (مخزن المطبخ). Seeded by Inventory, never a line's warehouse, never listed with the others.</summary>
    public bool IsKitchenStore { get; private set; }

    public void MarkKitchenStore() => IsKitchenStore = true;

    /// <summary>D12: the warehouse's category (فئة المخزن). Required; existing warehouses were put in «عام».</summary>
    public Guid CategoryId { get; private set; }

    public void SetCategory(Guid categoryId) => CategoryId = categoryId;

    /// <summary>INV2 D2: a transfer INTO this warehouse waits InTransit until someone here receives it (two-step); off =
    /// a transfer moves stock in one step.</summary>
    public bool RequireReceiving { get; private set; }

    public void SetRequireReceiving(bool value) => RequireReceiving = value;

    /// <summary>KPW: the fund that pays for this warehouse's purchase receipts (Finance's expense draft lands on it).
    /// Nullable in the database for rows the boot fill hasn't reached; the API always sets one. A change affects only
    /// receipts confirmed after it.</summary>
    public Guid? FundId { get; private set; }

    public void SetFund(Guid? fundId) => FundId = fundId;

    public static Result<Warehouse> Create(
        string code, string nameAr, WarehouseType warehouseType, string? address, string? notes)
    {
        if (DomainErrors.Blank(code))
        {
            return DomainErrors.NumberRequired;
        }

        if (DomainErrors.Blank(nameAr))
        {
            return DomainErrors.NameRequired;
        }

        return new Warehouse(code, nameAr, warehouseType, address, notes);
    }

    /// <summary>J (D-6): the code is server-generated and immutable - an update never changes it.</summary>
    public Result Update(string nameAr, WarehouseType warehouseType, string? address, string? notes)
    {
        if (DomainErrors.Blank(nameAr))
        {
            return DomainErrors.NameRequired;
        }

        NameAr = nameAr;
        WarehouseType = warehouseType;
        Address = address;
        Notes = notes;

        return Result.Success();
    }

    public void Deactivate() => SetActive(false);

    public void Activate() => SetActive(true);
}
