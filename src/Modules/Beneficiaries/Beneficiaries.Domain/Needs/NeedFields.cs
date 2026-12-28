namespace Beneficiaries.Domain.Needs;

/// <summary>NWF: the receiver of a lending need (default: the family head - 01-product.md).</summary>
internal sealed record NeedReceiver(string? Name, string? NationalId, string? Phone);

/// <summary>NWF: an inventory need's fields. <see cref="WholeOnly"/>: the item's stock unit allows no fractions (or the need
/// is a lending - devices are counted whole). <see cref="WarehouseId"/> may be empty («بيانات ناقصة»).</summary>
internal sealed record NeedStockFields(
    Guid ItemId, decimal Quantity, bool WholeOnly, Guid? WarehouseId, NeedReceiver? Receiver, NeedLendingPeriod Period);

/// <summary>NWF: a finance need's fields. <see cref="FundId"/> is the fund that serves needs, set by the caller; the account and the
/// expense category may be empty («بيانات ناقصة»).</summary>
internal sealed record NeedMoneyFields(decimal Amount, Guid? AccountId, Guid? FundId, Guid? ExpenseCategoryId);

/// <summary>NWF (04 <c>NeedInput</c>, resolved): everything a create or a Draft edit writes. Exactly one of
/// <see cref="Stock"/> (Issue, Lending) and <see cref="Money"/> (Finance) is set for the kind.</summary>
internal sealed record NeedFields(
    Guid? BeneficiaryId, Guid CategoryId, NeedKind Kind, NeedStockFields? Stock, NeedMoneyFields? Money, string? Description,
    NeedPriority Priority, DateOnly? NeededBy, string? Notes);

/// <summary>NWF: the document that completed (or reversed) a need, as the events carry it.</summary>
internal sealed record NeedDocumentLink(string DocType, Guid DocId, string DocNumber);

/// <summary>What a new need is made from: its number, family, author, fields and the Cairo date (keeps the factories at ≤ 5
/// parameters).</summary>
internal sealed record NeedCreation(string Number, Guid FamilyId, Guid CreatedBy, NeedFields Fields, DateOnly Today);
