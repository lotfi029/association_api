using Beneficiaries.Contracts;
using BuildingBlocks;
using BuildingBlocks.Documents;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Persistence;
using BuildingBlocks.Web.Files;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Lending;
using Inventory.Domain;
using Inventory.Domain.Attachments;
using Inventory.Domain.Errors;
using Inventory.Domain.Lending;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Inventory.Infrastructure.Lendings;
using Inventory.Infrastructure.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using SharedKernel;
using LendingEntity = Inventory.Domain.Lending.Lending;

namespace Inventory.Application.Features.Lendings;

internal sealed class GetLendingsValidator : AbstractValidator<GetLendingsQuery>
{
    public const string SortByFamily = "family";
    private static readonly string[] SortKeys = [SortByFamily, "lentOn", "period", "expected", "end", "days", "units", "status"];

    public GetLendingsValidator()
    {
        RuleFor(q => q.Status).Must(s => EnumInput.TryParseDefined<LendingStatus>(s, out _)).When(q => q.Status is not null).WithMessage("حالة الإعارة غير صالحة.");
        RuleFor(q => q.PeriodType).Must(s => EnumInput.TryParseDefined<LendingPeriodType>(s, out _)).When(q => q.PeriodType is not null).WithMessage("نوع المدة غير صالح.");
        RuleFor(q => q.Due).Must(d => d is "overdue" or "dueSoon" or "openFollowUp" or "now").When(q => q.Due is not null).WithMessage("قيمة الاستحقاق غير صالحة.");
        RuleFor(q => q).Must(q => q.From is null || q.To is null || q.From <= q.To).WithMessage("تاريخ البداية بعد تاريخ النهاية.");
        RuleFor(q => q.Search).MaximumLength(100);
        LendingPaging.Rules(this, q => q.Page, q => q.PageSize);
        this.ApplySortRules(q => q.Sort, SortKeys);
    }
}

/// <summary>The families and members that loans and devices name (#243, #245): one read of each kind for all the rows, for a
/// caller who may read them there (<c>Inventory.Beneficiaries.View</c>); no names for any other.</summary>
internal sealed class LendingNames
{
    private readonly Dictionary<Guid, FamilyRef> _families = [];
    private readonly Dictionary<Guid, string> _members = [];

    public FamilyRef? Family(Guid id) => _families.GetValueOrDefault(id);

    public string? Member(Guid? id) => id is { } member ? _members.GetValueOrDefault(member) : null;

    public static async Task<LendingNames> ReadAsync(
        IReadOnlyCollection<Guid> familyIds, IReadOnlyCollection<Guid?> memberIds, ICurrentUser currentUser, IFamilyDirectory families, CancellationToken ct)
    {
        var names = new LendingNames();
        if (!currentUser.HasPermission(BeneficiariesPermissions.Beneficiaries.View))
        {
            return names;
        }

        Guid[] households = [.. familyIds.Distinct()];
        foreach (FamilyRef family in households.Length == 0 ? [] : await families.GetAsync(households, ct))
        {
            names._families[family.Id] = family;
        }

        Guid[] members = [.. memberIds.OfType<Guid>().Distinct()];
        foreach (BeneficiaryRef member in members.Length == 0 ? [] : await families.GetBeneficiariesByIdAsync(members, ct))
        {
            names._members[member.Id] = member.FullNameAr;
        }

        return names;
    }
}

