using Beneficiaries.Contracts;
using Beneficiaries.Domain;
using Beneficiaries.Infrastructure;
using BuildingBlocks;
using Hr.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Beneficiaries.Application.Features.Export;

/// <summary>FC A4 (plan §6): everything one family export prints, read ONCE (a fixed number of commands per section, no
/// N+1) through the same reads the screens use - so the file can never disagree with the API. Health (F4/rule 13): the
/// person reads drop health fields, the needs read drops sensitive needs, the money read restricts sensitive links and the
/// history read redacts - all from the one <see cref="IncludeHealth"/> flag.</summary>
internal sealed record FamilyDossier(
    FamilySummary Family, IReadOnlyList<BeneficiaryDto> People, FamilyMoneyDto Incomes, FamilyMoneyDto Expenses,
    IReadOnlyList<NeedDto> Needs, HousingDto Housing, ResearchDto Research, IReadOnlyList<FamilyUsage> Aid,
    IReadOnlyList<DossierAttachment> Attachments, IReadOnlyList<FamilyHistoryItem> History, bool IncludeHealth);

internal sealed record DossierAttachment(string Title, string OwnerAr, string KindAr, DateTime UploadedAtUtc, string? NeedNumber);

internal static class FamilyDossierReader
{
    public const int HistoryRows = 50;

    public static async Task<FamilyDossier?> ReadAsync(
        BeneficiariesDbContext db, IEmployeeDirectory employees, IEnumerable<IFamilyUsageProbe> probes, Guid familyId, bool health,
        DateOnly today, CancellationToken ct)
    {
        List<FamilyReadModel.Row> rows = await FamilyReadModel.Rows(db, db.Families.Where(f => f.Id == familyId)).ToListAsync(ct);
        if (rows.Count == 0)
        {
            return null;
        }

        FamilySummary family = (await FamilyReadModel.ToSummariesAsync(db, rows, health, null, ct))[0];
        IReadOnlyList<BeneficiaryDto> people = await BeneficiaryRead.ForFamilyAsync(db, familyId, health, today, ct);
        List<MoneyLineDto> incomes = await FamilyMoney.ReadAsync(db, familyId, "incomes", health, ct);
        List<MoneyLineDto> expenses = await FamilyMoney.ReadAsync(db, familyId, "expenses", health, ct);
        List<NeedDto> needs = await NeedRead.ReadAsync(db, db.Needs.Where(n => n.FamilyId == familyId), health, ct);
        HousingDto housing = HousingRead.From(await db.FamilyHousing.AsNoTracking().FirstOrDefaultAsync(h => h.Id == familyId, ct));
        ResearchDto research = HousingRead.From(await db.FamilyResearch.AsNoTracking().FirstOrDefaultAsync(r => r.Id == familyId, ct));

        List<FamilyUsage> aid = [];
        foreach (IFamilyUsageProbe probe in probes)
        {
            aid.AddRange(await probe.CountAsync(familyId, ct));
        }

        // Section 9: the attachments, health-filtered like the attachments list; a need document names its NED_.
        var files = await SensitiveAttachments.Visible(db, db.Attachments.AsNoTracking(), health)
            .Where(a => a.FamilyId == familyId)
            .OrderBy(a => a.UploadedAtUtc).ThenBy(a => a.Id)
            .Select(a => new
            {
                a.Title,
                a.BeneficiaryId,
                a.ContentType,
                a.IsImage,
                a.UploadedAtUtc,
                Need = db.NeedDocuments.Where(d => d.AttachmentId == a.Id).Join(db.Needs, d => d.NeedId, n => n.Id, (d, n) => n.NeedNumber).FirstOrDefault(),
            })
            .ToListAsync(ct);
        var names = people.ToDictionary(p => p.Id, p => p.FullNameAr);
        List<DossierAttachment> attachments =
        [
            .. files.Select(a => new DossierAttachment(
                a.Need is null ? a.Title : $"{a.Title} (مستند الاحتياج {a.Need})",
                a.BeneficiaryId is Guid b && names.TryGetValue(b, out string? n) ? n : "الأسرة",
                a.IsImage ? "صورة" : a.ContentType.Contains("pdf", StringComparison.Ordinal) ? "PDF" : "مستند",
                a.UploadedAtUtc, a.Need)),
        ];

        IReadOnlyList<FamilyHistoryItem> history = (await FamilyHistory.ReadAsync(db, employees, familyId, null, health, ct)).Take(HistoryRows).ToList();
        return new FamilyDossier(
            family, people, new FamilyMoneyDto(incomes, incomes.Sum(l => l.Amount)), new FamilyMoneyDto(expenses, expenses.Sum(l => l.Amount)),
            needs, housing, research, aid, attachments, history, health);
    }
}
