using Beneficiaries.Contracts.Needs;
using BuildingBlocks;
using Inventory.Contracts;
using Inventory.Contracts.Lending;
using Inventory.Domain.Attachments;
using Inventory.Domain.Lending;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Infrastructure.Lendings;

/// <summary>
/// LR (plan §7.1): <see cref="ILendingDirectory"/>. Org-wide by design - the Beneficiaries pages show a household's lending to a
/// Beneficiaries.View user, who holds no warehouse scope; nothing here returns a unit value. <see cref="FamilyLendingItem.CanManage"/>
/// is the caller's Inventory.Lending.Manage AND write scope on the lending's warehouse (the row's action buttons).
/// <para><b>Health (D15):</b> for a caller without Members.Health, every household read leaves out the lendings
/// <see cref="HiddenAsync"/> names, before it counts or pages. <see cref="GetCurrentHolderAsync"/> and <see cref="BySupplierAsync"/> are
/// not household reads and are not filtered.</para>
/// <para><b>AMS0002 (non-handler list):</b> every method is an org-wide read of one household's (or one donor's) lending, gated by
/// the Beneficiaries / Suppliers route that calls it (the <c>IFamilySponsorshipReader</c> precedent).</para>
/// </summary>
internal sealed class LendingDirectory(
    InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, TimeProvider timeProvider,
    BuildingBlocks.Web.Files.IFileStorage fileStorage, INeedDirectory needs)
    : ILendingDirectory
{
    /// <summary>An object-initializer row (not a positional record): EF can filter and order on its members after the projection.</summary>
    private sealed class Row
    {
        public Guid LendingId { get; init; }
        public string Number { get; init; } = "";
        public LendingStatus LendingStatus { get; init; }
        public Guid ItemId { get; init; }
        public Guid UnitId { get; init; }
        public string UnitNumber { get; init; } = "";
        public Guid ProductId { get; init; }
        public string ProductNameAr { get; init; } = "";
        public string? SerialNumber { get; init; }
        public Guid? BeneficiaryId { get; init; }
        public string Purpose { get; init; } = "";
        public Guid WarehouseId { get; init; }
        public DateOnly LentOn { get; init; }
        public LendingPeriodType PeriodType { get; init; }
        public DateOnly? Expected { get; init; }
        public DateOnly? ReturnedOn { get; init; }
        public UnitCondition ConditionOut { get; init; }
        public UnitCondition? ConditionIn { get; init; }
        public DateTime? ClosedAtUtc { get; init; }
        public LendingItemOutcome? Outcome { get; init; }
        public Guid? ReturnId { get; init; }
        public string? ReturnNumber { get; init; }
        public Guid FamilyId { get; init; }
        public Guid? NeedId { get; init; }
    }

#pragma warning disable AMS0002 // org-wide household / donor reads behind the Beneficiaries / Suppliers routes - see class doc
    private IQueryable<Row> Rows(IReadOnlyCollection<Guid> familyIds) =>
        from i in db.LendingItems
        join l in db.Lendings on i.LendingId equals l.Id
        join u in db.LendableUnits on i.UnitId equals u.Id
        join p in db.Items on u.ProductId equals p.Id
        where familyIds.Contains(l.FamilyId) && i.HandedOverAtUtc != null
        select new Row
        {
            LendingId = l.Id,
            Number = l.Number,
            LendingStatus = l.Status,
            ItemId = i.Id,
            UnitId = u.Id,
            UnitNumber = u.UnitNumber,
            ProductId = p.Id,
            ProductNameAr = p.NameAr,
            SerialNumber = u.SerialNumber,
            BeneficiaryId = l.BeneficiaryId,
            Purpose = l.Purpose,
            WarehouseId = l.WarehouseId,
            LentOn = l.LentOn,
            PeriodType = l.PeriodType,
            Expected = l.ExpectedReturnDate,
            ReturnedOn = i.ReturnedOn,
            ConditionOut = i.ConditionOut,
            ConditionIn = db.LendingReturnItems.Where(r => r.LendingItemId == i.Id).Select(r => (UnitCondition?)r.ConditionIn).FirstOrDefault(),
            ClosedAtUtc = i.ClosedAtUtc,
            Outcome = i.Outcome,
            ReturnId = i.ReturnId,
            ReturnNumber = db.LendingReturns.Where(r => r.Id == i.ReturnId).Select(r => r.Number).FirstOrDefault(),
            FamilyId = l.FamilyId,
            NeedId = l.NeedId,
        };
#pragma warning restore AMS0002

    /// <summary>
    /// The one health rule of the household reads: which of these lendings the caller must not know about. None with Members.Health, and
    /// then no query runs. Without it, a lending is hidden when its purpose is marked as health data, or when it was made for a need the
    /// caller can't see now. The mark alone is not enough: it is written once, and a category can become sensitive later. A need that
    /// does not come back counts as hidden.
    /// </summary>
    private async Task<Guid[]> HiddenAsync(IQueryable<Domain.Lending.Lending> lendings, CancellationToken ct)
    {
        if (LendingPurpose.CanSeeHealth(currentUser))
        {
            return [];
        }

        var candidates = await lendings.Where(l => l.PurposeIsSensitive || l.NeedId != null)
            .Select(l => new { l.Id, l.NeedId, l.PurposeIsSensitive }).ToListAsync(ct);
        Guid[] needIds = [.. candidates.Where(l => !l.PurposeIsSensitive).Select(l => l.NeedId).OfType<Guid>().Distinct()];
        HashSet<Guid> visible = [.. (await needs.GetAsync(needIds, includeSensitive: false, ct)).Select(n => n.Id)];
        return [.. candidates.Where(l => l.PurposeIsSensitive || l.NeedId is Guid need && !visible.Contains(need)).Select(l => l.Id)];
    }

#pragma warning disable AMS0002 // org-wide household / donor reads behind the Beneficiaries / Suppliers routes - see class doc
    public async Task<FamilyLendingSummary> GetFamilySummaryAsync(IReadOnlyCollection<Guid> familyIds, CancellationToken ct = default)
    {
        DateOnly today = OrganizationCalendar.Today(timeProvider);
        LendingDueSettings due = await LendingDue.SettingsAsync(db, ct);
        Guid[] hidden = await HiddenAsync(db.Lendings.Where(l => familyIds.Contains(l.FamilyId)), ct);
        List<Row> rows = await Rows(familyIds).Where(r => !hidden.Contains(r.LendingId)).ToListAsync(ct);
        List<Row> open = [.. rows.Where(r => r.ClosedAtUtc is null)];
        List<Row> returned = [.. rows.Where(r => r.Outcome == LendingItemOutcome.Returned)];
        return new FamilyLendingSummary(
            open.Count,
            open.Count(r => LendingDue.IsOverdue(r.LendingStatus, r.PeriodType, r.Expected, today)),
            open.Count(r => r.PeriodType == LendingPeriodType.Open),
            open.Count(r => LendingDue.IsDueSoon(r.LendingStatus, r.PeriodType, r.Expected, today, due)),
            rows.Count,
            returned.Count(r => !Late(r)),
            returned.Count(Late),
            rows.Count(r => r.Outcome == LendingItemOutcome.Lost),
            rows.Count(r => r.Outcome == LendingItemOutcome.Retired || r.ConditionIn == UnitCondition.Damaged),
            rows.Count == 0 ? null : rows.Max(r => r.LentOn),
            rows.Where(r => r.ReturnedOn is not null).Select(r => r.ReturnedOn).DefaultIfEmpty().Max());
    }
#pragma warning restore AMS0002

#pragma warning disable AMS0002 // org-wide household / donor reads behind the Beneficiaries / Suppliers routes - see class doc
    public async Task<(IReadOnlyList<FamilyLendingItem> Items, int Total)> GetFamilyItemsAsync(
        IReadOnlyCollection<Guid> familyIds, Guid? memberId, string state, DateOnly? from, DateOnly? to, int? page, int? pageSize, CancellationToken ct = default)
    {
        Guid[] hidden = await HiddenAsync(db.Lendings.Where(l => familyIds.Contains(l.FamilyId)), ct);
        IQueryable<Row> q = Rows(familyIds).Where(r => !hidden.Contains(r.LendingId));
        if (memberId is { } m)
        {
            q = q.Where(r => r.BeneficiaryId == m);
        }

        q = state switch
        {
            "open" => q.Where(r => r.ClosedAtUtc == null),
            "closed" => q.Where(r => r.ClosedAtUtc != null),
            _ => q,
        };
        if (from is { } f)
        {
            q = q.Where(r => r.LentOn >= f);
        }

        if (to is { } t)
        {
            q = q.Where(r => r.LentOn <= t);
        }

        q = q.OrderByDescending(r => r.LentOn).ThenByDescending(r => r.Number).ThenBy(r => r.UnitNumber).ThenBy(r => r.ItemId);
        int total = await q.CountAsync(ct);
        if (page is { } p)
        {
            int size = Math.Clamp(pageSize ?? 20, 1, 200);
            q = q.Skip(p * size).Take(size);
        }

        DateOnly today = OrganizationCalendar.Today(timeProvider);
        LendingDueSettings due = await LendingDue.SettingsAsync(db, ct);
        bool manager = currentUser.HasPermission(InventoryPermissions.Lending.Manage);
        List<Row> rows = await q.ToListAsync(ct);
        return ([.. rows.Select(r => new FamilyLendingItem(
            r.LendingId, r.Number, r.LendingStatus.ToString(), r.ItemId, r.UnitId, r.UnitNumber, r.ProductId, r.ProductNameAr, r.SerialNumber,
            r.BeneficiaryId, r.Purpose, r.WarehouseId, r.LentOn, r.PeriodType.ToString(), LendingLabels.Ar(r.PeriodType), r.Expected,
            r.ReturnedOn, (r.ReturnedOn ?? today).DayNumber - r.LentOn.DayNumber, r.ConditionOut.ToString(), LendingLabels.Ar(r.ConditionOut),
            r.ConditionIn?.ToString(), r.ConditionIn is { } ci ? LendingLabels.Ar(ci) : null, r.ClosedAtUtc is null ? "open" : "closed",
            r.Outcome?.ToString(), OutcomeAr(r), r.ReturnId, r.ReturnNumber,
            r.ClosedAtUtc is null && LendingDue.IsOverdue(r.LendingStatus, r.PeriodType, r.Expected, today),
            r.ClosedAtUtc is null && LendingDue.IsDueSoon(r.LendingStatus, r.PeriodType, r.Expected, today, due),
            r.ClosedAtUtc is null && LendingDue.IsOpenFollowUp(r.LendingStatus, r.PeriodType, r.LentOn, today, due),
            Late(r), manager && (warehouseContext.CanOperateAllWarehouses || warehouseContext.KeptWarehouseIds.Contains(r.WarehouseId)), r.FamilyId, r.NeedId))], total);
    }
#pragma warning restore AMS0002

    /// <summary>
    /// The documents of these events that lead to a lending the caller may see. An event's lending comes from its document, not from its
    /// family: a merge moves an open lending to the other family, and its old events stay. A handover, a period change or an opening loan
    /// names the lending; a return names the return; a retirement or a found unit names the retirement request the return raised. A
    /// document that leads to no lending is not here: nothing says what it was for.
    /// </summary>
#pragma warning disable AMS0002 // org-wide household / donor reads behind the Beneficiaries / Suppliers routes - see class doc
    private async Task<Guid[]> VisibleDocumentsAsync(IQueryable<LendableUnitEvent> events, CancellationToken ct)
    {
        IQueryable<Guid> ids = events.Where(e => e.DocumentId != null).Select(e => e.DocumentId!.Value);
        var documents = await db.Lendings.Where(l => ids.Contains(l.Id)).Select(l => new { l.Id, LendingId = l.Id })
            .Concat(db.LendingReturns.Where(r => ids.Contains(r.Id)).Select(r => new { r.Id, r.LendingId }))
            .Concat(db.RetirementRequests.Where(t => ids.Contains(t.Id))
                .Join(db.LendingReturns, t => t.SourceReturnId, r => r.Id, (t, r) => new { t.Id, r.LendingId }))
            .ToListAsync(ct);
        Guid[] lendingIds = [.. documents.Select(d => d.LendingId).Distinct()];
        Guid[] hidden = await HiddenAsync(db.Lendings.Where(l => lendingIds.Contains(l.Id)), ct);
        return [.. documents.Where(d => !hidden.Contains(d.LendingId)).Select(d => d.Id)];
    }
#pragma warning restore AMS0002

#pragma warning disable AMS0002 // org-wide household / donor reads behind the Beneficiaries / Suppliers routes - see class doc
    public async Task<(IReadOnlyList<FamilyLendingEvent> Items, int Total)> GetFamilyEventsAsync(
        IReadOnlyCollection<Guid> familyIds, int? page, int? pageSize, CancellationToken ct = default)
    {
        IQueryable<LendableUnitEvent> events = db.LendableUnitEvents.Where(e => e.FamilyId != null && familyIds.Contains(e.FamilyId.Value));
        if (!LendingPurpose.CanSeeHealth(currentUser))
        {
            Guid[] visible = await VisibleDocumentsAsync(events, ct);
            events = events.Where(e => e.DocumentId != null && visible.Contains(e.DocumentId.Value));
        }

        var q = from e in events
                join u in db.LendableUnits on e.UnitId equals u.Id
                join p in db.Items on u.ProductId equals p.Id
                orderby e.OccurredAtUtc descending, e.Id descending
                select new { e.Id, e.OccurredAtUtc, e.EventType, u.UnitNumber, p.NameAr, e.DocumentType, e.DocumentId, e.DocumentNumber, e.BeneficiaryId, e.Note };
        int total = await q.CountAsync(ct);
        int size = Math.Clamp(pageSize ?? 20, 1, 200);
        var rows = await q.Skip((page ?? 0) * size).Take(size).ToListAsync(ct);
        return ([.. rows.Select(e => new FamilyLendingEvent(
            e.Id, e.OccurredAtUtc, e.EventType.ToString(), LendingLabels.Ar(e.EventType), e.UnitNumber, e.NameAr, e.DocumentType, e.DocumentId,
            e.DocumentNumber, e.BeneficiaryId, e.Note))], total);
    }
#pragma warning restore AMS0002

#pragma warning disable AMS0002 // org-wide household / donor reads behind the Beneficiaries / Suppliers routes - see class doc
    public async Task<IReadOnlyList<FamilyPledge>> GetFamilyAttachmentsAsync(IReadOnlyCollection<Guid> familyIds, CancellationToken ct = default)
    {
        Guid[] hidden = await HiddenAsync(db.Lendings.Where(l => familyIds.Contains(l.FamilyId)), ct);
        var rows = await (from a in db.Attachments
                          join l in db.Lendings on a.OwnerId equals l.Id
                          where a.OwnerType == AttachmentOwnerType.Lending && a.Kind == AttachmentKind.Pledge && a.IsActive && familyIds.Contains(l.FamilyId)
                              && !hidden.Contains(l.Id)
                          orderby a.CreatedAtUtc descending
                          select new { a.Id, LendingId = l.Id, l.Number, a.OriginalName, a.CreatedAtUtc }).ToListAsync(ct);
        return [.. rows.Select(r => new FamilyPledge(r.Id, r.LendingId, r.Number, r.OriginalName, r.CreatedAtUtc))];
    }
#pragma warning restore AMS0002

#pragma warning disable AMS0002 // org-wide household / donor reads behind the Beneficiaries / Suppliers routes - see class doc
    public async Task<FamilyPledgeFile?> GetPledgeFileAsync(IReadOnlyCollection<Guid> familyIds, Guid attachmentId, CancellationToken ct = default)
    {
        var a = await (from x in db.Attachments
                       join l in db.Lendings on x.OwnerId equals l.Id
                       where x.Id == attachmentId && x.OwnerType == AttachmentOwnerType.Lending && x.Kind == AttachmentKind.Pledge && x.IsActive
                           && familyIds.Contains(l.FamilyId)
                       select new { x.RelativePath, x.ContentType, x.OriginalName, LendingId = l.Id }).FirstOrDefaultAsync(ct);
        return a is null || (await HiddenAsync(db.Lendings.Where(l => l.Id == a.LendingId), ct)).Length > 0
            ? null
            : new FamilyPledgeFile(fileStorage.ResolveFullPath(a.RelativePath), a.ContentType, a.OriginalName);
    }
#pragma warning restore AMS0002

#pragma warning disable AMS0002 // org-wide household / donor reads behind the Beneficiaries / Suppliers routes - see class doc
    public async Task<IReadOnlyDictionary<Guid, FamilyLendingCounts>> OpenCountsAsync(IReadOnlyCollection<Guid>? familyIds, CancellationToken ct = default)
    {
        DateOnly today = OrganizationCalendar.Today(timeProvider);
        IQueryable<Domain.Lending.Lending> lendings = familyIds is null ? db.Lendings : db.Lendings.Where(l => familyIds.Contains(l.FamilyId));
        Guid[] hidden = await HiddenAsync(
            lendings.Where(l => db.LendingItems.Any(i => i.LendingId == l.Id && i.HandedOverAtUtc != null && i.ClosedAtUtc == null)), ct);
        lendings = lendings.Where(l => !hidden.Contains(l.Id));
        var q = from i in db.LendingItems
                join l in lendings on i.LendingId equals l.Id
                where i.HandedOverAtUtc != null && i.ClosedAtUtc == null
                select new { l.FamilyId, l.PeriodType, l.ExpectedReturnDate, l.Status };
        var grouped = await q.GroupBy(x => x.FamilyId).Select(g => new
        {
            g.Key,
            Open = g.Count(),
            OpenEnded = g.Count(x => x.PeriodType == LendingPeriodType.Open),
        }).ToListAsync(ct);

        // LR-FIX-1 (R7): overdue through the one predicate, LendingDue.WhereOverdue.
        IQueryable<Domain.Lending.Lending> overdueLendings = LendingDue.WhereOverdue(lendings, today);
        Dictionary<Guid, int> overdue = await (from i in db.LendingItems
                                               join l in overdueLendings on i.LendingId equals l.Id
                                               where i.HandedOverAtUtc != null && i.ClosedAtUtc == null
                                               group i by l.FamilyId into g
                                               select new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        return grouped.ToDictionary(g => g.Key, g => new FamilyLendingCounts(g.Key, g.Open, overdue.GetValueOrDefault(g.Key), g.OpenEnded));
    }
#pragma warning restore AMS0002

#pragma warning disable AMS0002 // org-wide household / donor reads behind the Beneficiaries / Suppliers routes - see class doc
    public async Task<IReadOnlyDictionary<Guid, int>> GetMemberOpenCountsAsync(IReadOnlyCollection<Guid> memberIds, CancellationToken ct = default)
    {
        IQueryable<Domain.Lending.Lending> lendings = db.Lendings.Where(l => l.BeneficiaryId != null && memberIds.Contains(l.BeneficiaryId.Value));
        Guid[] hidden = await HiddenAsync(lendings, ct);
        return (await (from i in db.LendingItems
                       join l in lendings on i.LendingId equals l.Id
                       where i.HandedOverAtUtc != null && i.ClosedAtUtc == null && !hidden.Contains(l.Id)
                       group i by l.BeneficiaryId!.Value into g
                       select new { g.Key, N = g.Count() }).ToListAsync(ct)).ToDictionary(x => x.Key, x => x.N);
    }
#pragma warning restore AMS0002

#pragma warning disable AMS0002 // org-wide household / donor reads behind the Beneficiaries / Suppliers routes - see class doc
    public async Task<IReadOnlyList<UnitHolderRef>> GetCurrentHolderAsync(IReadOnlyCollection<Guid> unitIds, CancellationToken ct = default) =>
        await (from i in db.LendingItems
               join l in db.Lendings on i.LendingId equals l.Id
               where unitIds.Contains(i.UnitId) && i.HandedOverAtUtc != null && i.ClosedAtUtc == null
               select new UnitHolderRef(i.UnitId, l.Id, l.Number, l.FamilyId, l.BeneficiaryId)).ToListAsync(ct);
#pragma warning restore AMS0002

#pragma warning disable AMS0002 // org-wide household / donor reads behind the Beneficiaries / Suppliers routes - see class doc
    public async Task<SupplierLendingUnits> BySupplierAsync(Guid supplierId, CancellationToken ct = default)
    {
        var units = await db.LendableUnits.Where(u => u.SupplierId == supplierId && u.Status != LendableUnitStatus.Voided)
            .Join(db.Items, u => u.ProductId, p => p.Id, (u, p) => new { u.Id, u.ProductId, p.NameAr, u.Status, u.TimesLent }).ToListAsync(ct);
        List<Guid> unitIds = [.. units.Select(u => u.Id)];
        int households = await db.LendingItems.Where(i => unitIds.Contains(i.UnitId) && i.HandedOverAtUtc != null)
            .Join(db.Lendings, i => i.LendingId, l => l.Id, (i, l) => l.FamilyId).Distinct().CountAsync(ct);
        return new SupplierLendingUnits(
            units.Count, units.Count(u => u.Status == LendableUnitStatus.Available), units.Count(u => u.Status == LendableUnitStatus.OnLoan),
            units.Sum(u => u.TimesLent), households, units.Count(u => u.Status == LendableUnitStatus.Retired),
            [.. units.GroupBy(u => (u.ProductId, u.NameAr)).OrderBy(g => g.Key.NameAr).Select(g => new SupplierProductUnits(
                g.Key.ProductId, g.Key.NameAr, g.Count(), g.Count(u => u.Status == LendableUnitStatus.OnLoan),
                g.Count(u => u.Status == LendableUnitStatus.Retired), g.Sum(u => u.TimesLent)))]);
    }
#pragma warning restore AMS0002

    private static bool Late(Row r) =>
        r.Outcome == LendingItemOutcome.Returned && r.PeriodType == LendingPeriodType.Fixed && r.Expected is { } e && r.ReturnedOn is { } d && d > e;

    private static string? OutcomeAr(Row r) => r.Outcome switch
    {
        null => null,
        LendingItemOutcome.Returned when Late(r) => "أُعيد متأخرًا",
        LendingItemOutcome.Returned when r.ConditionIn == UnitCondition.Damaged => "تالف",
        { } o => LendingLabels.Ar(o),
    };
}
