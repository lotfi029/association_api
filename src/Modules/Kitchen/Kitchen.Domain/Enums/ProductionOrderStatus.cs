namespace Kitchen.Domain.Enums;

/// <summary>D-KIT-19: <see cref="Cancelled"/> is reachable only from <see cref="Draft"/> - once
/// <see cref="Produced"/>, an order is never cancelled or reversed.</summary>
internal enum ProductionOrderStatus : byte
{
    Draft = 1,
    Produced = 2,
    Cancelled = 3,
}
