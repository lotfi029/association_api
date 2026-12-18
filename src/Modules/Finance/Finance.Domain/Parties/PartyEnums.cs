namespace Finance.Domain.Parties;

/// <summary>PTY: whose money a party account holds. 1 Sponsor (a donor supplier), 2 Family, 3 the Association (one row).</summary>
internal enum PartyType : byte
{
    Sponsor = 1,
    Family = 2,
    Association = 3,
}

/// <summary>PTY: Closed keeps the history and takes no new movement; only at zero balance.</summary>
internal enum PartyStatus : byte
{
    Active = 1,
    Closed = 2,
}

internal enum PartyDirection : byte
{
    In = 1,
    Out = 2,
}

/// <summary>PTY: what a party movement is. Family rows are only Received, Loan or LoanRepaid (outside the fund invariant).</summary>
internal enum PartyLedgerKind : byte
{
    Payment = 1,
    Donation = 2,
    GeneralIncome = 3,
    Spending = 4,
    Received = 5,
    Loan = 6,
    LoanRepaid = 7,
    ChargedForOther = 8,
    Move = 9,
    Reversal = 10,
}
