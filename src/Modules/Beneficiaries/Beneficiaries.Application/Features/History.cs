using System.Text.Json;
using Beneficiaries.Contracts;
using Beneficiaries.Domain;
using Beneficiaries.Domain.Errors;
using Beneficiaries.Infrastructure;
using BuildingBlocks;
using BuildingBlocks.Auditing;
using BuildingBlocks.Messaging;
using Hr.Contracts;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Beneficiaries.Application.Features;

/// <summary>
/// FC A1 (review F2): <c>shared.audit_logs.EntityName</c> is the CLR type name, so the rename gave two stored names to each
/// thing - and "Beneficiary" means the FAMILY in rows written before release 1 and the PERSON after it. Stored rows are never
/// rewritten (BR-007); every history read maps them here. The family/person ambiguity is resolved by the row's
/// <c>EntityId</c>: family and person ids come from different tables (UUIDv7, never equal), so "Beneficiary" + a family id is
/// a pre-release family row and "Beneficiary" + a person id is a post-release person row.
/// </summary>
internal static class AuditEntityNames
{
    public const string Family = "Family";
    public const string Beneficiary = "Beneficiary";
    public const string FamilyCaseType = "FamilyCaseType";
    public const string Attachment = "Attachment";

    /// <summary>Every stored name a family's own rows may carry (current first, then pre-release).</summary>
    public static readonly string[] FamilyNames = [Family, "Beneficiary"];

    /// <summary>Every stored name a person's rows may carry.</summary>
    public static readonly string[] BeneficiaryNames = ["Beneficiary", "FamilyMember"];

    public static readonly string[] CaseTypeNames = [FamilyCaseType, "BeneficiaryCaseType"];
    public static readonly string[] AttachmentNames = [Attachment, "BeneficiaryAttachment"];

    /// <summary>FC A2/A3: the case-study rows of a family (new in this release - one name each).</summary>
    public static readonly string[] CaseDataNames = ["FamilyHousing", "FamilyResearch", "FamilyIncome", "FamilyExpense", "Need", "NeedLine", "NeedDocument"];

    /// <summary>F4: the label that replaces a sensitive need row's values without the health permission.</summary>
    public const string HealthRedacted = "بيانات صحية مخفية";

    /// <summary>The canonical (post-release) name of a stored row, given the family it was read for.</summary>
    public static string Canonical(string storedName, string? entityId, Guid familyId) => storedName switch
    {
        Family => Family,
        "Beneficiary" when entityId == familyId.ToString() => Family,
        "Beneficiary" or "FamilyMember" => Beneficiary,
        FamilyCaseType or "BeneficiaryCaseType" => FamilyCaseType,
        Attachment or "BeneficiaryAttachment" => Attachment,
        _ => storedName,
    };

    /// <summary>Health fields of a person row (F4/rule 13 shape): removed from the values without the health permission.</summary>
    public static readonly string[] HealthFields = [nameof(Domain.Beneficiary.HealthStatusId), nameof(Domain.Beneficiary.HasDisability), nameof(Domain.Beneficiary.HealthNotes)];
}

