using BuildingBlocks;
using FluentValidation;
using Inventory.Contracts.StockEntries;
using Inventory.Domain.Enums;
using Inventory.Domain.StockEntries;
using Inventory.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.StockEntries;

/// <summary>INV2: the request shape → the domain header, and the shared request rules (one validator body for create and
/// update).</summary>
internal static class StockEntryInput
{
    public const int MaxLines = 500;

    public static StockEntryHeader ToHeader(StockEntryHeaderInput h, Guid? contributionKindId) => new(
        EnumInput.TryParseDefined(h.EntryType, out StockEntryType type) ? type : default,
        EnumInput.TryParseDefined(h.Purpose, out StockEntryPurpose purpose) ? purpose : default,
        h.PostingDate, h.SourceWarehouseId, h.TargetWarehouseId, h.SupplierId, h.FamilyId, h.BeneficiaryId, h.KitchenId,
        h.KitchenRequestId, h.PurchaseOrderId, contributionKindId, h.SourceEntryId,
        string.IsNullOrWhiteSpace(h.StockSource) ? null : EnumInput.TryParseDefined(h.StockSource, out DistributionSource source) ? source : null,
        h.StockSourceSupplierId, h.Reason, h.ReferenceNumber, h.Notes);

    public static bool IsReceiptPurpose(string? purpose) =>
        EnumInput.TryParseDefined(purpose, out StockEntryPurpose p) && p is StockEntryPurpose.Donation or StockEntryPurpose.Purchase;

    /// <summary>D8: a Donation or Purchase receipt stamps the seeded Goods kind (the active kind that routes to inventory,
    /// oldest first) - <c>StockReceived.ContributionKindId</c> still carries it.</summary>
    public static Task<Guid?> GoodsKindAsync(InventoryDbContext db, CancellationToken ct) =>
        db.ContributionKinds.Where(k => k.IsActive && k.RoutesToInventory).OrderBy(k => k.CreatedAtUtc).ThenBy(k => k.Id)
            .Select(k => (Guid?)k.Id).FirstOrDefaultAsync(ct);

    /// <summary>The shared request rules: one header validator and one line validator, attached by the create and update
    /// validators with real member expressions (FluentValidation infers the property names from them).</summary>
    public static void Rules<T>(AbstractValidator<T> v, System.Linq.Expressions.Expression<Func<T, StockEntryHeaderInput>> header,
        System.Linq.Expressions.Expression<Func<T, IReadOnlyList<StockEntryLineInput>>> lines,
        System.Linq.Expressions.Expression<Func<T, IEnumerable<StockEntryLineInput>>> eachLine)
    {
        v.RuleFor(header).NotNull().SetValidator(new HeaderValidator());
        v.RuleFor(lines).NotNull().Must(l => l.Count <= MaxLines).WithMessage($"الحد الأقصى {MaxLines} سطرًا.");
        v.RuleForEach(eachLine).SetValidator(new LineValidator());
    }

    private sealed class HeaderValidator : AbstractValidator<StockEntryHeaderInput>
    {
        public HeaderValidator()
        {
            RuleFor(h => h.EntryType).Must(t => EnumInput.TryParseDefined(t, out StockEntryType _)).WithMessage("نوع الحركة غير صحيح.");
            RuleFor(h => h.Purpose).Must(p => EnumInput.TryParseDefined(p, out StockEntryPurpose _)).WithMessage("غرض الحركة غير صحيح.");
            RuleFor(h => h.StockSource).Must(s => string.IsNullOrWhiteSpace(s) || EnumInput.TryParseDefined(s, out DistributionSource _))
                .WithMessage("مصدر المخزون غير صحيح.");
            RuleFor(h => h.Reason).MaximumLength(StockEntry.ReasonMaxLength);
            RuleFor(h => h.ReferenceNumber).MaximumLength(100);
            RuleFor(h => h.Notes).MaximumLength(1000);
        }
    }

    private sealed class LineValidator : AbstractValidator<StockEntryLineInput>
    {
        public LineValidator()
        {
            RuleFor(l => l.ProductId).NotEmpty();
            RuleFor(l => l.Quantity).GreaterThan(0).PrecisionScale(18, 3, true);
            RuleFor(l => l.UnitValue).GreaterThanOrEqualTo(0).PrecisionScale(18, 2, true).When(l => l.UnitValue is not null);
            RuleFor(l => l.BatchNumber).MaximumLength(50);
            RuleFor(l => l.Notes).MaximumLength(500);
        }
    }
}
