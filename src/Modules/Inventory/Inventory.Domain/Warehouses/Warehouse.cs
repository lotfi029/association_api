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

    public static Warehouse Create(string code, string nameAr, string? nameEn, WarehouseType warehouseType, string? address, string? notes)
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
