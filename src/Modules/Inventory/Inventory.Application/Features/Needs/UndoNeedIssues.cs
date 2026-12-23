using Beneficiaries.Contracts;
using Beneficiaries.Contracts.Needs;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Application.Features.Documents;
using Inventory.Contracts;
using Inventory.Domain.Documents;
using Inventory.Domain.Errors;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Inventory.Application.Features.Needs;

internal sealed class UndoNeedIssuesValidator : AbstractValidator<UndoNeedIssuesCommand>
{
    public UndoNeedIssuesValidator()
    {
        RuleFor(c => c.NeedId).NotEmpty();
        RuleFor(c => c.Reason).NotEmpty().When(c => !c.Preview).WithMessage("سبب العكس مطلوب.").MaximumLength(500);
    }
}

/// <summary>
/// Inventory.StockEntries.Cancel. «عكس» from a need: a need may be split over several issues, and an issue may serve several
/// needs, so the undo takes the whole connected set - every submitted issue of the need, every need of those issues, and so
/// on. All are cancelled in this one transaction through the one cancel path (<see cref="DocumentPosting.CancelAsync"/>), or
/// none: a need is never left reversed while one of its issues stands.
/// </summary>
internal sealed class UndoNeedIssuesHandler(
    InventoryDbContext db, IWarehouseContext warehouses, ICurrentUser user, TimeProvider time, ISupplierDirectory suppliers,
    IFamilyDirectory families, INeedDirectory directory) : ICommandHandler<UndoNeedIssuesCommand, NeedUndoResult>
{
    private readonly DocumentServices s = new(db, warehouses, user, time, suppliers, families);

    public async Task<Result<NeedUndoResult>> HandleAsync(UndoNeedIssuesCommand command, CancellationToken ct = default)
    {
        if (!user.HasPermission(BeneficiariesPermissions.Beneficiaries.View))
        {
            return NeedPressErrors.BeneficiariesViewRequired;
        }

        bool health = NeedPress.CanSeeHealth(user);
        if ((await directory.GetAsync([command.NeedId], health, ct)).Count == 0)
        {
            return NeedPressErrors.NotFound;
        }

        (List<NeedUndoDocument> documents, HashSet<Guid> needIds) = await ConnectedAsync(command.NeedId, ct);
        if (documents.Count == 0)
        {
            return StockErrors.DocNotSubmitted;
        }

        var result = new NeedUndoResult(documents, NeedUndoNeeds.Of(needIds, await directory.GetAsync(needIds, health, ct)), Finishes: true);
        if (command.Preview)
        {
            return result;
        }

        foreach (NeedUndoDocument document in documents.OrderBy(d => d.Id))
        {
            Result<StockDocument> doc = await DocumentLoad.ForWriteAsync(s, DocType.StockIssue, document.Id, targetSide: false, ct);
            if (doc.IsFailure)
            {
                return doc.Error;
            }

            if (doc.Value!.Status != DocStatus.Submitted)
            {
                return StockErrors.DocNotSubmitted;
            }

            Result cancelled = await DocumentPosting.CancelAsync(s, doc.Value, command.Reason.Trim(), ct);
            if (cancelled.IsFailure)
            {
                return cancelled.Error;
            }

            // Saved one by one: the next issue reads the balance rows again, and may move the same item in the same warehouse.
            await db.SaveChangesAsync(ct);
        }

        return result;
    }

#pragma warning disable AMS0002 // The issues connected to a need the caller may read; each one's warehouse is checked before it is cancelled.
    private async Task<(List<NeedUndoDocument> Documents, HashSet<Guid> NeedIds)> ConnectedAsync(Guid needId, CancellationToken ct)
    {
        HashSet<Guid> needIds = [needId];
        while (true)
        {
            Guid[] known = [.. needIds];
            List<NeedUndoDocument> documents = await db.StockDocuments.AsNoTracking()
                .Where(d => d.IsActive && !d.IsReturn && d.DocType == DocType.StockIssue && d.Status == DocStatus.Submitted
                    && db.StockDocumentItems.Any(l => l.DocumentId == d.Id && l.NeedId != null && known.Contains(l.NeedId.Value)))
                .OrderBy(d => d.Number)
                .Select(d => new NeedUndoDocument(NeedDocTypes.StockIssue, d.Id, d.Number))
                .ToListAsync(ct);
            Guid[] documentIds = [.. documents.Select(d => d.Id)];
            needIds.UnionWith(await db.StockDocumentItems.AsNoTracking()
                .Where(l => documentIds.Contains(l.DocumentId) && l.NeedId != null).Select(l => l.NeedId!.Value).Distinct().ToListAsync(ct));
            if (needIds.Count == known.Length)
            {
                return (documents, needIds);
            }
        }
    }
#pragma warning restore AMS0002
}