/// <summary>The lending rows of every list (Inventory, the household's tab) - one projection; the due flags are computed with
/// the organisation's today passed in (owner review R7), never stored. The names come from Beneficiaries, one read for all the
/// families and one for the members, for a caller who may read them there (#243).</summary>
internal static class LendingRows
{
    public static async Task<List<LendingSummary>> ToSummariesAsync(
        InventoryDbContext db, IQueryable<LendingEntity> lendings, DateOnly today, LendingDueSettings due, ICurrentUser currentUser,
        IFamilyDirectory families, CancellationToken ct)
    {
        bool health = LendingPurpose.CanSeeHealth(currentUser);
        var rows = await lendings.Select(l => new
        {
            l.Id,
            l.Number,
            l.FamilyId,
            l.BeneficiaryId,
            l.PurposeIsSensitive,
            l.WarehouseId,
            l.Purpose,
            l.PeriodType,
            l.LentOn,
            l.ExpectedReturnDate,
            l.ActualEndDate,
            l.Status,
            l.IsHistorical,
            l.IsOpening,
            l.ReceiverName,
            l.ReceiverPhone,
            l.HandedOverAtUtc,
            l.CreatedByEmployeeId,
            l.CreatedAtUtc,
            Units = db.LendingItems.Count(i => i.LendingId == l.Id && i.Outcome != LendingItemOutcome.Cancelled),
            Open = db.LendingItems.Count(i => i.LendingId == l.Id && i.HandedOverAtUtc != null && i.ClosedAtUtc == null),
        }).ToListAsync(ct);
        LendingNames names = await LendingNames.ReadAsync([.. rows.Select(l => l.FamilyId)], [.. rows.Select(l => l.BeneficiaryId)], currentUser, families, ct);
        ILookup<Guid, LendingDevice> devices = await LendingLines.DevicesAsync(db, [.. rows.Select(l => l.Id)], ct);
        return [.. rows.Select(l => new LendingSummary(
            l.Id, l.Number, l.FamilyId, l.BeneficiaryId, l.WarehouseId, LendingPurpose.Show(l.Purpose, l.PurposeIsSensitive, health), l.PeriodType.ToString(), LendingLabels.Ar(l.PeriodType),
            l.LentOn, l.ExpectedReturnDate, l.ActualEndDate, l.Status.ToString(), LendingLabels.Ar(l.Status), l.Units, l.Open,
            LendingDue.IsOverdue(l.Status, l.PeriodType, l.ExpectedReturnDate, today),
            LendingDue.IsDueSoon(l.Status, l.PeriodType, l.ExpectedReturnDate, today, due),
            LendingDue.IsOpenFollowUp(l.Status, l.PeriodType, l.LentOn, today, due),
            LendingDue.DaysOut(l.Status, l.LentOn, l.ActualEndDate, today), l.IsHistorical, l.ReceiverName, l.ReceiverPhone, l.HandedOverAtUtc, l.IsOpening,
            l.CreatedByEmployeeId, l.CreatedAtUtc,
            names.Family(l.FamilyId)?.Number, names.Family(l.FamilyId)?.FullNameAr, names.Family(l.FamilyId)?.Phone,
            names.Member(l.BeneficiaryId), [.. devices[l.Id]]))];
    }
}

