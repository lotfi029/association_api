using Beneficiaries.Contracts;
using Beneficiaries.Domain;
using Beneficiaries.Domain.Errors;
using Beneficiaries.Infrastructure;
using BuildingBlocks.Auditing;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Beneficiaries.Application.Features;

internal sealed class DeleteBeneficiaryValidator : AbstractValidator<DeleteBeneficiaryCommand>
{
    public DeleteBeneficiaryValidator() => RuleFor(c => c.Id).NotEmpty();
}

/// <summary>
/// Inventory.Beneficiaries.Delete (Admin only). <b>BR-007 exception #1 (owner-approved, change #3):</b> an INACTIVE
/// beneficiary that nothing links to is deleted - its row, its case-type links and its attachment rows (the files go
/// after commit, at the endpoint). The order:
/// <list type="number">
/// <item>the EXCLUSIVE <see cref="BeneficiaryLinkLock"/> - every link path holds the same key shared while it checks and
/// writes (<see cref="BeneficiaryLinkGuard"/>), so no link can land between the usage count and the delete;</item>
/// <item>404 when missing; 409 <c>Beneficiary.Active</c> when active;</item>
/// <item>every registered <see cref="IBeneficiaryUsageProbe"/> (Inventory, Kitchen, Finance) - any count above zero is
/// 409 <c>Beneficiary.InUse</c>, its Args the Arabic list, its <c>usages</c> extension every row;</item>
/// <item>R9: the audit snapshot - the row's own values are in its Delete audit row anyway; the snapshot adds the
/// case-type and priority NAMES, each attachment's title, file name and size, and the probe results (all zero) under
/// <c>old_values.deleteSnapshot</c>;</item>
/// <item>tracked deletes (attachments, links, the row), so each writes its own Delete audit row too.</item>
/// </list>
/// The audit rows already written about the beneficiary stay (history). Returns the attachments' stored paths.
/// </summary>
internal sealed class DeleteBeneficiaryHandler(BeneficiariesDbContext db, IEnumerable<IBeneficiaryUsageProbe> probes)
    : ICommandHandler<DeleteBeneficiaryCommand, IReadOnlyList<string>>
{
    public async Task<Result<IReadOnlyList<string>>> HandleAsync(DeleteBeneficiaryCommand command, CancellationToken ct = default)
    {
        await AdvisoryLock.AcquireXactAsync(db, [BeneficiaryLinkLock.KeyFor(command.Id)], ct);

        Beneficiary? beneficiary = await db.Beneficiaries.FirstOrDefaultAsync(b => b.Id == command.Id, ct);
        if (beneficiary is null)
        {
            return Result.Failure<IReadOnlyList<string>>(BeneficiaryErrors.NotFound);
        }

        if (beneficiary.IsActive)
        {
            return Result.Failure<IReadOnlyList<string>>(BeneficiaryErrors.ActiveCannotDelete);
        }

        List<BeneficiaryUsage> usages = [];
        foreach (IBeneficiaryUsageProbe probe in probes)
        {
            usages.AddRange(await probe.CountAsync(command.Id, ct));
        }

        List<BeneficiaryUsage> used = [.. usages.Where(u => u.Count > 0)];
        if (used.Count > 0)
        {
            // BS-A8 (M3): «كفالات: 2 (منها 1 ملغاة)» - the cancelled share is shown, and still blocks.
            string usageAr = string.Join("، ", used.Select(u => u.Cancelled > 0 ? $"{u.KindAr}: {u.Count} (منها {u.Cancelled} ملغاة)" : $"{u.KindAr}: {u.Count}"));
            return Result.Failure<IReadOnlyList<string>>(BeneficiaryErrors.InUse(
                usageAr, [.. used.Select(u => (object)new { moduleAr = u.ModuleAr, kindAr = u.KindAr, count = u.Count, cancelled = u.Cancelled })]));
        }

        List<BeneficiaryCaseType> links = await db.BeneficiaryCaseTypes.Where(l => l.BeneficiaryId == command.Id).ToListAsync(ct);
        List<BeneficiaryAttachment> attachments = await db.BeneficiaryAttachments.Where(a => a.BeneficiaryId == command.Id).ToListAsync(ct);
        Guid[] caseTypeIds = [.. links.Select(l => l.CaseTypeId)];
        List<string> caseTypeNames = await db.CaseTypes.Where(c => caseTypeIds.Contains(c.Id)).OrderBy(c => c.NameAr).Select(c => c.NameAr).ToListAsync(ct);
        string? priorityName = beneficiary.PriorityId is Guid priorityId
            ? await db.BeneficiaryPriorities.Where(p => p.Id == priorityId).Select(p => p.NameAr).FirstOrDefaultAsync(ct)
            : null;
        string? socialStatusName = await db.SocialStatuses.Where(s => s.Id == beneficiary.SocialStatusId).Select(s => s.NameAr).FirstOrDefaultAsync(ct);

        AuditSnapshots.AttachToDelete(beneficiary, new
        {
            beneficiaryNumber = beneficiary.BeneficiaryNumber,
            fullNameAr = beneficiary.FullNameAr,
            socialStatusAr = socialStatusName,
            caseTypesAr = caseTypeNames,
            priorityAr = priorityName,
            attachments = attachments.Select(a => new { a.Title, a.OriginalName, a.ContentType, a.SizeBytes }).ToList(),
            usages = usages.Select(u => new { moduleAr = u.ModuleAr, kindAr = u.KindAr, count = u.Count, cancelled = u.Cancelled }).ToList(),
        });

        db.BeneficiaryAttachments.RemoveRange(attachments);
        db.BeneficiaryCaseTypes.RemoveRange(links);
        db.Beneficiaries.Remove(beneficiary);
        await db.SaveChangesAsync(ct);

        return Result.Success<IReadOnlyList<string>>([.. attachments.Select(a => a.StoragePath)]);
    }
}
