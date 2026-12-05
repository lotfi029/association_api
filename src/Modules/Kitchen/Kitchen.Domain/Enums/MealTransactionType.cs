namespace Kitchen.Domain.Enums;

internal enum MealTransactionType : byte
{
    Produced = 1,
    Distributed = 2,
    Wasted = 3,
    MovedToWarehouse = 4,
    ReturnedFromWarehouse = 5,
}
