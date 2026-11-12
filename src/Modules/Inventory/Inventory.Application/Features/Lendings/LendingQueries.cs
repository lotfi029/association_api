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
    public GetLendingsValidator()
    {
        RuleFor(q => q.Status).Must(s => EnumInput.TryParseDefined<LendingStatus>(s, out _)).When(q => q.Status is not null).WithMessage("حالة الإعارة غير صالحة.");
        RuleFor(q => q.PeriodType).Must(s => EnumInput.TryParseDefined<LendingPeriodType>(s, out _)).When(q => q.PeriodType is not null).WithMessage("نوع المدة غير صالح.");
        RuleFor(q => q.Due).Must(d => d is "overdue" or "dueSoon" or "openFollowUp").When(q => q.Due is not null).WithMessage("قيمة الاستحقاق غير صالحة.");
        RuleFor(q => q).Must(q => q.From is null || q.To is null || q.From <= q.To).WithMessage("تاريخ البداية بعد تاريخ النهاية.");
        RuleFor(q => q.Search).MaximumLength(100);
        LendingPaging.Rules(this, q => q.Page, q => q.PageSize);
    }
}

/// <summary>The lending rows of every list (Inventory, the household's tab) - one projection; the due flags are computed with
/// the organisation's today passed in (owner review R7), never stored.</summary>
internal static class LendingRows
{
    public static async Task<List<LendingSummary>> ToSummariesAsync(
        InventoryDbContext db, IQueryable<LendingEntity> lendings, DateOnly today, LendingDueSettings due, CancellationToken ct)
    {
        var rows = await lendings.Select(l => new
        {
            l.Id,
            l.Number,
            l.FamilyId,
            l.BeneficiaryId,
            l.NeedLineId,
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
            Units = db.LendingItems.Count(i => i.LendingId == l.Id && i.Outcome != LendingItemOutcome.Cancelled),
            Open = db.LendingItems.Count(i => i.LendingId == l.Id && i.HandedOverAtUtc != null && i.ClosedAtUtc == null),
        }).ToListAsync(ct);
        return [.. rows.Select(l => new LendingSummary(
            l.Id, l.Number, l.FamilyId, l.BeneficiaryId, l.NeedLineId, l.WarehouseId, l.Purpose, l.PeriodType.ToString(), LendingLabels.Ar(l.PeriodType),
            l.LentOn, l.ExpectedReturnDate, l.ActualEndDate, l.Status.ToString(), LendingLabels.Ar(l.Status), l.Units, l.Open,
            LendingDue.IsOverdue(l.Status, l.PeriodType, l.ExpectedReturnDate, today),
            LendingDue.IsDueSoon(l.Status, l.PeriodType, l.ExpectedReturnDate, today, due),
            LendingDue.IsOpenFollowUp(l.Status, l.PeriodType, l.LentOn, today, due),
            LendingDue.DaysOut(l.Status, l.LentOn, l.ActualEndDate, today), l.IsHistorical, l.ReceiverName, l.ReceiverPhone, l.HandedOverAtUtc, l.IsOpening))];
    }
}

/// <summary>Inventory.Lending.View - GET /api/inventory/lendings (RP2 shape): status, period type, due, the §2.7 pair, household,
/// product, lent-on range, search (number / receiver). Newest first.</summary>
internal sealed class GetLendingsHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, TimeProvider timeProvider, ICurrentUser currentUser, INeedLineDirectory needLines)
    : IQueryHandler<GetLendingsQuery, IReadOnlyList<LendingSummary>>
{
    public async Task<Result<IReadOnlyList<LendingSummary>>> HandleAsync(GetLendingsQuery q, CancellationToken ct = default)
    {
        DateOnly today = OrganizationCalendar.Today(timeProvider);
        LendingDueSettings due = await LendingDue.SettingsAsync(db, ct);
        IQueryable<LendingEntity> lendings = db.Lendings.ApplyWarehouseScope(warehouseContext);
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
            _ => lendings,
        };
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

        lendings = lendings.OrderByDescending(l => l.Number).ThenBy(l => l.Id);
        int total = await lendings.CountAsync(ct);
        if (q.Page is { } page)
        {
            int size = q.PageSize ?? OptionalPaging.DefaultPageSize;
            lendings = lendings.Skip(page * size).Take(size);
        }

        List<LendingSummary> rows = await LendingRows.ToSummariesAsync(db, lendings, today, due, ct);
        HashSet<Guid> hidden = await LendingPurpose.HiddenLinesAsync(needLines, currentUser, rows.Select(r => r.NeedLineId), ct);
        rows = [.. rows.Select(r => r with { Purpose = LendingPurpose.Show(r.Purpose, r.NeedLineId, hidden) })];
        return Result.Success<IReadOnlyList<LendingSummary>>(new PagedList<LendingSummary>(rows, total));
    }
}