/// <summary>Inventory.Lending.View - GET /api/inventory/lendings (RP2 shape): status, period type, due, the §2.7 pair, household,
/// product, lent-on range, search (number / receiver). Newest first, or by a column of the report. The family name is another
/// module's: a caller without <c>Inventory.Beneficiaries.View</c> may not read it, so their rows have none and that sort gives
/// them the default order.</summary>
internal sealed class GetLendingsHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, TimeProvider timeProvider, ICurrentUser currentUser, IFamilyDirectory families)
    : IQueryHandler<GetLendingsQuery, IReadOnlyList<LendingSummary>>
{
    public async Task<Result<IReadOnlyList<LendingSummary>>> HandleAsync(GetLendingsQuery q, CancellationToken ct = default)
    {
        DateOnly today = OrganizationCalendar.Today(timeProvider);
        LendingDueSettings due = await LendingDue.SettingsAsync(db, ct);
        IQueryable<LendingEntity> lendings = db.Lendings.ApplyWarehouseScope(warehouseContext)
            .WhereCreatedByMe(q.CreatedByMe, currentUser, l => l.CreatedByEmployeeId);
        if (q.Status is not null && EnumInput.TryParseDefined(q.Status, out LendingStatus status))
        {
            lendings = lendings.Where(l => l.Status == status);
        }

        if (q.PeriodType is not null && EnumInput.TryParseDefined(q.PeriodType, out LendingPeriodType type))
        {
            lendings = lendings.Where(l => l.PeriodType == type);
        }

        lendings = q.Due switch
        {
            "overdue" => LendingDue.WhereOverdue(lendings, today),
            "dueSoon" => LendingDue.WhereDueSoon(lendings, today, due),
            "openFollowUp" => LendingDue.WhereOpenFollowUp(lendings, today, due),
            "now" => LendingDue.WhereNow(lendings, today, due),
            _ => lendings,
        };
        if (q.Open is { } open)
        {
            lendings = lendings.Where(l => (l.Status == LendingStatus.Active || l.Status == LendingStatus.PartiallyReturned) == open);
        }

        if (q.WarehouseId is { } w)
        {
            lendings = lendings.Where(l => l.WarehouseId == w);
        }

        if (q.SupplierId is { } s)
        {
            lendings = lendings.Where(l => db.LendingItems.Any(i => i.LendingId == l.Id && db.LendableUnits.Any(u => u.Id == i.UnitId && u.SupplierId == s)));
        }

        if (q.ProductId is { } p)
        {
            lendings = lendings.Where(l => db.LendingItems.Any(i => i.LendingId == l.Id && db.LendableUnits.Any(u => u.Id == i.UnitId && u.ProductId == p)));
        }

        if (q.FamilyId is { } f)
        {
            lendings = lendings.Where(l => l.FamilyId == f);
        }

        if (q.From is { } from)
        {
            lendings = lendings.Where(l => l.LentOn >= from);
        }

        if (q.To is { } to)
        {
            lendings = lendings.Where(l => l.LentOn <= to);
        }

        if (LikePattern.Contains(q.Search) is { } pattern)
        {
            lendings = lendings.Where(l => EF.Functions.ILike(l.Number, pattern, LikePattern.EscapeChar) || EF.Functions.ILike(l.ReceiverName, pattern, LikePattern.EscapeChar));
        }

        var sort = ReportSort.Parse(q.Sort);
        if (sort is { Key: GetLendingsValidator.SortByFamily } && currentUser.HasPermission(BeneficiariesPermissions.Beneficiaries.View))
        {
            var keys = await lendings.OrderByDescending(l => l.Number).ThenBy(l => l.Id).Select(l => new { l.Id, l.FamilyId }).ToListAsync(ct);
            var names = (await families.GetAsync([.. keys.Select(k => k.FamilyId).Distinct()], ct)).ToDictionary(f => f.Id, f => f.FullNameAr);
            var page = keys.SortBy(k => names.GetValueOrDefault(k.FamilyId), sort.Descending).ToPagedList(q.Page, q.PageSize);
            Guid[] ids = [.. page.Select(k => k.Id)];
            List<LendingSummary> loaded = await LendingRows.ToSummariesAsync(db, lendings.Where(l => ids.Contains(l.Id)), today, due, currentUser, families, ct);
            return Result.Success<IReadOnlyList<LendingSummary>>(new PagedList<LendingSummary>([.. ids.Join(loaded, id => id, r => r.Id, (_, r) => r)], page.TotalCount));
        }

        bool down = sort is { Descending: true };
        IOrderedQueryable<LendingEntity>? sorted = sort?.Key switch
        {
            "lentOn" => lendings.OrderBySort(l => l.LentOn, down),
            "period" => lendings.OrderBySort(ReportSorting.WordOrder<LendingEntity, LendingPeriodType>(l => l.PeriodType, LendingLabels.Ar), down),
            "expected" => lendings.OrderBySort(l => l.ExpectedReturnDate, down),
            "end" => lendings.OrderBySort(l => l.ActualEndDate, down),
            // LendingDue.DaysOut, in SQL
            "days" => lendings.OrderBySort(l => l.Status == LendingStatus.Draft || l.Status == LendingStatus.Cancelled
                ? (int?)null : (l.ActualEndDate ?? today).DayNumber - l.LentOn.DayNumber, down),
            // «open من all», counted as LendingRows counts them
            "units" => lendings.OrderBySort(l => db.LendingItems.Count(i => i.LendingId == l.Id && i.HandedOverAtUtc != null && i.ClosedAtUtc == null), down)
                .ThenBySort(l => db.LendingItems.Count(i => i.LendingId == l.Id && i.Outcome != LendingItemOutcome.Cancelled), down),
            // «الحالة · متأخرة»: LendingDue.IsOverdue, in SQL
            "status" => lendings.OrderBySort(ReportSorting.WordOrder<LendingEntity, LendingStatus>(l => l.Status, LendingLabels.Ar), down)
                .ThenBySort(l => (l.Status == LendingStatus.Active || l.Status == LendingStatus.PartiallyReturned)
                    && l.PeriodType == LendingPeriodType.Fixed && l.ExpectedReturnDate != null && l.ExpectedReturnDate < today, down),
            _ => q.Due == "now" ? LendingDue.MostUrgentFirst(lendings) : null,
        };
        lendings = (sorted?.ThenByDescending(l => l.Number) ?? lendings.OrderByDescending(l => l.Number)).ThenBy(l => l.Id);
        int total = await lendings.CountAsync(ct);
        if (q.Page is { } number)
        {
            int size = q.PageSize ?? OptionalPaging.DefaultPageSize;
            lendings = lendings.Skip(number * size).Take(size);
        }

        List<LendingSummary> rows = await LendingRows.ToSummariesAsync(db, lendings, today, due, currentUser, families, ct);
        return Result.Success<IReadOnlyList<LendingSummary>>(new PagedList<LendingSummary>(rows, total));
    }
}

