using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Validation;
using FluentValidation;
using Inventory.Contracts;
using Kitchen.Application.Features.Extras;
using Kitchen.Contracts;
using Kitchen.Contracts.Reports;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Production;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Reports;

internal sealed class GetExtrasReportValidator : AbstractValidator<GetExtrasReportQuery>
{
    public GetExtrasReportValidator()
    {
        RuleFor(q => q.Reason).Must(r => r is null || EnumInput.TryParseDefined<ExtraReason>(r, out _)).WithMessage("سبب المادة الإضافية غير صحيح.");
        RuleFor(q => q.Charge).Must(c => c is null || EnumInput.TryParseDefined<ExtraCharge>(c, out _)).WithMessage("طريقة التحميل غير صحيحة.");
        RuleFor(q => q).Must(q => q.FromDate is null || q.ToDate is null || q.FromDate <= q.ToDate).WithMessage("تاريخ البداية بعد تاريخ النهاية.");
        RuleFor(q => q.Page).GreaterThanOrEqualTo(0).WithMessage("رقم الصفحة لا يقل عن صفر.");
        RuleFor(q => q.PageSize).InclusiveBetween(1, 200).When(q => !q.Export).WithMessage("حجم الصفحة من 1 إلى 200.");
        RuleFor(q => q.PageSize).InclusiveBetween(1, 5000).When(q => q.Export).WithMessage("حجم الصفحة عند التصدير من 1 إلى 5000.");
    }
}

/// <summary>
/// KX (FR-017.15): extras per meal, material, reason and charge, in the caller's kitchens (<c>ApplyKitchenScope</c>), over
/// the extras requested in the period (Cairo days, <c>OrganizationCalendar.LocalDayStartUtc</c>), filtered by kitchen, meal,
/// sponsor (the order's), reason and charge. Rows: the approved extras (count, quantity, value) and the source-status counts
/// (C7 «مستلم بعد الإغلاق»); the repeat flag through <see cref="ExtraRepeats"/>. Set-based: four queries whatever the size.
/// </summary>
internal sealed class GetExtrasReportHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, ICurrentUser currentUser, IProductDirectory products, TimeProvider timeProvider)
    : IQueryHandler<GetExtrasReportQuery, ExtrasReportPage>
{
    public async Task<Result<ExtrasReportPage>> HandleAsync(GetExtrasReportQuery query, CancellationToken ct = default)
    {
        IQueryable<ProductionExtra> scoped = db.ProductionExtras.AsNoTracking().ApplyKitchenScope(kitchenContext);
        if (query.KitchenId is { } kitchenId)
        {
            scoped = scoped.Where(e => e.KitchenId == kitchenId);
        }

        IQueryable<ProductionExtra> extras = scoped;
        if (query.MealId is { } mealId)
        {
            extras = extras.Where(e => e.MealId == mealId);
        }

        if (query.SponsorId is { } sponsorId)
        {
            extras = extras.Where(e => db.ProductionOrders.Any(o => o.Id == e.ProductionOrderId && o.SponsorSupplierId == sponsorId));
        }

        if (EnumInput.TryParseDefined(query.Reason, out ExtraReason reason))
        {
            extras = extras.Where(e => e.ReasonCategory == reason);
        }

        if (EnumInput.TryParseDefined(query.Charge, out ExtraCharge charge))
        {
            extras = extras.Where(e => e.Charge == charge);
        }

        if (query.FromDate is { } from)
        {
            DateTime start = OrganizationCalendar.LocalDayStartUtc(from);
            extras = extras.Where(e => e.RequestedAtUtc >= start);
        }

        DateTime endUtc = query.ToDate is { } to ? OrganizationCalendar.LocalDayStartUtc(to.AddDays(1)) : timeProvider.GetUtcNow().UtcDateTime;
        if (query.ToDate is not null)
        {
            extras = extras.Where(e => e.RequestedAtUtc < endUtc);
        }

        var rows = await extras
            .Where(e => e.Status == ExtraStatus.Approved || e.SourceStatus != null)
            .Select(e => new { e.MealId, e.ProductId, e.ReasonCategory, e.Charge, e.Status, e.SourceStatus, e.Quantity, e.EstimatedValue })
            .ToListAsync(ct);
        bool money = currentUser.HasPermission(KitchenPermissions.Costing.View);
        Dictionary<(Guid MealId, Guid ProductId), int> repeats = await ExtraRepeats.CountsAsync(scoped, endUtc, ct);

        List<ExtrasReportRow> all =
        [
            .. rows.GroupBy(r => new { r.MealId, r.ProductId, r.ReasonCategory, r.Charge }).Select(g =>
            {
                var approved = g.Where(r => r.Status == ExtraStatus.Approved).ToList();
                return new ExtrasReportRow(
                    g.Key.MealId, string.Empty, g.Key.ProductId, string.Empty, null, g.Key.ReasonCategory.ToString(), g.Key.Charge.ToString(),
                    approved.Count, approved.Sum(r => r.Quantity), money ? approved.Sum(r => r.EstimatedValue ?? 0) : null,
                    g.Count(r => r.SourceStatus == ExtraSourceStatus.ReceivedAfterClose), g.Count(r => r.SourceStatus == ExtraSourceStatus.ClosedShort),
                    g.Count(r => r.SourceStatus == ExtraSourceStatus.PurchaseCancelled),
                    repeats.GetValueOrDefault((g.Key.MealId, g.Key.ProductId)) >= ExtraRepeats.Threshold);
            }),
        ];

        Guid[] mealIds = [.. all.Select(r => r.MealId).Distinct()];
        Dictionary<Guid, string> meals = await db.Meals.Where(m => mealIds.Contains(m.Id)).ToDictionaryAsync(m => m.Id, m => m.NameAr, ct);
        Dictionary<Guid, ProductRef> productRefs = all.Count == 0 ? [] : (await products.GetAsync([.. all.Select(r => r.ProductId).Distinct()], ct)).ToDictionary(p => p.Id);
        all = [.. all.Select(r => r with
            {
                MealNameAr = meals.GetValueOrDefault(r.MealId, string.Empty),
                ProductNameAr = productRefs.GetValueOrDefault(r.ProductId)?.NameAr ?? string.Empty,
                UnitNameAr = productRefs.GetValueOrDefault(r.ProductId)?.UnitNameAr,
            })
            .OrderBy(r => r.MealNameAr, StringComparer.Ordinal).ThenBy(r => r.ProductNameAr, StringComparer.Ordinal)
            .ThenBy(r => r.Reason, StringComparer.Ordinal).ThenBy(r => r.Charge, StringComparer.Ordinal).ThenBy(r => r.MealId).ThenBy(r => r.ProductId)];

        return Result.Success(new ExtrasReportPage(
            [.. all.Skip(query.Page * query.PageSize).Take(query.PageSize)], all.Count, all.Sum(r => r.Extras), all.Sum(r => r.Quantity),
            money ? all.Sum(r => r.Value ?? 0) : null));
    }
}
