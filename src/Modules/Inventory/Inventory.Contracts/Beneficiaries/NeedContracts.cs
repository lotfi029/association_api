using BuildingBlocks.Messaging;

namespace Inventory.Contracts.Beneficiaries;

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
