using Beneficiaries.Contracts.Needs;
using Beneficiaries.Domain.Errors;
using Beneficiaries.Domain.Needs;
using Beneficiaries.Infrastructure;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using SharedKernel;

namespace Beneficiaries.Application.Features.Needs;

/// <summary>Inventory.Beneficiaries.Update. <c>POST /api/needs/{id}/cancel</c> (04, D11): Draft → «ملغى» with a reason;
/// refused while a Draft document made from it waits (D24). Q6: no reopen.</summary>
internal sealed class CancelNeedHandler(
    BeneficiariesDbContext db, ICurrentUser currentUser, TimeProvider timeProvider, IEnumerable<INeedUsageProbe> probes)
    : ICommandHandler<CancelNeedCommand>
{
    public async Task<Result> HandleAsync(CancelNeedCommand command, CancellationToken ct = default)
    {
        Result<Need> loaded = await NeedLoad.ForWriteAsync(db, command.NeedId, currentUser.HasHealth(), ct);
        if (loaded.IsFailure)
        {
            return loaded.Error;
        }

        Need need = loaded.Value!;
        (_, string drafts) = need.IsDraft ? await NeedUsages.DescribeAsync(probes, [need.Id], ct) : (string.Empty, string.Empty);
        if (drafts.Length > 0)
        {
            return NeedErrors.HasLiveDocument(drafts);
        }

        Result cancelled = need.Cancel(command.Reason, OrganizationCalendar.Today(timeProvider));
        if (cancelled.IsFailure)
        {
            return cancelled;
        }

        await db.SaveChangesAsync(ct);
        await FamilyTotalsService.RecomputeAsync(db, need.FamilyId, ct);
        return Result.Success();
    }
}
