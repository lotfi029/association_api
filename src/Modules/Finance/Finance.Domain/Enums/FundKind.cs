namespace Finance.Domain.Enums;

/// <summary>D-FIN-7: the two system funds are General and Kitchen; every created fund is <see cref="Other"/>.</summary>
internal enum FundKind : byte
{
    General = 1,
    Kitchen = 2,
    Other = 3,
}
