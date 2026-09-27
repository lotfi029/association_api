using Inventory.Domain.Enums;
using SharedKernel;

namespace Inventory.Domain.Warehouses;

/// <summary>FR-WHS-001.</summary>
internal sealed class Warehouse : Entity, IAuditable
{
    private Warehouse()
    {
    }

    private Warehouse(string code, string nameAr, string? nameEn, WarehouseType warehouseType, string? address, string? notes)
    {
        Code = code;
        NameAr = nameAr;
        NameEn = nameEn;
        WarehouseType = warehouseType;
        Address = address;
        Notes = notes;
    }

    public string Code { get; private set; } = null!;
    public string NameAr { get; private set; } = null!;
    public string? NameEn { get; private set; }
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

    public static Warehouse Create(
        string code, string nameAr, string? nameEn, WarehouseType warehouseType, string? address, string? notes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        ArgumentException.ThrowIfNullOrWhiteSpace(nameAr);
        return new Warehouse(code, nameAr, nameEn, warehouseType, address, notes);
    }

    public void Update(string code, string nameAr, string? nameEn, WarehouseType warehouseType, string? address, string? notes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        ArgumentException.ThrowIfNullOrWhiteSpace(nameAr);
        Code = code;
        NameAr = nameAr;
        NameEn = nameEn;
        WarehouseType = warehouseType;
        Address = address;
        Notes = notes;
    }

    public void Deactivate() => SetActive(false);

    public void Activate() => SetActive(true);
}
