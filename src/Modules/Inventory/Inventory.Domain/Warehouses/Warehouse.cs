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

    /// <summary>KS-A1 (S1/D1): set ⇔ this warehouse is a KITCHEN STORE (مخزن المطبخ) of that kitchen -
    /// the same stock engine, excluded from the main inventory's lists by default and managed per the
    /// <c>KitchenStoreManagedFrom</c> setting. The handler only lets it change while the warehouse
    /// holds no stock and no open document.</summary>
    public Guid? KitchenId { get; private set; }

    public bool IsKitchenStore => KitchenId is not null;

    public void LinkToKitchen(Guid? kitchenId) => KitchenId = kitchenId;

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
