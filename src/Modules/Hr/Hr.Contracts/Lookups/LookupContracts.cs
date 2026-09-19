using BuildingBlocks.Messaging;

namespace Hr.Contracts.Lookups;

public sealed record JobTitleSummary(int Id, string NameAr, string? NameEn, bool IsActive);

public sealed record ContractTypeSummary(int Id, string NameAr, string? NameEn, bool IsActive);

public sealed record GetJobTitlesQuery : IQuery<IReadOnlyList<JobTitleSummary>>;

public sealed record GetJobTitleQuery(int Id) : IQuery<JobTitleSummary>;

public sealed record CreateJobTitleCommand(string NameAr, string? NameEn) : ICommand<int>;

public sealed record UpdateJobTitleCommand(int Id, string NameAr, string? NameEn, bool IsActive) : ICommand;

public sealed record GetContractTypesQuery : IQuery<IReadOnlyList<ContractTypeSummary>>;

public sealed record GetContractTypeQuery(int Id) : IQuery<ContractTypeSummary>;

public sealed record CreateContractTypeCommand(string NameAr, string? NameEn) : ICommand<int>;

public sealed record UpdateContractTypeCommand(int Id, string NameAr, string? NameEn, bool IsActive) : ICommand;
