using System.Text.Json;
using Beneficiaries.Contracts;
using Beneficiaries.Domain;
using Beneficiaries.Domain.CaseData;
using Beneficiaries.Domain.Errors;
using Beneficiaries.Domain.Needs;
using Beneficiaries.Infrastructure;
using Beneficiaries.Infrastructure.Attachments;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Persistence;
using BuildingBlocks.Web.Files;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Beneficiaries.Application.Features;

internal static class NeedRead
{
    private static readonly NeedLineStatus[] Order = [NeedLineStatus.Open, NeedLineStatus.Waiting, NeedLineStatus.InProgress, NeedLineStatus.Fulfilled, NeedLineStatus.Cancelled];

    /// <summary>The needs of the given query, health-filtered, with lines (open first, cancelled last - D6) and documents.
    /// A fixed number of commands whatever the count.</summary>
    public static async Task<List<NeedDto>> ReadAsync(BeneficiariesDbContext db, IQueryable<Need> needs, bool health, CancellationToken ct)
    {
        if (!health)
        {
            needs = needs.Where(n => !SensitiveNeeds.NeedIds(db).Contains(n.Id));
        }

        List<Need> rows = await needs.AsNoTracking().ToListAsync(ct);
        Guid[] ids = [.. rows.Select(n => n.Id)];
        List<NeedLine> lines = ids.Length == 0 ? [] : await db.NeedLines.AsNoTracking().Where(l => ids.Contains(l.NeedId)).ToListAsync(ct);
        var docs = ids.Length == 0 ? [] : await (
            from d in db.NeedDocuments
            join a in db.Attachments on d.AttachmentId equals a.Id
            join t in db.DocumentTypes on d.DocumentTypeId equals t.Id
            where ids.Contains(d.NeedId)
            select new { d, a.Title, a.OriginalName, a.ContentType, a.SizeBytes, a.IsImage, TypeAr = t.NameAr }).ToListAsync(ct);
        Guid[] people = [.. rows.Select(n => n.BeneficiaryId).OfType<Guid>().Distinct()];
        Dictionary<Guid, string> names = await db.Beneficiaries.Where(b => people.Contains(b.Id)).ToDictionaryAsync(b => b.Id, b => b.FullNameAr, ct);
        NeedTreeIndex tree = await NeedTreeIndex.LoadAsync(db, ct);
        ILookup<Guid, NeedLine> byNeed = lines.ToLookup(l => l.NeedId);
        return [.. rows
            .OrderBy(n => Array.IndexOf(Order, n.Status)).ThenBy(n => n.Priority).ThenByDescending(n => n.RequestedOn).ThenBy(n => n.NeedNumber)
            .Select(n => new NeedDto(
                n.Id, n.NeedNumber, n.FamilyId, n.BeneficiaryId, n.BeneficiaryId is Guid b && names.TryGetValue(b, out string? bn) ? bn : null,
                n.CategoryId, tree.Name(n.CategoryId), tree.ById.TryGetValue(n.CategoryId, out NeedCategory? root) && root.IsSensitive,
                n.Status.ToString(), NeedLabels.Ar(n.Status), n.Priority.ToString(), NeedLabels.Ar(n.Priority), n.RequestedOn,
                n.OneTimeCost, n.MonthlyCost, n.LinesCount, n.OpenLinesCount, n.Notes,
                [.. byNeed[n.Id].OrderBy(l => Array.IndexOf(Order, l.Status)).ThenBy(l => l.Priority).ThenBy(l => l.CreatedAtUtc).Select(l => Line(l, tree))],
                [.. docs.Where(x => x.d.NeedId == n.Id).OrderByDescending(x => x.d.CreatedAtUtc).Select(x => new NeedDocumentDto(
                    x.d.Id, x.d.NeedLineId, x.d.AttachmentId, x.Title, x.OriginalName, x.ContentType, x.SizeBytes, x.IsImage,
                    x.d.DocumentTypeId, x.TypeAr, x.d.DocumentDate, x.d.Note))]))];
    }

    public static NeedLineDto Line(NeedLine l, NeedTreeIndex tree) => new(
        l.Id, l.CategoryId, tree.Name(l.CategoryId), tree.Path(l.CategoryId), l.Description, l.Quantity, l.Unit, l.UnitCost, l.TotalCost,
        l.Frequency.ToString(), NeedLabels.Ar(l.Frequency), l.StartDate, l.NeededBy, l.ProviderOrPlace, l.Priority.ToString(),
        NeedLabels.Ar(l.Priority), l.Status.ToString(), NeedLabels.Ar(l.Status), l.StatusDate, l.StatusNote, l.Notes);
}

internal sealed class GetFamilyNeedsHandler(BeneficiariesDbContext db, ICurrentUser currentUser) : IQueryHandler<GetFamilyNeedsQuery, IReadOnlyList<NeedDto>>
{
    public async Task<Result<IReadOnlyList<NeedDto>>> HandleAsync(GetFamilyNeedsQuery query, CancellationToken ct = default)
    {
        if (!await db.Families.AnyAsync(f => f.Id == query.FamilyId, ct))
        {
            return Result.Failure<IReadOnlyList<NeedDto>>(FamilyErrors.NotFound);
        }

        IQueryable<Need> needs = db.Needs.Where(n => n.FamilyId == query.FamilyId);
        if (query.RootId is Guid root)
        {
            needs = needs.Where(n => n.CategoryId == root);
        }

        if (query.BeneficiaryId is Guid person)
        {
            needs = needs.Where(n => n.BeneficiaryId == person);
        }

        if (EnumInput.TryParseDefined(query.Status, out NeedLineStatus status))
        {
            needs = needs.Where(n => n.Status == status);
        }

        bool health = currentUser.HasHealth();
        return await NeedRead.ReadAsync(db, needs, health, ct);
    }
}

internal sealed class GetNeedHandler(BeneficiariesDbContext db, ICurrentUser currentUser) : IQueryHandler<GetNeedQuery, NeedDto>
{
    public async Task<Result<NeedDto>> HandleAsync(GetNeedQuery query, CancellationToken ct = default)
    {
        bool health = currentUser.HasHealth();
        List<NeedDto> list = await NeedRead.ReadAsync(db, db.Needs.Where(n => n.Id == query.NeedId), health, ct);
        return list.Count == 0 ? Result.Failure<NeedDto>(CaseDataErrors.NeedNotFound) : list[0];
    }
}

// ─── needs: writes ───────────────────────────────────────────────────────────────────────────────────────────────────────
