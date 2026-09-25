using BuildingBlocks.Messaging;

namespace Beneficiaries.Contracts;

public sealed record NeedSummary(
    Guid Id, Guid BeneficiaryId, Guid ProductId, decimal RequiredQuantity, string Frequency,
    DateOnly StartDate, DateOnly? EndDate, string Status, string? Notes);

public sealed record GetNeedsByBeneficiaryQuery(Guid BeneficiaryId) : IQuery<IReadOnlyList<NeedSummary>>;

public sealed record GetNeedQuery(Guid Id) : IQuery<NeedSummary>;

public sealed record CreateNeedCommand(
    Guid BeneficiaryId, Guid ProductId, decimal RequiredQuantity, string Frequency,
    DateOnly StartDate, DateOnly? EndDate, string? Notes) : ICommand<Guid>;

public sealed record UpdateNeedCommand(Guid Id, decimal RequiredQuantity, DateOnly? EndDate, string? Notes) : ICommand;

public sealed record PauseNeedCommand(Guid Id) : ICommand;

public sealed record ResumeNeedCommand(Guid Id) : ICommand;

public sealed record CompleteNeedCommand(Guid Id) : ICommand;

public sealed record CancelNeedCommand(Guid Id, string Reason) : ICommand;

/// <summary>B1.2-4: the flat, paged needs list the web's own needs screen calls, joined in-module
/// against <c>Beneficiary</c> (both live in this module's own schema, so this is not a cross-module
/// read) for the beneficiary's number/name - the plan text asks only for the product's id, not its
/// name, so no cross-module read into Inventory is needed here.</summary>
public sealed record NeedListItem(
    Guid Id, Guid BeneficiaryId, string BeneficiaryNumber, string BeneficiaryFullNameAr, Guid ProductId,
    decimal RequiredQuantity, string Frequency, DateOnly StartDate, DateOnly? EndDate, string Status, string? Notes);

public sealed record NeedListPage(IReadOnlyList<NeedListItem> Items, int TotalCount);

public sealed record GetNeedsListQuery(string? Status, Guid? BeneficiaryId, Guid? ProductId, int Page, int PageSize)
    : IQuery<NeedListPage>;