internal sealed class GetLendingHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, TimeProvider timeProvider, ICurrentUser currentUser, INeedLineDirectory needLines)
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
        LendingSummary summary = (await LendingRows.ToSummariesAsync(db, one, today, await LendingDue.SettingsAsync(db, ct), ct))[0];
        HashSet<Guid> hidden = await LendingPurpose.HiddenLinesAsync(needLines, currentUser, [summary.NeedLineId], ct);
        summary = summary with { Purpose = LendingPurpose.Show(summary.Purpose, summary.NeedLineId, hidden) };
        List<LendingItemDetail> items = await LendingLines.ReadAsync(db, [lending.Id], ct);
        List<PeriodChangeItem> changes = [.. (await db.LendingPeriodChanges.Where(c => c.LendingId == lending.Id).OrderBy(c => c.AtUtc).ToListAsync(ct))
            .Select(c => new PeriodChangeItem(c.Id, c.ChangeType.ToString(), LendingLabels.Ar(c.ChangeType), c.OldPeriodType.ToString(), c.OldDate,
                c.NewPeriodType.ToString(), c.NewDate, c.Reason, c.ByEmployeeId, c.AtUtc))];
        List<LendingReturnSummary> returns = await db.LendingReturns.Where(r => r.LendingId == lending.Id).OrderBy(r => r.ReturnedOn).ThenBy(r => r.Number)
            .Select(r => new LendingReturnSummary(r.Id, r.Number, r.ReturnedOn, r.ReturnedByName, r.WarehouseId, db.LendingReturnItems.Count(i => i.ReturnId == r.Id)))
            .ToListAsync(ct);
        List<LendingAttachmentItem> attachments = await db.LendingAttachments
            .Where(a => a.OwnerType == LendingAttachmentOwner.Lending && a.OwnerId == lending.Id && a.IsActive).OrderBy(a => a.CreatedAtUtc)
            .Select(a => new LendingAttachmentItem(a.Id, a.Kind.ToString(), a.OriginalName, a.ContentType, a.SizeBytes, a.CreatedAtUtc)).ToListAsync(ct);
        // LR-FIX-2 (D15): the signed pledge of a lending on a sensitive need line carries its purpose - not for a reader without Health.
        if (hidden.Count > 0)
        {
            attachments = [.. attachments.Where(a => a.Kind != nameof(LendingAttachmentKind.Pledge))];
        }

        return Result.Success(new LendingDetail(
            summary, lending.ReceiverNationalId, hidden.Count > 0 ? null : lending.PledgeAttachmentId, // RVF: hidden with the pledge
            lending.CreatedByEmployeeId, lending.HandedOverByEmployeeId,
            lending.CancelReason, lending.Notes, lending.MergedFromFamilyId, items, changes, returns, attachments));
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
            .Join(db.Products, x => x.u.ProductId, p => p.Id, (x, p) => new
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
        int? product = await db.Products.Where(p => q.ProductIds.Contains(p.Id) && p.DefaultLoanDays != null).MinAsync(p => p.DefaultLoanDays, ct);
        return Result.Success(new LendingPeriodDefault(
            product ?? setting, await InventorySettingsReader.GetIntAsync(db, SettingKeys.LendingDueSoonDays, 7, ct),
            await InventorySettingsReader.GetBoolAsync(db, SettingKeys.LendingPledgeRequired, true, ct)));
    }
}

internal sealed class UploadLendingAttachmentValidator : AbstractValidator<UploadLendingAttachmentCommand>
{
    private static readonly string[] Allowed = [".pdf", ".jpg", ".jpeg", ".png"];