internal static class FamilyHistory
{
    public static async Task<IReadOnlyList<FamilyHistoryItem>> ReadAsync(
        BeneficiariesDbContext db, IEmployeeDirectory employees, Guid familyId, Guid? onlyBeneficiaryId, bool health, CancellationToken ct)
    {
        var people = await db.Beneficiaries.AsNoTracking().Where(m => m.FamilyId == familyId)
            .Select(m => new { m.Id, m.BeneficiaryNumber }).ToListAsync(ct);
        string[] personIds = [.. people.Where(p => onlyBeneficiaryId == null || p.Id == onlyBeneficiaryId).Select(p => p.Id.ToString())];
        string[] attachmentIds = onlyBeneficiaryId is null
            ? [.. (await db.Attachments.AsNoTracking().Where(a => a.FamilyId == familyId).Select(a => a.Id).ToListAsync(ct)).Select(g => g.ToString())]
            : [];
        bool familyRows = onlyBeneficiaryId is null;

        // FC A2/A3: the family's case-study rows (housing and research are keyed by the family id; the rest by their own).
        List<Guid> needIds = familyRows ? await db.Needs.AsNoTracking().Where(n => n.FamilyId == familyId).Select(n => n.Id).ToListAsync(ct) : [];
        List<Guid> lineIds = needIds.Count == 0 ? [] : await db.NeedLines.AsNoTracking().Where(l => needIds.Contains(l.NeedId)).Select(l => l.Id).ToListAsync(ct);
        var docs = needIds.Count == 0 ? [] : await db.NeedDocuments.AsNoTracking().Where(d => needIds.Contains(d.NeedId)).Select(d => new { d.Id, d.NeedId, d.AttachmentId }).ToListAsync(ct);
        var money = familyRows
            ? await db.FamilyIncomes.AsNoTracking().Where(m => m.FamilyId == familyId).Select(m => new { m.Id, m.NeedLineId })
                .Concat(db.FamilyExpenses.AsNoTracking().Where(m => m.FamilyId == familyId).Select(m => new { m.Id, m.NeedLineId })).ToListAsync(ct)
            : [];
        HashSet<Guid> sensitiveNeeds = health || needIds.Count == 0 ? [] : [.. await SensitiveNeeds.NeedIds(db).Where(id => needIds.Contains(id)).ToListAsync(ct)];
        HashSet<Guid> sensitiveLines = sensitiveNeeds.Count == 0 ? [] : [.. await db.NeedLines.AsNoTracking().Where(l => sensitiveNeeds.Contains(l.NeedId)).Select(l => l.Id).ToListAsync(ct)];
        HashSet<string> redactedIds = [.. sensitiveNeeds.Select(g => g.ToString()), .. sensitiveLines.Select(g => g.ToString()),
            .. docs.Where(d => sensitiveNeeds.Contains(d.NeedId)).Select(d => d.Id.ToString()),
            // FC-FIX-1 (H3): the attachment behind a sensitive need's document (its title and file name).
            .. docs.Where(d => sensitiveNeeds.Contains(d.NeedId)).Select(d => d.AttachmentId.ToString()),
            .. money.Where(m => m.NeedLineId is Guid l && sensitiveLines.Contains(l)).Select(m => m.Id.ToString())];
        string[] caseIds = [familyId.ToString(), .. needIds.Select(g => g.ToString()), .. lineIds.Select(g => g.ToString()),
            .. docs.Select(d => d.Id.ToString()), .. money.Select(m => m.Id.ToString())];
        string family = familyId.ToString();
        string caseTypePrefix = family + ",";

        List<AuditLog> rows = await db.Set<AuditLog>().AsNoTracking()
            .Where(a => a.Module == "ben" && (
                familyRows && AuditEntityNames.FamilyNames.Contains(a.EntityName) && a.EntityId == family
                || AuditEntityNames.BeneficiaryNames.Contains(a.EntityName) && personIds.Contains(a.EntityId!)
                || familyRows && AuditEntityNames.CaseTypeNames.Contains(a.EntityName) && a.EntityId!.StartsWith(caseTypePrefix)
                || familyRows && AuditEntityNames.AttachmentNames.Contains(a.EntityName) && attachmentIds.Contains(a.EntityId!)
                || familyRows && AuditEntityNames.CaseDataNames.Contains(a.EntityName) && caseIds.Contains(a.EntityId!)))
            .OrderByDescending(a => a.Timestamp).ThenBy(a => a.Id)
            .Take(500)
            .ToListAsync(ct);

        Guid[] actorIds = [.. rows.Select(r => Guid.TryParse(r.UserId, out Guid g) ? g : Guid.Empty).Where(g => g != Guid.Empty).Distinct()];
        Dictionary<Guid, string> names = actorIds.Length == 0 ? [] : (await employees.GetAsync(actorIds, ct)).ToDictionary(e => e.Id, e => e.FullNameAr);
        var numbers = people.ToDictionary(p => p.Id.ToString(), p => p.BeneficiaryNumber);

        return [.. rows.Select(r =>
        {
            string entity = AuditEntityNames.Canonical(r.EntityName, r.EntityId, familyId);
            bool redact = entity == AuditEntityNames.Beneficiary && !health;
            Guid? user = Guid.TryParse(r.UserId, out Guid u) ? u : null;
            if (r.EntityId is not null && redactedIds.Contains(r.EntityId))
            {
                // F4: a sensitive need's row - no column, no value, only the redaction label.
                JsonElement label = JsonSerializer.SerializeToElement(new Dictionary<string, string> { ["redacted"] = AuditEntityNames.HealthRedacted });
                return new FamilyHistoryItem(r.Timestamp.UtcDateTime, r.Action.ToString(), entity, r.EntityId, AuditEntityNames.HealthRedacted, [],
                    null, label, user, user is Guid rid && names.TryGetValue(rid, out string? rn) ? rn : null);
            }

            return new FamilyHistoryItem(
                r.Timestamp.UtcDateTime, r.Action.ToString(), entity, r.EntityId,
                r.EntityId is not null && numbers.TryGetValue(r.EntityId, out string? n) ? n : null,
                Columns(r.ChangedColumns, redact), Values(r.OldValues, redact), Values(r.NewValues, redact),
                user, user is Guid id && names.TryGetValue(id, out string? name) ? name : null);
        })];
    }

    private static IReadOnlyList<string> Columns(string? json, bool redact)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        List<string> cols = JsonSerializer.Deserialize<List<string>>(json) ?? [];
        return redact ? [.. cols.Where(c => !AuditEntityNames.HealthFields.Contains(c))] : cols;
    }

    private static JsonElement? Values(string? json, bool redact)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        using var doc = JsonDocument.Parse(json);
        if (!redact || doc.RootElement.ValueKind != JsonValueKind.Object)
        {
            return doc.RootElement.Clone();
        }

        Dictionary<string, JsonElement> kept = [];
        foreach (JsonProperty p in doc.RootElement.EnumerateObject())
        {
            if (!AuditEntityNames.HealthFields.Contains(p.Name))
            {
                kept[p.Name] = p.Value.Clone();
            }
        }

        return JsonSerializer.SerializeToElement(kept);
    }
}

internal sealed class GetFamilyHistoryHandler(BeneficiariesDbContext db, IEmployeeDirectory employees, ICurrentUser currentUser)
    : IQueryHandler<GetFamilyHistoryQuery, IReadOnlyList<FamilyHistoryItem>>
{
    public async Task<Result<IReadOnlyList<FamilyHistoryItem>>> HandleAsync(GetFamilyHistoryQuery query, CancellationToken ct = default)
    {
        if (!await db.Families.AnyAsync(f => f.Id == query.FamilyId, ct))
        {
            return Result.Failure<IReadOnlyList<FamilyHistoryItem>>(FamilyErrors.NotFound);
        }

        if (query.BeneficiaryId is Guid person && !await db.Beneficiaries.AnyAsync(m => m.Id == person && m.FamilyId == query.FamilyId, ct))
        {
            return Result.Failure<IReadOnlyList<FamilyHistoryItem>>(BeneficiaryErrors.NotFound);
        }

        bool health = currentUser.HasPermission(BeneficiariesPermissions.Members.Health);
        return Result.Success(await FamilyHistory.ReadAsync(db, employees, query.FamilyId, query.BeneficiaryId, health, ct));
    }
}