internal sealed class GetLendingHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, TimeProvider timeProvider, ICurrentUser currentUser,
    Beneficiaries.Contracts.Needs.INeedDirectory needs, IFamilyDirectory families)
    : IQueryHandler<GetLendingQuery, LendingDetail>
{
    public async Task<Result<LendingDetail>> HandleAsync(GetLendingQuery q, CancellationToken ct = default)
    {
        IQueryable<LendingEntity> one = db.Lendings.ApplyWarehouseScope(warehouseContext).Where(l => l.Id == q.Id);
        LendingEntity? lending = await one.AsNoTracking().FirstOrDefaultAsync(ct);
        if (lending is null)
        {
            return Result.Failure<LendingDetail>(LendingErrors.NotFound);
        }

        DateOnly today = OrganizationCalendar.Today(timeProvider);
        LendingSummary summary = (await LendingRows.ToSummariesAsync(
            db, one, today, await LendingDue.SettingsAsync(db, ct), currentUser, families, ct))[0];
        List<LendingItemDetail> items = await LendingLines.ReadAsync(db, [lending.Id], ct);
        List<PeriodChangeItem> changes = [.. (await db.LendingPeriodChanges.Where(c => c.LendingId == lending.Id).OrderBy(c => c.AtUtc).ToListAsync(ct))
            .Select(c => new PeriodChangeItem(c.Id, c.ChangeType.ToString(), LendingLabels.Ar(c.ChangeType), c.OldPeriodType.ToString(), c.OldDate,
                c.NewPeriodType.ToString(), c.NewDate, c.Reason, c.ByEmployeeId, c.AtUtc))];
        List<LendingReturnSummary> returns = await db.LendingReturns.Where(r => r.LendingId == lending.Id).OrderBy(r => r.ReturnedOn).ThenBy(r => r.Number)
            .Select(r => new LendingReturnSummary(r.Id, r.Number, r.ReturnedOn, r.ReturnedByName, r.WarehouseId, db.LendingReturnItems.Count(i => i.ReturnId == r.Id)))
            .ToListAsync(ct);
        List<LendingAttachmentItem> attachments = await db.Attachments
            .Where(a => a.OwnerType == AttachmentOwnerType.Lending && a.OwnerId == lending.Id && a.IsActive).OrderBy(a => a.CreatedAtUtc)
            .Select(a => new LendingAttachmentItem(a.Id, a.Kind.ToString(), a.OriginalName, a.ContentType, a.SizeBytes, a.CreatedAtUtc)).ToListAsync(ct);
        // LR-FIX-2 (D15): the signed pledge of a lending with a health purpose carries that purpose - not for a reader without Health.
        bool hidden = lending.PurposeIsSensitive && !LendingPurpose.CanSeeHealth(currentUser);
        if (hidden)
        {
            attachments = [.. attachments.Where(a => a.Kind != nameof(AttachmentKind.Pledge))];
        }

        return Result.Success(new LendingDetail(
            summary, lending.ReceiverNationalId, hidden ? null : lending.PledgeAttachmentId, // RVF: hidden with the pledge
            lending.CreatedByEmployeeId, lending.HandedOverByEmployeeId,
            lending.CancelReason, lending.Notes, lending.MergedFromFamilyId, items, changes, returns, attachments,
            await Needs.NeedChips.ForAsync(needs, currentUser, [lending.NeedId], ct)));
    }
}

