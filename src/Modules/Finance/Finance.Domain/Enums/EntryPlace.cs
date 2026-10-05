namespace Finance.Domain.Enums;

/// <summary>Rev. 2 §3.4 / SR-6.2: the places an entry moves value between. Cash and bank are never a place.</summary>
internal enum EntryPlace : byte
{
    ExpenseType = 1,
    IncomeType = 2,
    WeOwe = 3,
    OwedToUs = 4,
    Assets = 5,
    Loans = 6,
    Opening = 7,
}
