namespace Finance.Domain.Enums;

/// <summary>Rev. 2 §3.4: E1 bill not paid … E7 payroll (system).</summary>
internal enum EntryTemplate : byte
{
    Bill = 1,
    OwedToUs = 2,
    Retype = 3,
    Opening = 4,
    Forgive = 5,
    Free = 6,
    Payroll = 7,
}
