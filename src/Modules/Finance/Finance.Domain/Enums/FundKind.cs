namespace Finance.Domain.Enums;

/// <summary>D-FIN-7: the system funds are General, Kitchen and (rev. 2, D-R2-8) the interest-free loan fund «صندوق القرض الحسن»; every created fund is <see cref="Other"/>.</summary>
internal enum FundKind : byte
{
    General = 1,
    Kitchen = 2,
    Other = 3,
    Loan = 4,
}
