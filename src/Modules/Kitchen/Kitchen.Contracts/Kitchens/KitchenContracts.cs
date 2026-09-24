using BuildingBlocks.Messaging;

namespace Kitchen.Contracts.Kitchens;

public sealed record KitchenSummary(Guid Id, string NameAr, string? NameEn, string? Location, bool IsActive);

public sealed record KitchenStaffItem(Guid EmployeeId, DateOnly AssignedOn);

public sealed record GetKitchensQuery(bool IncludeInactive) : IQuery<IReadOnlyList<KitchenSummary>>;

public sealed record CreateKitchenCommand(string NameAr, string? NameEn, string? Location) : ICommand<Guid>;

public sealed record UpdateKitchenCommand(Guid Id, string NameAr, string? NameEn, string? Location) : ICommand;

public sealed record SetKitchenActiveCommand(Guid Id, bool IsActive) : ICommand;

public sealed record GetKitchenStaffQuery(Guid KitchenId) : IQuery<IReadOnlyList<KitchenStaffItem>>;

public sealed record AssignKitchenStaffCommand(Guid KitchenId, Guid EmployeeId) : ICommand;

public sealed record RemoveKitchenStaffCommand(Guid KitchenId, Guid EmployeeId) : ICommand;