/// <summary>The lines of one or more lendings with their unit, product and return condition - set-based.</summary>
/// <para><b>AMS0002 (non-handler list):</b> every caller read the lendings through <c>ApplyWarehouseScope</c> first; this
/// reads only their own lines.</para>
internal static class LendingLines
{
#pragma warning disable AMS0002 // the caller scoped the lendings; their own lines only
    public static async Task<List<LendingItemDetail>> ReadAsync(InventoryDbContext db, IReadOnlyCollection<Guid> lendingIds, CancellationToken ct)
    {
        var rows = await db.LendingItems.Where(i => lendingIds.Contains(i.LendingId))
            .Join(db.LendableUnits, i => i.UnitId, u => u.Id, (i, u) => new { i, u })
            .Join(db.Items, x => x.u.ProductId, p => p.Id, (x, p) => new
            {
                x.i.Id,
                x.i.UnitId,
                x.u.UnitNumber,
                x.u.ProductId,
                p.NameAr,
                x.u.SerialNumber,
                x.i.ConditionOut,
                x.i.NotesOut,
                x.i.ReturnedOn,
                x.i.Outcome,
                x.i.ReturnId,
                ReturnNumber = db.LendingReturns.Where(r => r.Id == x.i.ReturnId).Select(r => r.Number).FirstOrDefault(),
                ConditionIn = db.LendingReturnItems.Where(r => r.LendingItemId == x.i.Id).Select(r => (UnitCondition?)r.ConditionIn).FirstOrDefault(),
                x.u.Status,
                x.i.HandedOverAtUtc,
                x.i.ClosedAtUtc,
            })
            .OrderBy(x => x.UnitNumber).ToListAsync(ct);
        return [.. rows.Where(r => r.Outcome != LendingItemOutcome.Cancelled || r.HandedOverAtUtc is null).Select(r => new LendingItemDetail(
            r.Id, r.UnitId, r.UnitNumber, r.ProductId, r.NameAr, r.SerialNumber, r.ConditionOut.ToString(), LendingLabels.Ar(r.ConditionOut), r.NotesOut,
            r.ReturnedOn, r.Outcome?.ToString(), r.Outcome is { } o ? LendingLabels.Ar(o) : null, r.ReturnId, r.ReturnNumber,
            r.ConditionIn?.ToString(), r.ConditionIn is { } ci ? LendingLabels.Ar(ci) : null, r.Status.ToString(), LendingLabels.Ar(r.Status),
            r.HandedOverAtUtc is not null && r.ClosedAtUtc is null))];
    }

    /// <summary>#243: per lending the devices that did not come back yet, counted by item, in the order of their names.</summary>
    public static async Task<ILookup<Guid, LendingDevice>> DevicesAsync(InventoryDbContext db, IReadOnlyCollection<Guid> lendingIds, CancellationToken ct)
    {
        var rows = await db.LendingItems.Where(i => lendingIds.Contains(i.LendingId) && i.ClosedAtUtc == null)
            .Join(db.LendableUnits, i => i.UnitId, u => u.Id, (i, u) => new { i.LendingId, u.ProductId })
            .Join(db.Items, x => x.ProductId, p => p.Id, (x, p) => new { x.LendingId, x.ProductId, p.NameAr })
            .GroupBy(x => new { x.LendingId, x.ProductId, x.NameAr })
            .Select(g => new { g.Key.LendingId, g.Key.NameAr, Count = g.Count() }).ToListAsync(ct);
        return rows.OrderBy(r => r.NameAr, StringComparer.Ordinal).ToLookup(r => r.LendingId, r => new LendingDevice(r.NameAr, r.Count));
    }
#pragma warning restore AMS0002
}