    public UploadLendingAttachmentValidator()
    {
        RuleFor(c => c.OwnerType).Must(o => EnumInput.TryParseDefined<LendingAttachmentOwner>(o, out _));
        RuleFor(c => c.Kind).Must(k => EnumInput.TryParseDefined<LendingAttachmentKind>(k, out _));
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
        EnumInput.TryParseDefined(command.OwnerType, out LendingAttachmentOwner owner);
        EnumInput.TryParseDefined(command.Kind, out LendingAttachmentKind kind);
        LendingEntity? lending = null;
        Guid? warehouseId = owner switch
        {
            LendingAttachmentOwner.Lending => (lending = await db.Lendings.ApplyWarehouseScope(warehouseContext).FirstOrDefaultAsync(l => l.Id == command.OwnerId, ct))?.WarehouseId,
            LendingAttachmentOwner.LendingReturn => await db.LendingReturns.ApplyWarehouseScope(db.Lendings, warehouseContext)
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

        if (owner != LendingAttachmentOwner.Lending && kind == LendingAttachmentKind.Pledge)
        {
            return DomainErrors.ValueInvalid;
        }

        string extension = Path.GetExtension(command.OriginalFileName).ToLowerInvariant();
        if (!FileSignatures.Matches(extension, command.Content))
        {
            return LendingLegacyCodes.ProofContentMismatch;
        }

        PendingFileWrite pending = await fileStorage.WriteTempAsync("Inventory", $"Lending{owner}", command.OwnerId, extension, command.Content, ct);
        LendingAttachment file = LendingAttachment.Create(
            owner, command.OwnerId, kind, command.OriginalFileName, pending.RelativePath, FileSignatures.ContentTypeFor(extension),
            command.Content.LongLength, pending.Sha256, Guid.Parse(currentUser.UserId!)).ValueOrThrow();
        db.LendingAttachments.Add(file);
        if (lending is not null && kind == LendingAttachmentKind.Pledge)
        {
            if (lending.PledgeAttachmentId is { } previous
                && await db.LendingAttachments.FirstOrDefaultAsync(a => a.Id == previous, ct) is { } old)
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
    InventoryDbContext db, IWarehouseContext warehouseContext, IFileStorage fileStorage, ICurrentUser currentUser, INeedLineDirectory needLines)
    : IQueryHandler<GetLendingAttachmentFileQuery, LendingFileRef>
{
    public async Task<Result<LendingFileRef>> HandleAsync(GetLendingAttachmentFileQuery q, CancellationToken ct = default)
    {
        LendingAttachment? a = await db.LendingAttachments.AsNoTracking().FirstOrDefaultAsync(x => x.Id == q.AttachmentId && x.IsActive, ct);
        if (a is null)
        {
            return Result.Failure<LendingFileRef>(LendingErrors.NotFound);
        }

        bool visible = a.OwnerType switch
        {
            LendingAttachmentOwner.Lending => await db.Lendings.ApplyWarehouseScope(warehouseContext).AnyAsync(l => l.Id == a.OwnerId, ct),
            LendingAttachmentOwner.LendingReturn => await db.LendingReturns.ApplyWarehouseScope(db.Lendings, warehouseContext).AnyAsync(r => r.Id == a.OwnerId, ct),
            _ => await db.RetirementRequests.ApplyWarehouseScope(warehouseContext).AnyAsync(r => r.Id == a.OwnerId, ct),
        };
        // LR-FIX-2 (D15): a pledge of a lending on a sensitive need line is 404 without Health, like its purpose.
        if (visible && a.OwnerType == LendingAttachmentOwner.Lending && a.Kind == LendingAttachmentKind.Pledge)
        {
            Guid? line = await db.Lendings.Where(l => l.Id == a.OwnerId).Select(l => l.NeedLineId).FirstOrDefaultAsync(ct);
            visible = (await LendingPurpose.HiddenLinesAsync(needLines, currentUser, [line], ct)).Count == 0;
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
    InventoryDbContext db, IWarehouseContext warehouseContext, IFamilyDirectory families, IConfiguration configuration, TimeProvider timeProvider,
    ICurrentUser currentUser, INeedLineDirectory needLines)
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
        List<LendingItemDetail> items = await LendingLines.ReadAsync(db, [l.Id], ct);
        string purpose = LendingPurpose.Show(l.Purpose, l.NeedLineId, await LendingPurpose.HiddenLinesAsync(needLines, currentUser, [l.NeedLineId], ct));
        string period = l.PeriodType == LendingPeriodType.Open
            ? "مفتوحة حتى الإرجاع أو طلب الجمعية"
            : $"حتى تاريخ {LendingWrites.Date(l.ExpectedReturnDate)}";
        string today = LendingWrites.Date(OrganizationCalendar.Today(timeProvider));
        var model = new DocumentModel(
            new PdfPageInfo("إقرار استلام عهدة", l.Number, l.Number, $"{l.Number} · {today}", "عهدة مُعارة - ليست تمليكًا"),
            [
                new DocTitle("إقرار استلام عهدة مُعارة", []),
                new DocKeyValues([
                    ("رقم الإعارة", l.Number), ("التاريخ", LendingWrites.Date(l.LentOn)),
                    ("المستفيد", family is null ? "—" : $"{family.Number} - {family.FullNameAr}"), ("المستلم", l.ReceiverName),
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
        byte[] pdf = PdfDocumentRenderer.Render(model, OrganizationBranding.From(configuration));
        return Result.Success(new LendingFile(pdf, "application/pdf", $"إقرار-{l.Number}.pdf"));
    }
}
