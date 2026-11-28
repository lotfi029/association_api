using Beneficiaries.Infrastructure;
using BuildingBlocks;
using BuildingBlocks.Auditing;
using Microsoft.EntityFrameworkCore;

namespace Beneficiaries.Application.Features;

/// <summary>
/// FIX-I3: the Beneficiaries rows of the global audit log (<c>GET /api/audit</c>) - EXACTLY the family history's rules
/// (<see cref="FamilyHistory"/>, one source: <see cref="AuditEntityNames"/>): stored names map to their canonical name (a
/// pre-release «Beneficiary» row whose id is a family is «Family»); without <c>Members.Health</c> a sensitive need's rows (the
/// need, its lines, documents, the attachments behind those documents, and the income / expense lines tied to its lines) are
/// replaced whole by <see cref="AuditEntityNames.HealthRedacted"/>, and a person row loses its health fields. Set-based: a
/// fixed number of queries per page whatever the row count. Registered by type name from <c>BeneficiariesModule</c> (it reads
/// Application's <see cref="AuditEntityNames"/>).
/// </summary>
internal sealed class FamilyAuditRedactor(BeneficiariesDbContext db, ICurrentUser currentUser) : IAuditRedactor
{
    public string Module => "ben";

    public IReadOnlyCollection<string> StoredNames(string canonicalName) => canonicalName switch
    {
        AuditEntityNames.Family => AuditEntityNames.FamilyNames,
        AuditEntityNames.Beneficiary => AuditEntityNames.BeneficiaryNames,
        AuditEntityNames.FamilyCaseType => AuditEntityNames.CaseTypeNames,
        AuditEntityNames.Attachment => AuditEntityNames.AttachmentNames,
        _ => [canonicalName],
    };

    public async Task<IReadOnlyDictionary<AuditRowRef, AuditRowView>> ViewAsync(IReadOnlyCollection<AuditRowRef> rows, CancellationToken ct)
    {
        bool health = currentUser.HasHealth();
        Guid[] Ids(params string[] names) =>
            [.. rows.Where(r => names.Contains(r.EntityName) && Guid.TryParse(r.EntityId, out _)).Select(r => Guid.Parse(r.EntityId!)).Distinct()];

        // "Beneficiary" + a family id is a pre-release family row (AuditEntityNames' own rule, here without a family context).
        Guid[] beneficiaryIds = Ids("Beneficiary");
        HashSet<string> familyIds = beneficiaryIds.Length == 0 ? [] : [.. (await db.Families.AsNoTracking()
            .Where(f => beneficiaryIds.Contains(f.Id)).Select(f => f.Id).ToListAsync(ct)).Select(g => g.ToString())];

        HashSet<string> hidden = health ? [] : await SensitiveRowIdsAsync(Ids, ct);

        Dictionary<AuditRowRef, AuditRowView> views = [];
        foreach (AuditRowRef row in rows.Distinct())
        {
            string canonical = row.EntityName == "Beneficiary" && row.EntityId is not null && familyIds.Contains(row.EntityId)
                ? AuditEntityNames.Family
                : row.EntityName switch
                {
                    "Beneficiary" or "FamilyMember" => AuditEntityNames.Beneficiary,
                    "BeneficiaryCaseType" => AuditEntityNames.FamilyCaseType,
                    "BeneficiaryAttachment" => AuditEntityNames.Attachment,
                    _ => row.EntityName,
                };
            bool wholeRow = row.EntityId is not null && hidden.Contains(row.EntityId);
            views[row] = new AuditRowView(
                canonical, wholeRow,
                !health && canonical == AuditEntityNames.Beneficiary ? AuditEntityNames.HealthFields : [],
                wholeRow ? AuditEntityNames.HealthRedacted : null);
        }

        return views;
    }

    /// <summary>The ids of the page's rows that belong to a SENSITIVE need (F4) - the family history's <c>redactedIds</c>.</summary>
    private async Task<HashSet<string>> SensitiveRowIdsAsync(Func<string[], Guid[]> ids, CancellationToken ct)
    {
        Guid[] needIds = ids(["Need"]);
        Guid[] lineIds = ids(["NeedLine"]);
        Guid[] docIds = ids(["NeedDocument"]);
        Guid[] attachmentIds = ids([.. AuditEntityNames.AttachmentNames]);
        Guid[] moneyIds = ids(["FamilyIncome", "FamilyExpense"]);
        if (needIds.Length + lineIds.Length + docIds.Length + attachmentIds.Length + moneyIds.Length == 0)
        {
            return [];
        }

        IQueryable<Guid> sensitiveNeeds = SensitiveNeeds.NeedIds(db);
        IQueryable<Guid> sensitiveLines = SensitiveNeeds.LineIds(db);
        HashSet<string> hidden = [];
        void Add(IEnumerable<Guid> found) => hidden.UnionWith(found.Select(g => g.ToString()));

        if (needIds.Length > 0)
        {
            Add(await sensitiveNeeds.Where(id => needIds.Contains(id)).ToListAsync(ct));
        }

        if (lineIds.Length > 0)
        {
            Add(await sensitiveLines.Where(id => lineIds.Contains(id)).ToListAsync(ct));
        }

        if (docIds.Length > 0 || attachmentIds.Length > 0)
        {
            var docs = await db.NeedDocuments.AsNoTracking()
                .Where(d => (docIds.Contains(d.Id) || attachmentIds.Contains(d.AttachmentId)) && sensitiveNeeds.Contains(d.NeedId))
                .Select(d => new { d.Id, d.AttachmentId }).ToListAsync(ct);
            Add(docs.Select(d => d.Id));
            Add(docs.Select(d => d.AttachmentId)); // FC-FIX-1 (H3): the attachment behind a sensitive need's document
        }

        if (moneyIds.Length > 0)
        {
            Add(await db.FamilyIncomes.AsNoTracking().Where(m => moneyIds.Contains(m.Id) && m.NeedLineId != null && sensitiveLines.Contains(m.NeedLineId.Value))
                .Select(m => m.Id).Concat(db.FamilyExpenses.AsNoTracking()
                    .Where(m => moneyIds.Contains(m.Id) && m.NeedLineId != null && sensitiveLines.Contains(m.NeedLineId.Value)).Select(m => m.Id))
                .ToListAsync(ct));
        }

        return hidden;
    }
}
