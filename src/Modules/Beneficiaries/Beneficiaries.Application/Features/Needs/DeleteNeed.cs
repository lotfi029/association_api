using Beneficiaries.Contracts.Needs;
using Beneficiaries.Domain;
using Beneficiaries.Domain.Errors;
using Beneficiaries.Domain.Needs;
using Beneficiaries.Infrastructure;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Beneficiaries.Application.Features.Needs;

/// <summary>Inventory.Beneficiaries.Needs.Delete. <c>DELETE /api/needs/{id}</c> (D13 - the recorded BR-007 exception for
/// needs): any status, when nothing in another module points at it (<c>Need.InUse</c> lists what does, by number). Its own
/// documents and their attachment rows go with it (tracked, so audited); the endpoint deletes the files after commit. It
/// never touches an income or expense line (D26): the line a need was made from keeps its row and its status, so a
/// completed line stays completed.</summary>
internal sealed class DeleteNeedHandler(BeneficiariesDbContext db, ICurrentUser currentUser, IEnumerable<INeedUsageProbe> probes)
    : ICommandHandler<DeleteNeedCommand, IReadOnlyList<string>>
{
    public async Task<Result<IReadOnlyList<string>>> HandleAsync(DeleteNeedCommand command, CancellationToken ct = default)
    {
        Result<Need> loaded = await NeedLoad.ForWriteAsync(db, command.NeedId, currentUser.HasHealth(), ct);
        if (loaded.IsFailure)
        {
            return loaded.Error;
        }

        Need need = loaded.Value!;
        (string all, _) = await NeedUsages.DescribeAsync(probes, [need.Id], ct);
        if (all.Length > 0)
        {
            return NeedErrors.InUse(all);
        }

        List<NeedDocument> documents = await db.NeedDocuments.Where(d => d.NeedId == need.Id).ToListAsync(ct);
        Guid[] attachmentIds = [.. documents.Select(d => d.AttachmentId)];
        List<Attachment> attachments = await db.Attachments.Where(a => attachmentIds.Contains(a.Id)).ToListAsync(ct);
        await RecordSensitiveIdsAsync(need, [.. documents.Select(d => d.Id), .. attachmentIds], ct);
        db.NeedDocuments.RemoveRange(documents);
        db.Attachments.RemoveRange(attachments);
        db.Needs.Remove(need);
        await db.SaveChangesAsync(ct);
        await FamilyTotalsService.RecomputeAsync(db, need.FamilyId, ct);
        return attachments.Select(a => a.StoragePath).ToList();
    }

    /// <summary>F4: a medical need's link is what hides its old audit rows (the need's and its documents') from a reader
    /// without Members.Health; the delete removes the rows, so their ids go to <c>LegacySensitiveIds</c> instead. D26: money
    /// lines have no need link any more, so none are recorded here.</summary>
    private async Task RecordSensitiveIdsAsync(Need need, Guid[] documentIds, CancellationToken ct)
    {
        if (!await SensitiveNeeds.CategoryIds(db).ContainsAsync(need.CategoryId, ct))
        {
            return;
        }

        Guid[] ids = [need.Id, .. documentIds];
        HashSet<Guid> known = [.. await db.LegacySensitiveIds.Where(l => ids.Contains(l.Id)).Select(l => l.Id).ToListAsync(ct)];
        db.LegacySensitiveIds.AddRange(ids.Distinct().Where(id => !known.Contains(id)).Select(LegacySensitiveId.Of));
    }
}