/// <summary>«سجل الإعارة»: the lending's own steps (created, handed over, period changes, returns, cancel) and every unit event
/// raised under it, in time order.</summary>
internal sealed class GetLendingTimelineHandler(InventoryDbContext db, IWarehouseContext warehouseContext)
    : IQueryHandler<GetLendingTimelineQuery, IReadOnlyList<LendingTimelineItem>>
{
    public async Task<Result<IReadOnlyList<LendingTimelineItem>>> HandleAsync(GetLendingTimelineQuery q, CancellationToken ct = default)
    {
        LendingEntity? l = await db.Lendings.ApplyWarehouseScope(warehouseContext).AsNoTracking().FirstOrDefaultAsync(x => x.Id == q.Id, ct);
        if (l is null)
        {
            return Result.Failure<IReadOnlyList<LendingTimelineItem>>(LendingErrors.NotFound);
        }

        List<LendingTimelineItem> items = [new(l.CreatedAtUtc, "Created", "إنشاء المسودة", null, l.Number, null, l.CreatedByEmployeeId)];
        var events = await db.LendableUnitEvents.Where(e => e.DocumentType == "Lending" && e.DocumentId == l.Id
                || db.LendingReturns.Any(r => r.LendingId == l.Id && e.DocumentType == "LendingReturn" && e.DocumentId == r.Id))
            .Join(db.LendableUnits, e => e.UnitId, u => u.Id, (e, u) => new { e.OccurredAtUtc, e.EventType, u.UnitNumber, e.DocumentNumber, e.Note, e.ByEmployeeId })
            .ToListAsync(ct);
        items.AddRange(events.Select(e => new LendingTimelineItem(e.OccurredAtUtc, e.EventType.ToString(), LendingLabels.Ar(e.EventType), e.UnitNumber, e.DocumentNumber, e.Note, e.ByEmployeeId)));
        if (l.Status == LendingStatus.Cancelled)
        {
            items.Add(new LendingTimelineItem(l.UpdatedAtUtc ?? l.CreatedAtUtc, "Cancelled", "إلغاء", null, l.Number, l.CancelReason, null));
        }

        if (l.ActualEndDate is { } end)
        {
            items.Add(new LendingTimelineItem(l.UpdatedAtUtc ?? l.CreatedAtUtc, "Closed", $"أُعيدت كل الأجهزة في {LendingWrites.Date(end)}", null, l.Number, null, null));
        }

        return Result.Success<IReadOnlyList<LendingTimelineItem>>([.. items.OrderBy(i => i.AtUtc)]);
    }
}

/// <summary>D8: the wizard's prefill - the smallest <c>DefaultLoanDays</c> of the chosen products, else the setting.</summary>
internal sealed class GetLendingPeriodDefaultHandler(InventoryDbContext db) : IQueryHandler<GetLendingPeriodDefaultQuery, LendingPeriodDefault>
{
    public async Task<Result<LendingPeriodDefault>> HandleAsync(GetLendingPeriodDefaultQuery q, CancellationToken ct = default)
    {
        int setting = await InventorySettingsReader.GetIntAsync(db, SettingKeys.LendingDefaultPeriodDays, 90, ct);
        int? product = await db.Items.Where(p => q.ProductIds.Contains(p.Id) && p.DefaultLoanDays != null).MinAsync(p => p.DefaultLoanDays, ct);
        return Result.Success(new LendingPeriodDefault(
            product ?? setting, await InventorySettingsReader.GetIntAsync(db, SettingKeys.LendingDueSoonDays, 7, ct),
            await InventorySettingsReader.GetBoolAsync(db, SettingKeys.LendingPledgeRequired, false, ct)));
    }
}

internal sealed class UploadLendingAttachmentValidator : AbstractValidator<UploadLendingAttachmentCommand>
{
    private static readonly string[] Allowed = [".pdf", ".jpg", ".jpeg", ".png"];

    public UploadLendingAttachmentValidator()
    {
        RuleFor(c => c.OwnerType).Must(o => EnumInput.TryParseDefined<AttachmentOwnerType>(o, out _));
        RuleFor(c => c.Kind).Must(k => EnumInput.TryParseDefined<AttachmentKind>(k, out _));
        RuleFor(c => c.OriginalFileName).NotEmpty().MaximumLength(255)
            .Must(n => Allowed.Contains(Path.GetExtension(n).ToLowerInvariant())).WithMessage("الملفات المسموحة: pdf أو jpg أو png.");
        RuleFor(c => c.Content).NotEmpty();
    }
}

