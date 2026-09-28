using FluentValidation;
using Inventory.Contracts.Adjustments;
using Inventory.Contracts.Receiving;
using Inventory.Contracts.Reports;
using Inventory.Contracts.Returns;
using Inventory.Contracts.Stock;
using Inventory.Contracts.Transfers;
using Inventory.Infrastructure.Access;

namespace Inventory.Application.Features.Warehouses;

// KS-A1 (S3): the `kind` filter (Main | Kitchen | All, default Main) on every multi-warehouse list,
// report and the dashboard - 400 on anything else. Separate small validators rather than edits to
// each query's own validator: ValidationDecorator runs every IValidator<T> registered for a type.

internal sealed class GetStockKindValidator : AbstractValidator<GetStockQuery>
{
    public GetStockKindValidator() => RuleFor(q => q.Kind).Must(WarehouseKinds.IsValid).WithMessage(WarehouseKinds.InvalidMessage);
}

internal sealed class GetBatchesKindValidator : AbstractValidator<GetBatchesQuery>
{
    public GetBatchesKindValidator() => RuleFor(q => q.Kind).Must(WarehouseKinds.IsValid).WithMessage(WarehouseKinds.InvalidMessage);
}

internal sealed class GetStockReceiptsKindValidator : AbstractValidator<GetStockReceiptsQuery>
{
    public GetStockReceiptsKindValidator() => RuleFor(q => q.Kind).Must(WarehouseKinds.IsValid).WithMessage(WarehouseKinds.InvalidMessage);
}

internal sealed class GetTransfersKindValidator : AbstractValidator<GetTransfersQuery>
{
    public GetTransfersKindValidator() => RuleFor(q => q.Kind).Must(WarehouseKinds.IsValid).WithMessage(WarehouseKinds.InvalidMessage);
}

internal sealed class GetAdjustmentsKindValidator : AbstractValidator<GetAdjustmentsQuery>
{
    public GetAdjustmentsKindValidator() => RuleFor(q => q.Kind).Must(WarehouseKinds.IsValid).WithMessage(WarehouseKinds.InvalidMessage);
}

internal sealed class GetReturnsKindValidator : AbstractValidator<GetReturnsQuery>
{
    public GetReturnsKindValidator() => RuleFor(q => q.Kind).Must(WarehouseKinds.IsValid).WithMessage(WarehouseKinds.InvalidMessage);
}

internal sealed class GetCurrentStockReportKindValidator : AbstractValidator<GetCurrentStockReportQuery>
{
    public GetCurrentStockReportKindValidator() => RuleFor(q => q.Kind).Must(WarehouseKinds.IsValid).WithMessage(WarehouseKinds.InvalidMessage);
}

internal sealed class GetStockMovementReportKindValidator : AbstractValidator<GetStockMovementReportQuery>
{
    public GetStockMovementReportKindValidator() => RuleFor(q => q.Kind).Must(WarehouseKinds.IsValid).WithMessage(WarehouseKinds.InvalidMessage);
}

internal sealed class GetLowStockReportKindValidator : AbstractValidator<GetLowStockReportQuery>
{
    public GetLowStockReportKindValidator() => RuleFor(q => q.Kind).Must(WarehouseKinds.IsValid).WithMessage(WarehouseKinds.InvalidMessage);
}

internal sealed class GetExpiringStockReportKindValidator : AbstractValidator<GetExpiringStockReportQuery>
{
    public GetExpiringStockReportKindValidator() => RuleFor(q => q.Kind).Must(WarehouseKinds.IsValid).WithMessage(WarehouseKinds.InvalidMessage);
}

internal sealed class GetSupplierHistoryReportKindValidator : AbstractValidator<GetSupplierHistoryReportQuery>
{
    public GetSupplierHistoryReportKindValidator() => RuleFor(q => q.Kind).Must(WarehouseKinds.IsValid).WithMessage(WarehouseKinds.InvalidMessage);
}

internal sealed class GetAdjustmentReportKindValidator : AbstractValidator<GetAdjustmentReportQuery>
{
    public GetAdjustmentReportKindValidator() => RuleFor(q => q.Kind).Must(WarehouseKinds.IsValid).WithMessage(WarehouseKinds.InvalidMessage);
}

internal sealed class GetTransferReportKindValidator : AbstractValidator<GetTransferReportQuery>
{
    public GetTransferReportKindValidator() => RuleFor(q => q.Kind).Must(WarehouseKinds.IsValid).WithMessage(WarehouseKinds.InvalidMessage);
}

internal sealed class GetInventoryDashboardKindValidator : AbstractValidator<GetInventoryDashboardQuery>
{
    public GetInventoryDashboardKindValidator() => RuleFor(q => q.Kind).Must(WarehouseKinds.IsValid).WithMessage(WarehouseKinds.InvalidMessage);
}
