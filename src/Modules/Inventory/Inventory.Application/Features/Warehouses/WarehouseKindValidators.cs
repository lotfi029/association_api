using FluentValidation;
using Inventory.Contracts.Warehouses;
using Inventory.Infrastructure.Access;

namespace Inventory.Application.Features.Warehouses;

// KS-A1 (S3) / RVF: the `kind` filter (Main | Kitchen | All, default Main) on the warehouse lists - 400 on anything
// else. INV3: the stock/report/dashboard validators went with their queries (P3); P5's reports bring their own.

// RVF: the two warehouse lists read `kind` too - an unknown value was read silently as the default.
internal sealed class GetWarehousesKindValidator : AbstractValidator<GetWarehousesQuery>
{
    public GetWarehousesKindValidator() => RuleFor(q => q.Kind).Must(WarehouseKinds.IsValid).WithMessage(WarehouseKinds.InvalidMessage);
}

internal sealed class GetMyWarehouseScopeKindValidator : AbstractValidator<GetMyWarehouseScopeQuery>
{
    public GetMyWarehouseScopeKindValidator() => RuleFor(q => q.Kind).Must(WarehouseKinds.IsValid).WithMessage(WarehouseKinds.InvalidMessage);
}