/// <summary>Inventory.Lending.Manage (retirement photos: Retirement.Request) - the signed pledge «إقرار» (D4), return photos,
/// committee minutes. The <c>DistributionProof</c> shape: magic-byte check, temp write, commit after the save.</summary>
internal sealed class UploadLendingAttachmentHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, IFileStorage fileStorage)
    : ICommandHandler<UploadLendingAttachmentCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(UploadLendingAttachmentCommand command, CancellationToken ct = default)
    {
        EnumInput.TryParseDefined(command.OwnerType, out AttachmentOwnerType owner);
        EnumInput.TryParseDefined(command.Kind, out AttachmentKind kind);
        LendingEntity? lending = null;
        Guid? warehouseId = owner switch
        {
            AttachmentOwnerType.Lending => (lending = await db.Lendings.ApplyWarehouseScope(warehouseContext).FirstOrDefaultAsync(l => l.Id == command.OwnerId, ct))?.WarehouseId,
            AttachmentOwnerType.LendingReturn => await db.LendingReturns.ApplyWarehouseScope(db.Lendings, warehouseContext)
                .Where(r => r.Id == command.OwnerId).Select(r => (Guid?)r.WarehouseId).FirstOrDefaultAsync(ct),
            _ => await db.RetirementRequests.ApplyWarehouseScope(warehouseContext).Where(r => r.Id == command.OwnerId).Select(r => (Guid?)r.WarehouseId).FirstOrDefaultAsync(ct),
        };
        if (warehouseId is null)
        {
            return LendingErrors.NotFound;
        }

        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, warehouseId.Value, ct);
        if (scope.IsFailure)
        {
            return scope.Error;
        }

        if (owner != AttachmentOwnerType.Lending && kind == AttachmentKind.Pledge)
        {
            return DomainErrors.ValueInvalid;
        }

        string extension = Path.GetExtension(command.OriginalFileName).ToLowerInvariant();
        if (!FileSignatures.Matches(extension, command.Content))
        {
            return LendingLegacyCodes.ProofContentMismatch;
        }

        PendingFileWrite pending = await fileStorage.WriteTempAsync("Inventory", $"Lending{owner}", command.OwnerId, extension, command.Content, ct);
        Attachment file = Attachment.Create(
            owner, command.OwnerId, kind, command.OriginalFileName, pending.RelativePath, FileSignatures.ContentTypeFor(extension),
            command.Content.LongLength, pending.Sha256, Guid.Parse(currentUser.UserId!)).ValueOrThrow();
        db.Attachments.Add(file);
        if (lending is not null && kind == AttachmentKind.Pledge)
        {
            if (lending.PledgeAttachmentId is { } previous
                && await db.Attachments.FirstOrDefaultAsync(a => a.Id == previous, ct) is { } old)
            {
                old.MarkRemoved();
            }

            Result attached = lending.AttachPledge(file.Id);
            if (attached.IsFailure)
            {
                await fileStorage.DeleteAsync(pending, ct);
                return attached.Error;
            }
        }

        bool committed = false;
        try
        {
            await db.SaveChangesAsync(ct);
            committed = true;
        }
        finally
        {
            if (committed)
            {
                fileStorage.Commit(pending);
            }
            else
            {
                await fileStorage.DeleteAsync(pending, ct);
            }
        }

        return file.Id;
    }
}

/// <summary>Download a lending / return / retirement attachment - visible when its document is in the caller's scope.</summary>
internal sealed class GetLendingAttachmentFileHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, IFileStorage fileStorage, ICurrentUser currentUser)
    : IQueryHandler<GetLendingAttachmentFileQuery, LendingFileRef>
{
    public async Task<Result<LendingFileRef>> HandleAsync(GetLendingAttachmentFileQuery q, CancellationToken ct = default)
    {
        Attachment? a = await db.Attachments.AsNoTracking().FirstOrDefaultAsync(x => x.Id == q.AttachmentId && x.IsActive, ct);
        if (a is null)
        {
            return Result.Failure<LendingFileRef>(LendingErrors.NotFound);
        }

        bool visible = a.OwnerType switch
        {
            AttachmentOwnerType.Lending => await db.Lendings.ApplyWarehouseScope(warehouseContext).AnyAsync(l => l.Id == a.OwnerId, ct),
            AttachmentOwnerType.LendingReturn => await db.LendingReturns.ApplyWarehouseScope(db.Lendings, warehouseContext).AnyAsync(r => r.Id == a.OwnerId, ct),
            _ => await db.RetirementRequests.ApplyWarehouseScope(warehouseContext).AnyAsync(r => r.Id == a.OwnerId, ct),
        };
        // LR-FIX-2 (D15): a pledge of a lending with a health purpose is 404 without Health, like its purpose.
        if (visible && a.OwnerType == AttachmentOwnerType.Lending && a.Kind == AttachmentKind.Pledge && !LendingPurpose.CanSeeHealth(currentUser))
        {
            visible = !await db.Lendings.AnyAsync(l => l.Id == a.OwnerId && l.PurposeIsSensitive, ct);
        }

        return visible
            ? Result.Success(new LendingFileRef(fileStorage.ResolveFullPath(a.RelativePath), a.ContentType, a.OriginalName))
            : Result.Failure<LendingFileRef>(LendingErrors.NotFound);
    }
}

