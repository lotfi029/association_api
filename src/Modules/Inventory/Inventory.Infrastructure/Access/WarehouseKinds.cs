using BuildingBlocks;
using Inventory.Domain.Enums;

namespace Inventory.Infrastructure.Access;

/// <summary>KS-A1 (S2/S3): the <c>kind</c> query parameter - <c>Main</c> (default), <c>Kitchen</c>
/// or <c>All</c>. A missing value means <c>Main</c>; anything else must parse (validators return 400).</summary>
internal static class WarehouseKinds
{
    public const string InvalidMessage = "نوع المخزن غير صالح.";

    public static bool IsValid(string? kind) => string.IsNullOrWhiteSpace(kind) || EnumInput.TryParseDefined<WarehouseKind>(kind, out _);

    public static WarehouseKind Parse(string? kind) =>
        !string.IsNullOrWhiteSpace(kind) && EnumInput.TryParseDefined(kind, out WarehouseKind parsed) ? parsed : WarehouseKind.Main;
}
