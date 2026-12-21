using Beneficiaries.Contracts;
using Beneficiaries.Contracts.Needs;
using Beneficiaries.Domain;
using Beneficiaries.Domain.CaseData;
using Beneficiaries.Domain.Errors;
using Beneficiaries.Domain.Needs;
using Beneficiaries.Infrastructure;
using BuildingBlocks.Auditing;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Beneficiaries.Application.Features;

internal sealed class DeleteFamilyValidator : AbstractValidator<DeleteFamilyCommand>
{
    public DeleteFamilyValidator() => RuleFor(c => c.Id).NotEmpty();
}

/// <summary>
/// Inventory.Families.Delete (Admin only). <b>BR-007 exception #1 (owner-approved, change #3):</b> an INACTIVE
/// beneficiary that nothing links to is deleted - its row, its case-type links and its attachment rows (the files go
/// after commit, at the endpoint). The order:
/// <list type="number">
/// <item>the EXCLUSIVE <see cref="FamilyLinkLock"/> - every link path holds the same key shared while it checks and
/// writes (<see cref="FamilyLinkGuard"/>), so no link can land between the usage count and the delete;</item>
/// <item>404 when missing; 409 <c>Family.Active</c> when active;</item>
/// <item>every registered <see cref="IFamilyUsageProbe"/> (Inventory, Kitchen, Finance) - any count above zero is
/// 409 <c>Family.InUse</c>, its Args the Arabic list, its <c>usages</c> extension every row;</item>
/// <item>R9: the audit snapshot - the row's own values are in its Delete audit row anyway; the snapshot adds the
/// case-type and priority NAMES, each attachment's title, file name and size, and the probe results (all zero) under
/// <c>old_values.deleteSnapshot</c>;</item>
/// <item>tracked deletes (attachments, links, the family's members, the row), so each writes its own Delete audit row
/// too; the family's events go through the one trigger exception <c>FamiliesV1</c> made for this delete.</item>
/// <item>FAM-A1 (plan §4.6): the family (this row) goes with its members, and the snapshot lists them; a family that took
/// part in a merge (either side) is linked - 409 <c>Family.InUse</c> «دمج أسر».</item>
/// </list>
/// The audit rows already written about the beneficiary stay (history). Returns the attachments' stored paths.
/// </summary>
internal sealed class DeleteFamilyHandler(
    BeneficiariesDbContext db, IEnumerable<IFamilyUsageProbe> probes, IEnumerable<INeedUsageProbe> needProbes)
    : ICommandHandler<DeleteFamilyCommand, IReadOnlyList<string>>
{
    public async Task<Result<IReadOnlyList<string>>> HandleAsync(DeleteFamilyCommand command, CancellationToken ct = default)
    {
        await AdvisoryLock.AcquireXactAsync(db, [FamilyLinkLock.KeyFor(command.Id)], ct);

        Family? beneficiary = await db.Families.FirstOrDefaultAsync(b => b.Id == command.Id, ct);
        if (beneficiary is null)
        {
            return Result.Failure<IReadOnlyList<string>>(FamilyErrors.NotFound);
        }

        if (beneficiary.IsActive)
        {
            return Result.Failure<IReadOnlyList<string>>(FamilyErrors.ActiveCannotDelete);
        }

        List<FamilyUsage> usages = [];
        foreach (IFamilyUsageProbe probe in probes)
        {
            usages.AddRange(await probe.CountAsync(command.Id, ct));
        }

        // FAM-A1/A4 (plan §4.6): a family that was the source or the target of a merge is linked - its history explains
        // another family's.
        // Kept out of the probes' list (it is this module's own fact), so the snapshot's probe rows stay the BS-A4 six.
        int merges = await db.Families.CountAsync(b => b.MergedIntoId == command.Id, ct) + (beneficiary.MergedIntoId is null ? 0 : 1);

        List<FamilyUsage> used = [.. usages.Where(u => u.Count > 0)];
        if (merges > 0)
        {
            used.Add(new FamilyUsage("المستفيدون", "دمج أسر", merges));
        }

        // NWF (D13): a need that another module's document points at keeps the family - delete or cancel that document first.
        Guid[] familyNeedIds = await db.Needs.Where(n => n.FamilyId == command.Id).Select(n => n.Id).ToArrayAsync(ct);
        int linkedNeeds = 0;
        foreach (INeedUsageProbe probe in needProbes)
        {
            linkedNeeds += familyNeedIds.Length == 0 ? 0 : (await probe.GetAsync(familyNeedIds, ct)).Count(u => u.Numbers.Count > 0);
        }

        if (linkedNeeds > 0)
        {
            used.Add(new FamilyUsage("المستفيدون", "احتياجات لها مستندات", linkedNeeds));
        }

        if (used.Count > 0)
        {
            // BS-A8 (M3): «كفالات: 2 (منها 1 ملغاة)» - the cancelled share is shown, and still blocks.
            string usageAr = string.Join("، ", used.Select(u => u.Cancelled > 0 ? $"{u.KindAr}: {u.Count} (منها {u.Cancelled} ملغاة)" : $"{u.KindAr}: {u.Count}"));
            return Result.Failure<IReadOnlyList<string>>(FamilyErrors.InUse(
                usageAr, [.. used.Select(u => (object)new { moduleAr = u.ModuleAr, kindAr = u.KindAr, count = u.Count, cancelled = u.Cancelled })]));
        }

        List<FamilyCaseType> links = await db.FamilyCaseTypes.Where(l => l.FamilyId == command.Id).ToListAsync(ct);
        List<Attachment> attachments = await db.Attachments.Where(a => a.FamilyId == command.Id).ToListAsync(ct);
        Guid[] caseTypeIds = [.. links.Select(l => l.CaseTypeId)];
        List<string> caseTypeNames = await db.CaseTypes.Where(c => caseTypeIds.Contains(c.Id)).OrderBy(c => c.NameAr).Select(c => c.NameAr).ToListAsync(ct);
        string? priorityName = beneficiary.PriorityId is Guid priorityId
            ? await db.BeneficiaryPriorities.Where(p => p.Id == priorityId).Select(p => p.NameAr).FirstOrDefaultAsync(ct)
            : null;
        List<Beneficiary> members = await db.Beneficiaries.Where(m => m.FamilyId == command.Id).OrderBy(m => m.BeneficiaryNumber).ToListAsync(ct);
        int eventCount = await db.FamilyEvents.CountAsync(e => e.FamilyId == command.Id, ct);

        // FC-FIX-2 (R-H1, ERD rule 16): the case study goes with the family - needs and their documents, the income
        // and expense lines, housing and research. Tracked deletes (each writes its own audit row) loaded BEFORE the
        // people: the person foreign keys are RESTRICT, and EF orders the tracked deletes dependents-first.
        List<Need> needs = await db.Needs.Where(n => n.FamilyId == command.Id).OrderBy(n => n.Number).ToListAsync(ct);
        Guid[] needIds = [.. needs.Select(n => n.Id)];
        List<NeedDocument> needDocuments = needIds.Length == 0 ? [] : await db.NeedDocuments.Where(d => needIds.Contains(d.NeedId)).ToListAsync(ct);
        List<FamilyIncome> incomes = await db.FamilyIncomes.Where(m => m.FamilyId == command.Id).ToListAsync(ct);
        List<FamilyExpense> expenses = await db.FamilyExpenses.Where(m => m.FamilyId == command.Id).ToListAsync(ct);
        FamilyHousing? housing = await db.FamilyHousing.FirstOrDefaultAsync(h => h.Id == command.Id, ct);
        FamilyResearch? research = await db.FamilyResearch.FirstOrDefaultAsync(r => r.Id == command.Id, ct);

        AuditSnapshots.AttachToDelete(beneficiary, new
        {
            beneficiaryNumber = beneficiary.FamilyNumber,
            fullNameAr = beneficiary.NameAr,
            caseTypesAr = caseTypeNames,
            priorityAr = priorityName,
            attachments = attachments.Select(a => new { a.Title, a.OriginalName, a.ContentType, a.SizeBytes }).ToList(),
            // FAM-A1 (plan §4.6): the members go with the family, so the snapshot keeps them (and the events' count).
            members = members.Select(m => new
            {
                number = m.BeneficiaryNumber,
                fullNameAr = m.FullNameAr,
                relationAr = m.RelationAr,
                isHead = m.IsHead,
                gender = m.Gender?.ToString(),
                nationalId = m.NationalId,
                dateOfBirth = m.DateOfBirth,
                status = m.Status.ToString(),
                notes = m.Notes,
            }).ToList(),
            eventCount,
            // FC-FIX-2 (R-H1): the case study that goes with it (counts and need numbers; each row has its own Delete audit row).
            caseStudy = new
            {
                needs = needs.Select(n => n.Number).ToList(),
                needDocuments = needDocuments.Count,
                incomeLines = incomes.Count,
                expenseLines = expenses.Count,
                housing = housing is not null,
                research = research is not null,
            },
            usages = usages.Select(u => new { moduleAr = u.ModuleAr, kindAr = u.KindAr, count = u.Count, cancelled = u.Cancelled }).ToList(),
        });

        db.NeedDocuments.RemoveRange(needDocuments);
        db.FamilyIncomes.RemoveRange(incomes);
        db.FamilyExpenses.RemoveRange(expenses);
        db.Needs.RemoveRange(needs);
        if (housing is not null)
        {
            db.FamilyHousing.Remove(housing);
        }

        if (research is not null)
        {
            db.FamilyResearch.Remove(research);
        }

        db.Attachments.RemoveRange(attachments);
        db.FamilyCaseTypes.RemoveRange(links);
        db.Beneficiaries.RemoveRange(members);
        if (eventCount > 0)
        {
            // FamilyEvents is insert-only; its trigger lets exactly this family's rows go for this transaction (R12 - the
            // family delete is the one exception, FamiliesV1). Set-based on purpose: FamilyEvent is not IAuditable - the
            // event count is in the family's Delete snapshot above.
            await db.Database.ExecuteSqlAsync($"SELECT set_config('ben.family_delete', {command.Id.ToString()}, true)", ct);
            await db.FamilyEvents.Where(e => e.FamilyId == command.Id).ExecuteDeleteAsync(ct);
        }

        db.Families.Remove(beneficiary);
        await db.SaveChangesAsync(ct);

        return Result.Success<IReadOnlyList<string>>([.. attachments.Select(a => a.StoragePath)]);
    }
}
