using System.Text.Json;
using BuildingBlocks;
using BuildingBlocks.Auditing;
using BuildingBlocks.Messaging;
using FluentValidation;
using Hr.Contracts;
using Hr.Contracts.Audit;
using Hr.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Hr.Application.Features.Audit;

internal sealed class GetAuditLogValidator : AbstractValidator<GetAuditLogQuery>
{
    public GetAuditLogValidator()
    {
        RuleFor(q => q.Page).InclusiveBetween(0, 100_000).WithMessage("رقم الصفحة غير صالح.");
        RuleFor(q => q.PageSize).InclusiveBetween(1, 200).WithMessage("حجم الصفحة يجب أن يكون بين 1 و200.");
        RuleFor(q => q.EntityName).MaximumLength(128).WithMessage("اسم السجل طويل جدًا.");
        RuleFor(q => q).Must(q => q.From is null || q.To is null || q.From <= q.To).WithName("To")
            .WithMessage("تاريخ النهاية يجب ألا يسبق تاريخ البداية.");
    }
}

/// <summary>
/// FIX-I3 - Identity.Audit.View (Admin only). The read-only audit log over <c>shared.audit_logs</c>: every module's rows,
/// newest first, filtered by actor, entity and an organisation-local date range, 0-based paging with <c>X-Total-Count</c>.
/// Each page's rows pass through the owning module's <see cref="IAuditRedactor"/> - Beneficiaries maps its renamed
/// entities (<c>AuditEntityNames</c>) and hides health rows exactly as the family history does unless the caller holds
/// <c>Members.Health</c>. The log is org-wide by design (an audit trail narrowed to the reader's departments would hide what
/// it exists to show), and its filter is the ACTOR (<see cref="GetAuditLogQuery.ActorId"/>), never a subject employee - so
/// no scope gate applies (AMS0002 (b) watches an <c>EmployeeId</c> member; there is none). Set-based: count, page, one
/// employee-directory call, one redactor call per module on the page.
/// </summary>
internal sealed class GetAuditLogHandler(HrDbContext db, IEnumerable<IAuditRedactor> redactors, IEmployeeDirectory employees)
    : IQueryHandler<GetAuditLogQuery, AuditLogPage>
{
    public async Task<Result<AuditLogPage>> HandleAsync(GetAuditLogQuery query, CancellationToken ct = default)
    {
        IQueryable<AuditLog> rows = db.Set<AuditLog>().AsNoTracking();
        if (query.ActorId is Guid actor)
        {
            string id = actor.ToString();
            rows = rows.Where(a => a.UserId == id);
        }

        if (!string.IsNullOrWhiteSpace(query.EntityName))
        {
            string wanted = query.EntityName.Trim();
            string[] names = [.. redactors.SelectMany(r => r.StoredNames(wanted)).Append(wanted).Distinct()];
            rows = rows.Where(a => names.Contains(a.EntityName));
        }

        if (query.From is DateOnly from)
        {
            DateTimeOffset start = new(OrganizationCalendar.LocalDayStartUtc(from), TimeSpan.Zero);
            rows = rows.Where(a => a.Timestamp >= start);
        }

        if (query.To is DateOnly to)
        {
            DateTimeOffset end = new(OrganizationCalendar.LocalDayStartUtc(to.AddDays(1)), TimeSpan.Zero);
            rows = rows.Where(a => a.Timestamp < end);
        }

        int total = await rows.CountAsync(ct);
        List<AuditLog> page = await rows.OrderByDescending(a => a.Timestamp).ThenByDescending(a => a.Id)
            .Skip(query.Page * query.PageSize).Take(query.PageSize).ToListAsync(ct);

        Dictionary<AuditRowRef, AuditRowView> views = await AuditViews.ForAsync(redactors, page.Select(a => (a.Module, new AuditRowRef(a.EntityName, a.EntityId))), ct);

        Guid[] actorIds = [.. page.Select(a => Guid.TryParse(a.UserId, out Guid g) ? g : Guid.Empty).Where(g => g != Guid.Empty).Distinct()];
        Dictionary<Guid, string> actorNames = actorIds.Length == 0 ? [] : (await employees.GetAsync(actorIds, ct)).ToDictionary(e => e.Id, e => e.FullNameAr);

        List<AuditLogItem> items = [.. page.Select(a =>
        {
            AuditRowView? view = views.GetValueOrDefault(new AuditRowRef(a.EntityName, a.EntityId));
            Guid? who = Guid.TryParse(a.UserId, out Guid u) ? u : null;
            string? whoName = who is Guid w && actorNames.TryGetValue(w, out string? n) ? n : null;
            string entity = view?.CanonicalName ?? a.EntityName;
            if (view is { Hidden: true })
            {
                return new AuditLogItem(a.Id, a.Timestamp.UtcDateTime, a.Action.ToString(), a.Module, entity, a.EntityId, who, whoName, [], null, null,
                    true, view.HiddenLabel, a.RequestMethod, a.RequestPath);
            }

            IReadOnlyCollection<string> hidden = view?.HiddenFields ?? [];
            return new AuditLogItem(
                a.Id, a.Timestamp.UtcDateTime, a.Action.ToString(), a.Module, entity, a.EntityId, who, whoName,
                Columns(a.ChangedColumns, hidden), Values(a.OldValues, hidden), Values(a.NewValues, hidden), false, null,
                a.RequestMethod, a.RequestPath);
        })];
        return Result.Success(new AuditLogPage(items, total));
    }

    private static List<string> Columns(string? json, IReadOnlyCollection<string> hidden)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        List<string> cols = JsonSerializer.Deserialize<List<string>>(json) ?? [];
        return [.. cols.Where(c => !hidden.Contains(c))];
    }

    private static JsonElement? Values(string? json, IReadOnlyCollection<string> hidden)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        using var doc = JsonDocument.Parse(json);
        if (hidden.Count == 0 || doc.RootElement.ValueKind != JsonValueKind.Object)
        {
            return doc.RootElement.Clone();
        }

        Dictionary<string, JsonElement> kept = [];
        foreach (JsonProperty p in doc.RootElement.EnumerateObject())
        {
            if (!hidden.Contains(p.Name))
            {
                kept[p.Name] = p.Value.Clone();
            }
        }

        return JsonSerializer.SerializeToElement(kept);
    }
}

