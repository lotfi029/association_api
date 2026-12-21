using Beneficiaries.Contracts.Needs;
using Beneficiaries.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Beneficiaries.Application.Features.Needs;

/// <summary>The documents of a set of needs in one command (the need page and the family dossier), newest first. The caller
/// passes only needs it may see: health filtering happens on the need read, not here.</summary>
internal static class NeedDocumentRead
{
    public static async Task<ILookup<Guid, NeedDocumentDto>> ForNeedsAsync(
        BeneficiariesDbContext db, IReadOnlyCollection<Guid> needIds, CancellationToken ct)
    {
        var rows = await (
            from d in db.NeedDocuments.AsNoTracking()
            join a in db.Attachments.AsNoTracking() on d.AttachmentId equals a.Id
            join t in db.DocumentTypes.AsNoTracking() on d.DocumentTypeId equals t.Id
            where needIds.Contains(d.NeedId)
            orderby d.CreatedAtUtc descending, d.Id
            select new
            {
                d.NeedId,
                Dto = new NeedDocumentDto(
                    d.Id, d.AttachmentId, a.Title, a.OriginalName, a.ContentType, a.SizeBytes, a.IsImage, d.DocumentTypeId, t.NameAr,
                    d.DocumentDate, d.Note),
            }).ToListAsync(ct);
        return rows.ToLookup(r => r.NeedId, r => r.Dto);
    }
}
