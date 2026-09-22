namespace Inventory.Domain.Enums;

/// <summary>FR-NED-002. One Time, Weekly, Monthly, Quarterly.</summary>
internal enum NeedFrequency : byte
{
    OneTime = 1,
    Weekly = 2,
    Monthly = 3,
    Quarterly = 4,
}