/// <summary>FIX-I3 - Identity.Audit.View: the entity filter's choices - the distinct stored names, each mapped to its
/// canonical name by the owning module's redactor.</summary>
internal sealed class GetAuditEntitiesHandler(HrDbContext db, IEnumerable<IAuditRedactor> redactors)
    : IQueryHandler<GetAuditEntitiesQuery, IReadOnlyList<AuditEntityOption>>
{
    public async Task<Result<IReadOnlyList<AuditEntityOption>>> HandleAsync(GetAuditEntitiesQuery query, CancellationToken ct = default)
    {
        var stored = await db.Set<AuditLog>().AsNoTracking().Select(a => new { a.EntityName, a.Module }).Distinct().ToListAsync(ct);
        Dictionary<AuditRowRef, AuditRowView> views = await AuditViews.ForAsync(redactors, stored.Select(s => (s.Module, new AuditRowRef(s.EntityName, null))), ct);
        List<AuditEntityOption> options = [.. stored
            .Select(s => new AuditEntityOption(views.GetValueOrDefault(new AuditRowRef(s.EntityName, null))?.CanonicalName ?? s.EntityName, s.Module))
            .Distinct()
            .OrderBy(o => o.Module, StringComparer.Ordinal).ThenBy(o => o.EntityName, StringComparer.Ordinal)];
        return Result.Success<IReadOnlyList<AuditEntityOption>>(options);
    }
}

/// <summary>FIX-I3: asks each module's redactor about its own rows (one call per module).</summary>
internal static class AuditViews
{
    public static async Task<Dictionary<AuditRowRef, AuditRowView>> ForAsync(
        IEnumerable<IAuditRedactor> redactors, IEnumerable<(string? Module, AuditRowRef Row)> rows, CancellationToken ct)
    {
        List<(string? Module, AuditRowRef Row)> all = [.. rows];
        Dictionary<AuditRowRef, AuditRowView> views = [];
        foreach (IAuditRedactor redactor in redactors)
        {
            AuditRowRef[] mine = [.. all.Where(x => x.Module == redactor.Module).Select(x => x.Row).Distinct()];
            if (mine.Length == 0)
            {
                continue;
            }

            foreach ((AuditRowRef key, AuditRowView view) in await redactor.ViewAsync(mine, ct))
            {
                views[key] = view;
            }
        }

        return views;
    }
}