/// <summary>Plan §10 «إقرار استلام عهدة» (A4, Arabic) through <c>BuildingBlocks.Documents</c> (QuestPDF, D-L15): the
/// association header, LND number, household number + name, receiver, units table, purpose, period, the pledge text,
/// signatures. Printed from the Draft (or later).</summary>
internal sealed class GetLendingPledgePdfHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, IFamilyDirectory families, IOrganizationBrandingSource brandingSource, TimeProvider timeProvider,
    ICurrentUser currentUser)
    : IQueryHandler<GetLendingPledgePdfQuery, LendingFile>
{
    public const string PledgeText =
        "يقر المستلم بأن الأجهزة المذكورة عهدة مُعارة من الجمعية وليست تمليكًا، ويتعهد بالمحافظة عليها وإعادتها في الموعد المحدد " +
        "أو عند طلب الجمعية، وبإبلاغ الجمعية فور حدوث أي تلف أو فقد.";

    public async Task<Result<LendingFile>> HandleAsync(GetLendingPledgePdfQuery q, CancellationToken ct = default)
    {
        LendingEntity? l = await db.Lendings.ApplyWarehouseScope(warehouseContext).AsNoTracking().FirstOrDefaultAsync(x => x.Id == q.Id, ct);
        if (l is null)
        {
            return Result.Failure<LendingFile>(LendingErrors.NotFound);
        }

        FamilyRef? family = (await families.GetAsync([l.FamilyId], ct)).FirstOrDefault();
        BeneficiaryRef? member = l.BeneficiaryId is { } memberId ? (await families.GetBeneficiariesByIdAsync([memberId], ct)).FirstOrDefault() : null;
        List<LendingItemDetail> items = await LendingLines.ReadAsync(db, [l.Id], ct);
        string purpose = LendingPurpose.Show(l.Purpose, l.PurposeIsSensitive, LendingPurpose.CanSeeHealth(currentUser));
        string period = l.PeriodType == LendingPeriodType.Open
            ? "مفتوحة حتى الإرجاع أو طلب الجمعية"
            : $"حتى تاريخ {LendingWrites.Date(l.ExpectedReturnDate)}";
        string today = LendingWrites.Date(OrganizationCalendar.Today(timeProvider));
        var model = new DocumentModel(
            new PdfPageInfo("إقرار استلام عهدة", l.Number, l.Number, $"{l.Number} · {today}", "عهدة مُعارة - ليست تمليكًا",
                currentUser.DisplayName, timeProvider.GetUtcNow().UtcDateTime),
            [
                new DocTitle("إقرار استلام عهدة مُعارة", []),
                new DocKeyValues([
                    ("رقم الإعارة", l.Number), ("التاريخ", LendingWrites.Date(l.LentOn)),
                    ("الأسرة", family is null ? "—" : $"{family.Number} - {family.FullNameAr}"), ("الفرد", member?.FullNameAr ?? "—"),
                    ("المستلم", l.ReceiverName),
                    ("الرقم القومي للمستلم", l.ReceiverNationalId ?? "—"), ("هاتف المستلم", l.ReceiverPhone ?? "—"),
                    ("الغرض", purpose), ("المدة", period),
                ]),
                new DocSection(1, "الأجهزة"),
                new DocTable(
                    [new PdfColumn("رقم الجهاز", 2), new PdfColumn("الصنف", 3), new PdfColumn("الرقم التسلسلي", 2), new PdfColumn("الحالة عند التسليم", 2)],
                    [.. items.Select(i => (IReadOnlyList<string>)[i.UnitNumber, i.ProductNameAr, i.SerialNumber ?? "—", i.ConditionOutAr])]),
                new DocSection(2, "الإقرار"),
                new DocText(PledgeText, DocTextStyle.Bold),
                new DocColumns([
                    [new DocText("توقيع المستلم: ........................"), new DocText($"الاسم: {l.ReceiverName}")],
                    [new DocText("توقيع أمين المخزن: ........................"), new DocText($"التاريخ: {today}")],
                ]),
            ]);
        byte[] pdf = PdfDocumentRenderer.Render(model, await brandingSource.GetAsync(ct));
        return Result.Success(new LendingFile(pdf, "application/pdf", $"إقرار-{l.Number}.pdf"));
    }
}
