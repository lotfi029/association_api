using Beneficiaries.Contracts;
using Beneficiaries.Domain;
using Beneficiaries.Domain.CaseData;
using Beneficiaries.Domain.Errors;
using Beneficiaries.Domain.Needs;
using Beneficiaries.Infrastructure;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using ExpenseLine = Beneficiaries.Domain.CaseData.FamilyExpense;
using IncomeLine = Beneficiaries.Domain.CaseData.FamilyIncome;

namespace Beneficiaries.Application.Features;

/// <summary>FC A2 (F8): the family's stored totals, ALWAYS recomputed from the source rows (active people, income and expense
/// lines, needs and their lines) in the caller's transaction, under the family's advisory key (<c>0x424C</c>,
/// <see cref="FamilyLinkLock"/>) taken exclusively - two concurrent writers to one family serialise, so the stored totals
/// always equal a fresh SUM. Pending changes are flushed first (the query reads the database; the H16 ordering lesson).</summary>
internal static class FamilyTotalsService
{
    public static async Task<FamilyTotals?> RecomputeAsync(BeneficiariesDbContext db, Guid familyId, CancellationToken ct, bool incomeLinesRemoved = false)
    {
        await AdvisoryLock.AcquireXactAsync(db, [FamilyLinkLock.KeyFor(familyId)], ct);
        await db.SaveChangesAsync(ct);
        Family? family = await db.Families.FirstOrDefaultAsync(f => f.Id == familyId, ct);
        if (family is null)
        {
            return null;
        }

        // ERD rule 6 (Z fix): Deceased and Left people are excluded - their own income / expense lines and needs stay as
        // history (the web greys them «لا تُحتسب») but never count. Family-level rows (no person) always count.
        // FC-FIX-2 (Part B): every figure in ONE query (scalar subqueries), not six round trips.
        IQueryable<Guid> gone = db.Beneficiaries.Where(b => b.FamilyId == familyId && b.Status != BeneficiaryStatus.Active).Select(b => b.Id);
        IQueryable<IncomeLine> incomes = db.FamilyIncomes.Where(l => l.FamilyId == familyId && (l.BeneficiaryId == null || !gone.Contains(l.BeneficiaryId.Value)));
        IQueryable<ExpenseLine> expenseLines = db.FamilyExpenses.Where(l => l.FamilyId == familyId && (l.BeneficiaryId == null || !gone.Contains(l.BeneficiaryId.Value)));
        IQueryable<Need> counted = db.Needs.Where(n => n.FamilyId == familyId && (n.BeneficiaryId == null || !gone.Contains(n.BeneficiaryId.Value)));
        IQueryable<Need> open = counted.Where(n => NeedStatuses.Open.Contains(n.Status));
        var t = await db.Families.Where(f => f.Id == familyId).Select(f => new
        {
            Members = db.Beneficiaries.Count(b => b.FamilyId == familyId && b.Status == BeneficiaryStatus.Active),
            Income = incomes.Sum(l => (decimal?)l.Amount),
            HasIncome = incomes.Any(),
            Expenses = expenseLines.Sum(l => (decimal?)l.Amount),
            Needs = counted.Count(n => n.Status != NeedLineStatus.Cancelled),
            Open = open.Count(),
            OneTime = open.Sum(n => (decimal?)n.OneTimeCost),
            Monthly = open.Sum(n => (decimal?)n.MonthlyCost),
            WaitingLines = db.NeedLines.Count(l => l.Status == NeedLineStatus.Waiting && counted.Any(n => n.Id == l.NeedId)),
        }).FirstAsync(ct);
        family.ApplyTotals(
            t.Members, t.Income ?? 0m, t.Expenses ?? 0m, t.HasIncome || incomeLinesRemoved, t.Needs, t.Open, t.WaitingLines,
            NonZero(t.OneTime), NonZero(t.Monthly));
        await db.SaveChangesAsync(ct);
        return ToDto(family);
    }

    /// <summary>EF translates a SQL SUM as <c>COALESCE(SUM(x), 0.0)</c>; an empty open-needs sum is stored and returned as
    /// <c>0</c>, as it was when the open needs were summed in memory (the JSON keeps its shape).</summary>
    private static decimal NonZero(decimal? sum) => sum is decimal d && d != 0m ? d : 0m;

    public static FamilyTotals ToDto(Family f) => new(
        f.MembersCount, f.TotalIncome, f.TotalExpenses, f.NetIncome, f.IncomePerCapita, f.TotalNeedsCount, f.OpenNeedsCount,
        f.WaitingLinesCount, f.OpenNeedsOneTimeCost, f.OpenNeedsMonthlyCost);
}

/// <summary>FC A2/A3 (lifecycle, ERD rule 15): when people move to another family (move, split or merge), THEIR open needs
/// (with the needs' lines and documents), THEIR attachments and THEIR income/expense lines follow them; the family-level ones stay with the family
/// they were recorded on (on a merge, the inactive source keeps them as history). Tracked updates - audited (no set-based
/// write on an <c>IAuditable</c>). Both families' totals are recomputed.</summary>
internal static class CaseDataLifecycle
{
    /// <summary>RVF (merge gap): the source family's OWN open needs (no person) follow it into the target - a merged family is
    /// history, and an open need left on it stayed in the waiting list and editable. A need moves whole; when the target
    /// already has an open need of the same root (one open need per family, person and root), its lines and documents move
    /// into that need and the emptied need goes (the recorded rule-16 delete, like a reopened line's move). The caller holds
    /// both families' keys.</summary>
    public static async Task MergeFamilyNeedsAsync(BeneficiariesDbContext db, Guid fromFamilyId, Guid toFamilyId, CancellationToken ct)
    {
        List<Need> sourceNeeds = await db.Needs.Where(n => n.FamilyId == fromFamilyId && n.BeneficiaryId == null
            && NeedStatuses.Open.Contains(n.Status)).ToListAsync(ct);
        foreach (Need need in sourceNeeds)
        {
            List<Guid> attachmentIds = await db.NeedDocuments.Where(d => d.NeedId == need.Id).Select(d => d.AttachmentId).ToListAsync(ct);
            foreach (Attachment a in await db.Attachments.Where(a => attachmentIds.Contains(a.Id)).ToListAsync(ct))
            {
                a.MoveToFamily(toFamilyId);
            }

            Need? open = await db.Needs.FirstOrDefaultAsync(n => n.FamilyId == toFamilyId && n.BeneficiaryId == null
                && n.CategoryId == need.CategoryId && NeedStatuses.Open.Contains(n.Status), ct);
            if (open is null)
            {
                need.MoveToFamily(toFamilyId);
                continue;
            }

            foreach (NeedLine line in await db.NeedLines.Where(l => l.NeedId == need.Id).ToListAsync(ct))
            {
                line.MoveToNeed(open.Id);
            }

            foreach (NeedDocument document in await db.NeedDocuments.Where(d => d.NeedId == need.Id).ToListAsync(ct))
            {
                document.MoveToNeed(open.Id);
            }

            await db.SaveChangesAsync(ct);
            db.Needs.Remove(need);
            await NeedWrites.RecomputeAsync(db, open, ct);
        }

        await db.SaveChangesAsync(ct);
    }

    public static async Task FollowPeopleAsync(
        BeneficiariesDbContext db, IReadOnlyCollection<Guid> people, Guid fromFamilyId, Guid toFamilyId, CancellationToken ct)
    {
        if (people.Count > 0)
        {
            // ERD rule 15: the person's OPEN needs (with their lines and documents) and their attachments move; a closed need
            // stays as history on the family it was recorded on.
            List<Need> moving = await db.Needs.Where(n => n.FamilyId == fromFamilyId && n.BeneficiaryId != null && people.Contains(n.BeneficiaryId.Value)
                && NeedStatuses.Open.Contains(n.Status)).ToListAsync(ct);
            Guid[] movingIds = [.. moving.Select(n => n.Id)];
            foreach (Need need in moving)
            {
                need.MoveToFamily(toFamilyId);
            }

            HashSet<Guid> movingLines = [.. await db.NeedLines.Where(l => movingIds.Contains(l.NeedId)).Select(l => l.Id).ToListAsync(ct)];
            List<Guid> docAttachments = await db.NeedDocuments.Where(d => movingIds.Contains(d.NeedId)).Select(d => d.AttachmentId).ToListAsync(ct);
            foreach (Attachment a in await db.Attachments.Where(a => a.FamilyId == fromFamilyId
                && (a.BeneficiaryId != null && people.Contains(a.BeneficiaryId.Value) || docAttachments.Contains(a.Id))).ToListAsync(ct))
            {
                a.MoveToFamily(toFamilyId);
            }

            foreach (IncomeLine line in await db.FamilyIncomes.Where(l => l.FamilyId == fromFamilyId && l.BeneficiaryId != null && people.Contains(l.BeneficiaryId.Value)).ToListAsync(ct))
            {
                line.MoveToFamily(toFamilyId, line.NeedLineId is not Guid nl || movingLines.Contains(nl)); // FC-FIX-1 (M4)
            }

            foreach (ExpenseLine line in await db.FamilyExpenses.Where(l => l.FamilyId == fromFamilyId && l.BeneficiaryId != null && people.Contains(l.BeneficiaryId.Value)).ToListAsync(ct))
            {
                line.MoveToFamily(toFamilyId, line.NeedLineId is not Guid nl || movingLines.Contains(nl)); // FC-FIX-1 (M4)
            }
        }

        await db.SaveChangesAsync(ct);
        await FamilyTotalsService.RecomputeAsync(db, fromFamilyId, ct);
        await FamilyTotalsService.RecomputeAsync(db, toFamilyId, ct);
    }
}

/// <summary>FC A2: the standard address chain - every given id exists; a centre belongs to the governorate and a village to
/// the centre (400); a NEWLY chosen one is active (409; one the family already has may stay). D6: the governorate is
/// required on the canonical create only.</summary>
internal static class FamilyAddress
{
    public static async Task<Result> CheckAsync(
        BeneficiariesDbContext db, Guid? governorateId, Guid? centerId, Guid? villageId, Family? current, CancellationToken ct)
    {
        if (centerId is not null && governorateId is null || villageId is not null && centerId is null)
        {
            return Result.Failure(CaseDataErrors.AddressChainInvalid);
        }

        if (governorateId is Guid g)
        {
            bool? active = await db.Governorates.Where(x => x.Id == g).Select(x => (bool?)x.IsActive).FirstOrDefaultAsync(ct);
            if (active is null)
            {
                return Result.Failure(CaseDataErrors.AddressNotFound);
            }

            if (active == false && g != current?.GovernorateId)
            {
                return Result.Failure(CaseDataErrors.AddressInactive);
            }
        }

        if (centerId is Guid c)
        {
            var center = await db.Centers.Where(x => x.Id == c).Select(x => new { x.GovernorateId, x.IsActive }).FirstOrDefaultAsync(ct);
            if (center is null)
            {
                return Result.Failure(CaseDataErrors.AddressNotFound);
            }

            if (center.GovernorateId != governorateId)
            {
                return Result.Failure(CaseDataErrors.AddressChainInvalid);
            }

            if (!center.IsActive && c != current?.CenterId)
            {
                return Result.Failure(CaseDataErrors.AddressInactive);
            }
        }

        if (villageId is Guid v)
        {
            var village = await db.Villages.Where(x => x.Id == v).Select(x => new { x.CenterId, x.IsActive }).FirstOrDefaultAsync(ct);
            if (village is null)
            {
                return Result.Failure(CaseDataErrors.AddressNotFound);
            }

            if (village.CenterId != centerId)
            {
                return Result.Failure(CaseDataErrors.AddressChainInvalid);
            }

            if (!village.IsActive && v != current?.VillageId)
            {
                return Result.Failure(CaseDataErrors.AddressInactive);
            }
        }

        return Result.Success();
    }
}

// ─── lookups ─────────────────────────────────────────────────────────────────────────────────────────────────────────────

internal static class CaseLookupSets
{
    /// <summary>FC-FIX-2 (Part B): the parent and the active filters are applied to the table BEFORE the projection (a Where on
    /// the projected record does not translate - the H17/N9 trap), so a village list reads one centre's villages, never all of
    /// them. <paramref name="parentId"/> applies to centres and villages only.</summary>
    public static IQueryable<CaseLookupItem>? Query(BeneficiariesDbContext db, string kind, Guid? parentId = null, bool includeInactive = true) => kind switch
    {
        CaseLookupKinds.Governorates => db.Governorates.Where(x => includeInactive || x.IsActive)
            .Select(x => new CaseLookupItem(x.Id, x.NameAr, x.SortOrder, x.IsActive, null, x.Code)),
        CaseLookupKinds.Centers => db.Centers.Where(x => (includeInactive || x.IsActive) && (parentId == null || x.GovernorateId == parentId))
            .Select(x => new CaseLookupItem(x.Id, x.NameAr, x.SortOrder, x.IsActive, x.GovernorateId, null)),
        CaseLookupKinds.Villages => db.Villages.Where(x => (includeInactive || x.IsActive) && (parentId == null || x.CenterId == parentId))
            .Select(x => new CaseLookupItem(x.Id, x.NameAr, x.SortOrder, x.IsActive, x.CenterId, null)),
        CaseLookupKinds.IncomeTypes => db.IncomeTypes.Where(x => includeInactive || x.IsActive)
            .Select(x => new CaseLookupItem(x.Id, x.NameAr, x.SortOrder, x.IsActive, null, null)),
        CaseLookupKinds.ExpenseTypes => db.ExpenseTypes.Where(x => includeInactive || x.IsActive)
            .Select(x => new CaseLookupItem(x.Id, x.NameAr, x.SortOrder, x.IsActive, null, null)),
        CaseLookupKinds.DocumentTypes => db.DocumentTypes.Where(x => includeInactive || x.IsActive)
            .Select(x => new CaseLookupItem(x.Id, x.NameAr, x.SortOrder, x.IsActive, null, null)),
        _ => null,
    };

    public static async Task<CaseLookup?> FindAsync(BeneficiariesDbContext db, string kind, Guid id, CancellationToken ct) => kind switch
    {
        CaseLookupKinds.Governorates => await db.Governorates.FirstOrDefaultAsync(x => x.Id == id, ct),
        CaseLookupKinds.Centers => await db.Centers.FirstOrDefaultAsync(x => x.Id == id, ct),
        CaseLookupKinds.Villages => await db.Villages.FirstOrDefaultAsync(x => x.Id == id, ct),
        CaseLookupKinds.IncomeTypes => await db.IncomeTypes.FirstOrDefaultAsync(x => x.Id == id, ct),
        CaseLookupKinds.ExpenseTypes => await db.ExpenseTypes.FirstOrDefaultAsync(x => x.Id == id, ct),
        CaseLookupKinds.DocumentTypes => await db.DocumentTypes.FirstOrDefaultAsync(x => x.Id == id, ct),
        _ => null,
    };
}

internal sealed class GetCaseLookupsHandler(BeneficiariesDbContext db) : IQueryHandler<GetCaseLookupsQuery, IReadOnlyList<CaseLookupItem>>
{
    public async Task<Result<IReadOnlyList<CaseLookupItem>>> HandleAsync(GetCaseLookupsQuery query, CancellationToken ct = default)
    {
        IQueryable<CaseLookupItem>? rows = CaseLookupSets.Query(db, query.Kind, query.ParentId, query.IncludeInactive);
        if (rows is null)
        {
            return Result.Failure<IReadOnlyList<CaseLookupItem>>(CaseDataErrors.LookupKindUnknown);
        }

        // Filtered in SQL; ordered in memory (ordinal name order, the same on every database collation).
        List<CaseLookupItem> list = await rows.ToListAsync(ct);
        return list.OrderBy(r => r.SortOrder).ThenBy(r => r.NameAr, StringComparer.Ordinal).ThenBy(r => r.Id).ToList();
    }
}

internal sealed class CaseLookupValidator : AbstractValidator<CreateCaseLookupCommand>
{
    public CaseLookupValidator()
    {
        RuleFor(c => c.NameAr).NotEmpty().WithMessage("الاسم مطلوب.").MaximumLength(CaseLookup.NameMax);
        RuleFor(c => c.Code).Matches("^[0-9]{2}$").When(c => !string.IsNullOrWhiteSpace(c.Code)).WithMessage("كود المحافظة رقمان.");
        RuleFor(c => c.SortOrder).InclusiveBetween(0, 10000).When(c => c.SortOrder is not null);
    }
}

internal sealed class UpdateCaseLookupValidator : AbstractValidator<UpdateCaseLookupCommand>
{
    public UpdateCaseLookupValidator()
    {
        RuleFor(c => c.NameAr).NotEmpty().WithMessage("الاسم مطلوب.").MaximumLength(CaseLookup.NameMax);
        RuleFor(c => c.Code).Matches("^[0-9]{2}$").When(c => !string.IsNullOrWhiteSpace(c.Code)).WithMessage("كود المحافظة رقمان.");
        RuleFor(c => c.SortOrder).InclusiveBetween(0, 10000).When(c => c.SortOrder is not null);
    }
}

/// <summary>Settings.Update (the lookup permission). A centre needs its governorate, a village its centre; names are unique
/// per list (per parent for centres and villages) - checked first (409), the unique index is the backstop.</summary>
internal sealed class CreateCaseLookupHandler(BeneficiariesDbContext db) : ICommandHandler<CreateCaseLookupCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateCaseLookupCommand command, CancellationToken ct = default)
    {
        if (CaseLookupSets.Query(db, command.Kind) is null)
        {
            return Result.Failure<Guid>(CaseDataErrors.LookupKindUnknown);
        }

        string name = command.NameAr.Trim();
        int sort = command.SortOrder ?? 0;
        Result<CaseLookup> row;
        switch (command.Kind)
        {
            case CaseLookupKinds.Centers:
                if (command.ParentId is not Guid gov)
                {
                    return Result.Failure<Guid>(CaseDataErrors.LookupParentRequired);
                }

                if (!await db.Governorates.AnyAsync(g => g.Id == gov, ct))
                {
                    return Result.Failure<Guid>(CaseDataErrors.LookupParentNotFound);
                }

                row = Lift(Center.Create(gov, name, sort));
                break;
            case CaseLookupKinds.Villages:
                if (command.ParentId is not Guid center)
                {
                    return Result.Failure<Guid>(CaseDataErrors.LookupParentRequired);
                }

                if (!await db.Centers.AnyAsync(c => c.Id == center, ct))
                {
                    return Result.Failure<Guid>(CaseDataErrors.LookupParentNotFound);
                }

                row = Lift(Village.Create(center, name, sort));
                break;
            case CaseLookupKinds.Governorates:
                row = Lift(Governorate.Create(name, sort, command.Code));
                break;
            case CaseLookupKinds.IncomeTypes:
                row = Lift(IncomeType.Create(name, sort));
                break;
            case CaseLookupKinds.ExpenseTypes:
                row = Lift(ExpenseType.Create(name, sort));
                break;
            default:
                row = Lift(DocumentType.Create(name, sort));
                break;
        }

        Guid? parent = command.Kind is CaseLookupKinds.Centers or CaseLookupKinds.Villages ? command.ParentId : null;
        if ((await CaseLookupSets.Query(db, command.Kind, parent)!.ToListAsync(ct)).Any(r => r.NameAr == name && r.ParentId == parent))
        {
            return Result.Failure<Guid>(CaseDataErrors.LookupNameTaken);
        }

        if (row.IsFailure)
        {
            return row.Error;
        }

        db.Add(row.Value!);
        await db.SaveChangesAsync(ct);
        return row.Value!.Id;
    }

    private static Result<CaseLookup> Lift<T>(Result<T> created)
        where T : CaseLookup => created.IsFailure ? created.Error : created.Value!;
}

internal sealed class UpdateCaseLookupHandler(BeneficiariesDbContext db) : ICommandHandler<UpdateCaseLookupCommand>
{
    public async Task<Result> HandleAsync(UpdateCaseLookupCommand command, CancellationToken ct = default)
    {
        if (CaseLookupSets.Query(db, command.Kind) is null)
        {
            return Result.Failure(CaseDataErrors.LookupKindUnknown);
        }

        CaseLookup? row = await CaseLookupSets.FindAsync(db, command.Kind, command.Id, ct);
        if (row is null)
        {
            return Result.Failure(CaseDataErrors.LookupNotFound);
        }

        string name = command.NameAr.Trim();
        Guid? parent = row switch { Center c => c.GovernorateId, Village v => v.CenterId, _ => null };
        if ((await CaseLookupSets.Query(db, command.Kind, parent)!.ToListAsync(ct)).Any(r => r.NameAr == name && r.ParentId == parent && r.Id != command.Id))
        {
            return Result.Failure(CaseDataErrors.LookupNameTaken);
        }

        Result updated = row.Update(name, command.SortOrder ?? row.SortOrder);
        if (updated.IsFailure)
        {
            return updated.Error;
        }

        if (row is Governorate g)
        {
            g.SetCode(command.Code);
        }

        row.SetActiveState(command.IsActive);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

// ─── money ───────────────────────────────────────────────────────────────────────────────────────────────────────────────

internal sealed class GetFamilyMoneyHandler(BeneficiariesDbContext db, ICurrentUser currentUser) : IQueryHandler<GetFamilyMoneyQuery, FamilyMoneyDto>
{
    public async Task<Result<FamilyMoneyDto>> HandleAsync(GetFamilyMoneyQuery query, CancellationToken ct = default)
    {
        if (query.Kind is not ("incomes" or "expenses"))
        {
            return Result.Failure<FamilyMoneyDto>(CaseDataErrors.MoneyKindUnknown);
        }

        if (!await db.Families.AnyAsync(f => f.Id == query.FamilyId, ct))
        {
            return Result.Failure<FamilyMoneyDto>(FamilyErrors.NotFound);
        }

        bool health = currentUser.HasHealth();
        List<MoneyLineDto> lines = await FamilyMoney.ReadAsync(db, query.FamilyId, query.Kind, health, ct);
        return new FamilyMoneyDto(lines, lines.Sum(l => l.Amount));
    }
}

internal static class FamilyMoney
{
    private sealed record Raw(Guid Id, Guid? BeneficiaryId, Guid TypeId, Guid? NeedLineId, decimal Amount, string? Note);

    public static async Task<List<MoneyLineDto>> ReadAsync(BeneficiariesDbContext db, Guid familyId, string kind, bool health, CancellationToken ct)
    {
        List<Raw> raw = kind == "incomes"
            ? await db.FamilyIncomes.Where(l => l.FamilyId == familyId)
                .Select(l => new Raw(l.Id, l.BeneficiaryId, l.IncomeTypeId, l.NeedLineId, l.Amount, l.Note)).ToListAsync(ct)
            : await db.FamilyExpenses.Where(l => l.FamilyId == familyId)
                .Select(l => new Raw(l.Id, l.BeneficiaryId, l.ExpenseTypeId, l.NeedLineId, l.Amount, l.Note)).ToListAsync(ct);
        Guid[] typeIds = [.. raw.Select(r => r.TypeId).Distinct()];
        Dictionary<Guid, string> types = kind == "incomes"
            ? await db.IncomeTypes.Where(t => typeIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => t.NameAr, ct)
            : await db.ExpenseTypes.Where(t => typeIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => t.NameAr, ct);
        Guid[] personIds = [.. raw.Select(r => r.BeneficiaryId).OfType<Guid>().Distinct()];
        Dictionary<Guid, string> people = await db.Beneficiaries.Where(b => personIds.Contains(b.Id)).ToDictionaryAsync(b => b.Id, b => b.FullNameAr, ct);
        Guid[] lineIds = [.. raw.Select(r => r.NeedLineId).OfType<Guid>().Distinct()];
        var needLines = await (
            from l in db.NeedLines
            join n in db.Needs on l.NeedId equals n.Id
            join c in db.NeedCategories on l.CategoryId equals c.Id
            join root in db.NeedCategories on n.CategoryId equals root.Id
            where lineIds.Contains(l.Id)
            select new { l.Id, n.NeedNumber, c.NameAr, root.IsSensitive }).ToListAsync(ct);
        var lineInfo = needLines.ToDictionary(x => x.Id);
        return [.. raw
            .Select(r =>
            {
                bool restricted = !health && r.NeedLineId is Guid nl && lineInfo.TryGetValue(nl, out var i) && i.IsSensitive;
                string? lineAr = r.NeedLineId is Guid nl2 && lineInfo.TryGetValue(nl2, out var j) ? $"{j.NeedNumber} — {j.NameAr}" : null;
                return new MoneyLineDto(
                    r.Id, r.BeneficiaryId, r.BeneficiaryId is Guid p && people.TryGetValue(p, out string? pn) ? pn : null,
                    r.TypeId, types.GetValueOrDefault(r.TypeId, "—"), restricted ? null : r.NeedLineId, restricted ? null : lineAr,
                    r.Amount, restricted ? null : r.Note, restricted);
            })
            .OrderBy(l => l.TypeAr).ThenBy(l => l.BeneficiaryNameAr).ThenBy(l => l.Id)];
    }
}

internal sealed class ReplaceFamilyMoneyValidator : AbstractValidator<ReplaceFamilyMoneyCommand>
{
    public ReplaceFamilyMoneyValidator()
    {
        RuleFor(c => c.Lines).NotNull().Must(l => l is null || l.Count <= 100).WithMessage("حتى 100 بند.");
        RuleForEach(c => c.Lines).ChildRules(l =>
        {
            l.RuleFor(x => x.TypeId).NotEmpty().WithMessage("اختر النوع.");
            l.RuleFor(x => x.Amount).GreaterThanOrEqualTo(0).WithMessage("المبلغ لا يكون سالبًا.")
                .LessThanOrEqualTo(10_000_000).PrecisionScale(12, 2, true).WithMessage("المبلغ: رقم بخانتين عشريتين على الأكثر.");
            l.RuleFor(x => x.Note).MaximumLength(FamilyMoneyLine.NoteMax);
        });
    }
}

/// <summary>Inventory.Beneficiaries.Update. <c>PUT /api/families/{id}/incomes|expenses</c> replaces the family's list (plan
/// §4): the old rows are deleted (a recorded BR-007 exception - case-study lines; the audit log keeps them) and the new
/// ones inserted, then the totals are recomputed (F8). A person must be in the family; a need line must be one of the
/// family's and SETS the person (schema §8); no two lines share (person, type, need line). Without <c>Members.Health</c> a
/// restricted line (tied to a sensitive need line) is kept exactly as stored and a sent line carrying its id is ignored.</summary>
internal sealed class ReplaceFamilyMoneyHandler(BeneficiariesDbContext db, ICurrentUser currentUser) : ICommandHandler<ReplaceFamilyMoneyCommand, FamilyTotals>
{
    public async Task<Result<FamilyTotals>> HandleAsync(ReplaceFamilyMoneyCommand command, CancellationToken ct = default)
    {
        bool incomes = command.Kind == "incomes";
        if (!incomes && command.Kind != "expenses")
        {
            return Result.Failure<FamilyTotals>(CaseDataErrors.MoneyKindUnknown);
        }

        await AdvisoryLock.AcquireXactAsync(db, [FamilyLinkLock.KeyFor(command.FamilyId)], ct);
        if (!await db.Families.AnyAsync(f => f.Id == command.FamilyId, ct))
        {
            return Result.Failure<FamilyTotals>(FamilyErrors.NotFound);
        }

        bool health = currentUser.HasHealth();
        IQueryable<Guid> sensitive = SensitiveNeeds.LineIds(db);
        List<FamilyMoneyLine> stored = incomes
            ? [.. await db.FamilyIncomes.Where(l => l.FamilyId == command.FamilyId).ToListAsync(ct)]
            : [.. await db.FamilyExpenses.Where(l => l.FamilyId == command.FamilyId).ToListAsync(ct)];
        Guid[] storedLineIds = [.. stored.Select(s => s.NeedLineId).OfType<Guid>().Distinct()];
        HashSet<Guid> restricted = health || storedLineIds.Length == 0
            ? []
            : [.. await sensitive.Where(id => storedLineIds.Contains(id)).ToListAsync(ct)];
        List<FamilyMoneyLine> kept = [.. stored.Where(s => s.NeedLineId is Guid nl && restricted.Contains(nl))];
        HashSet<Guid> keptIds = [.. kept.Select(k => k.Id)];
        List<MoneyLineInput> sent = [.. command.Lines.Where(l => l.Id is not Guid id || !keptIds.Contains(id))];

        Guid[] typeIds = [.. sent.Select(l => l.TypeId).Distinct()];
        var types = incomes
            ? await db.IncomeTypes.Where(t => typeIds.Contains(t.Id)).Select(t => new { t.Id, t.IsActive }).ToListAsync(ct)
            : await db.ExpenseTypes.Where(t => typeIds.Contains(t.Id)).Select(t => new { t.Id, t.IsActive }).ToListAsync(ct);
        if (types.Count != typeIds.Length)
        {
            return Result.Failure<FamilyTotals>(CaseDataErrors.MoneyTypeNotFound);
        }

        HashSet<Guid> storedTypes = [.. stored.Select(s => incomes ? ((IncomeLine)s).IncomeTypeId : ((ExpenseLine)s).ExpenseTypeId)];
        if (types.Any(t => !t.IsActive && !storedTypes.Contains(t.Id)))
        {
            return Result.Failure<FamilyTotals>(CaseDataErrors.MoneyTypeInactive);
        }

        HashSet<Guid> familyPeople = [.. await db.Beneficiaries.Where(b => b.FamilyId == command.FamilyId).Select(b => b.Id).ToListAsync(ct)];
        Guid[] needLineIds = [.. sent.Select(l => l.NeedLineId).OfType<Guid>().Distinct()];
        Dictionary<Guid, Guid?> lineOwner = await (
            from l in db.NeedLines
            join n in db.Needs on l.NeedId equals n.Id
            where needLineIds.Contains(l.Id) && n.FamilyId == command.FamilyId
            select new { l.Id, n.BeneficiaryId }).ToDictionaryAsync(x => x.Id, x => x.BeneficiaryId, ct);
        HashSet<Guid> sensitiveSent = health ? [] : [.. await sensitive.Where(id => needLineIds.Contains(id)).ToListAsync(ct)];

        var keys = new HashSet<(Guid?, Guid, Guid?)>(kept.Select(k => (k.BeneficiaryId, incomes ? ((IncomeLine)k).IncomeTypeId : ((ExpenseLine)k).ExpenseTypeId, k.NeedLineId)));
        var fresh = new List<FamilyMoneyLine>();
        foreach (MoneyLineInput line in sent)
        {
            Guid? person = line.BeneficiaryId;
            if (line.NeedLineId is Guid nl)
            {
                if (!lineOwner.TryGetValue(nl, out Guid? owner) || sensitiveSent.Contains(nl))
                {
                    return Result.Failure<FamilyTotals>(CaseDataErrors.MoneyNeedLineNotInFamily);
                }

                person = owner ?? person;
            }

            if (person is Guid p && !familyPeople.Contains(p))
            {
                return Result.Failure<FamilyTotals>(CaseDataErrors.MoneyBeneficiaryNotInFamily);
            }

            if (!keys.Add((person, line.TypeId, line.NeedLineId)))
            {
                return Result.Failure<FamilyTotals>(CaseDataErrors.MoneyLineDuplicate);
            }

            Result<FamilyMoneyLine> created = incomes
                ? Lift(IncomeLine.Create(command.FamilyId, person, line.TypeId, line.NeedLineId, line.Amount, line.Note))
                : Lift(ExpenseLine.Create(command.FamilyId, person, line.TypeId, line.NeedLineId, line.Amount, line.Note));
            if (created.IsFailure)
            {
                return created.Error;
            }

            fresh.Add(created.Value!);
        }

        db.RemoveRange(stored.Where(s => !keptIds.Contains(s.Id)));
        await db.SaveChangesAsync(ct);
        db.AddRange(fresh);
        // FC-FIX-2 (R-H3, D4): removing the last income line sets the monthly income to the (now zero) lines' total.
        bool incomeLinesRemoved = incomes && stored.Count > 0 && fresh.Count == 0 && keptIds.Count == 0;
        FamilyTotals? totals = await FamilyTotalsService.RecomputeAsync(db, command.FamilyId, ct, incomeLinesRemoved);
        return totals!;
    }

    private static Result<FamilyMoneyLine> Lift<T>(Result<T> created)
        where T : FamilyMoneyLine => created.IsFailure ? created.Error : created.Value!;
}

// ─── housing and research ────────────────────────────────────────────────────────────────────────────────────────────────

internal static class CaseEnums
{
    public static string? Name<T>(T? v)
        where T : struct, Enum => v?.ToString();

    public static string? Ar<T>(T? v)
        where T : struct, Enum => v is null ? null : CaseDataLabels.Ar(v.Value);

    /// <summary>A null/blank value is "not set"; anything else must be a defined name.</summary>
    public static bool TryParse<T>(string? s, out T? value)
        where T : struct, Enum
    {
        value = null;
        if (string.IsNullOrWhiteSpace(s))
        {
            return true;
        }

        if (EnumInput.TryParseDefined(s, out T parsed))
        {
            value = parsed;
            return true;
        }

        return false;
    }
}

internal sealed class GetFamilyHousingHandler(BeneficiariesDbContext db) : IQueryHandler<GetFamilyHousingQuery, HousingDto>
{
    public async Task<Result<HousingDto>> HandleAsync(GetFamilyHousingQuery query, CancellationToken ct = default)
    {
        if (!await db.Families.AnyAsync(f => f.Id == query.FamilyId, ct))
        {
            return Result.Failure<HousingDto>(FamilyErrors.NotFound);
        }

        FamilyHousing? h = await db.FamilyHousing.AsNoTracking().FirstOrDefaultAsync(x => x.Id == query.FamilyId, ct);
        return HousingRead.From(h);
    }
}

internal static class HousingRead
{
    public static HousingDto From(FamilyHousing? h) => h is null
        ? new HousingDto(null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null)
        : new HousingDto(
            CaseEnums.Name(h.DwellingType), CaseEnums.Ar(h.DwellingType), CaseEnums.Name(h.Tenure), CaseEnums.Ar(h.Tenure),
            h.FloorsCount, h.RoomsCount, CaseEnums.Name(h.Bathroom), CaseEnums.Ar(h.Bathroom), CaseEnums.Name(h.Roof), CaseEnums.Ar(h.Roof),
            CaseEnums.Name(h.Walls), CaseEnums.Ar(h.Walls), CaseEnums.Name(h.Flooring), CaseEnums.Ar(h.Flooring),
            CaseEnums.Name(h.Paint), CaseEnums.Ar(h.Paint), CaseEnums.Name(h.OverallCondition), CaseEnums.Ar(h.OverallCondition), h.Notes);

    public static ResearchDto From(FamilyResearch? r) => r is null
        ? new ResearchDto(null, null, null, null, false, false, null, null, null, null)
        : new ResearchDto(
            r.ResearcherName, r.ResearchDate, CaseEnums.Name(r.ResearcherOpinion), CaseEnums.Ar(r.ResearcherOpinion), r.AidInKind,
            r.AidCash, r.ResearcherNotes, r.ReviewerName, r.ReviewDate, r.ReviewerNotes);
}

internal sealed class UpdateFamilyHousingValidator : AbstractValidator<UpdateFamilyHousingCommand>
{
    public UpdateFamilyHousingValidator()
    {
        RuleFor(c => c.Housing).NotNull();
        RuleFor(c => c.Housing.FloorsCount).InclusiveBetween((short)0, (short)50).When(c => c.Housing?.FloorsCount is not null).WithMessage("عدد الأدوار من 0 إلى 50.");
        RuleFor(c => c.Housing.RoomsCount).InclusiveBetween((short)0, (short)50).When(c => c.Housing?.RoomsCount is not null).WithMessage("عدد الغرف من 0 إلى 50.");
        RuleFor(c => c.Housing.Notes).MaximumLength(FamilyHousing.NotesMax).When(c => c.Housing is not null);
    }
}

internal sealed class UpdateFamilyHousingHandler(BeneficiariesDbContext db) : ICommandHandler<UpdateFamilyHousingCommand>
{
    public async Task<Result> HandleAsync(UpdateFamilyHousingCommand command, CancellationToken ct = default)
    {
        // RVF: the family key first - two first saves can't both insert the 1:1 row (a 23505 became a generic 409).
        await AdvisoryLock.AcquireXactAsync(db, [FamilyLinkLock.KeyFor(command.FamilyId)], ct);
        if (!await db.Families.AnyAsync(f => f.Id == command.FamilyId, ct))
        {
            return Result.Failure(FamilyErrors.NotFound);
        }

        HousingRequest r = command.Housing;
        if (!CaseEnums.TryParse(r.DwellingType, out DwellingType? dwelling) || !CaseEnums.TryParse(r.Tenure, out HousingTenure? tenure)
            || !CaseEnums.TryParse(r.Bathroom, out BathroomKind? bathroom) || !CaseEnums.TryParse(r.Roof, out RoofKind? roof)
            || !CaseEnums.TryParse(r.Walls, out WallsKind? walls) || !CaseEnums.TryParse(r.Flooring, out FlooringKind? flooring)
            || !CaseEnums.TryParse(r.Paint, out PaintKind? paint) || !CaseEnums.TryParse(r.OverallCondition, out HousingCondition? condition))
        {
            return Result.Failure(CaseDataErrors.EnumInvalid);
        }

        FamilyHousing? h = await db.FamilyHousing.FirstOrDefaultAsync(x => x.Id == command.FamilyId, ct);
        if (h is null)
        {
            h = FamilyHousing.For(command.FamilyId);
            db.FamilyHousing.Add(h);
        }

        h.Update(dwelling, tenure, r.FloorsCount, r.RoomsCount, bathroom, roof, walls, flooring, paint, condition, r.Notes);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class GetFamilyResearchHandler(BeneficiariesDbContext db) : IQueryHandler<GetFamilyResearchQuery, ResearchDto>
{
    public async Task<Result<ResearchDto>> HandleAsync(GetFamilyResearchQuery query, CancellationToken ct = default)
    {
        if (!await db.Families.AnyAsync(f => f.Id == query.FamilyId, ct))
        {
            return Result.Failure<ResearchDto>(FamilyErrors.NotFound);
        }

        return HousingRead.From(await db.FamilyResearch.AsNoTracking().FirstOrDefaultAsync(x => x.Id == query.FamilyId, ct));
    }
}

internal sealed class UpdateFamilyResearchValidator : AbstractValidator<UpdateFamilyResearchCommand>
{
    public UpdateFamilyResearchValidator()
    {
        RuleFor(c => c.Research).NotNull();
        RuleFor(c => c.Research.ResearcherName).MaximumLength(FamilyResearch.NameMax).When(c => c.Research is not null);
        RuleFor(c => c.Research.ReviewerName).MaximumLength(FamilyResearch.NameMax).When(c => c.Research is not null);
        RuleFor(c => c.Research.ResearcherNotes).MaximumLength(FamilyResearch.NotesMax).When(c => c.Research is not null);
        RuleFor(c => c.Research.ReviewerNotes).MaximumLength(FamilyResearch.NotesMax).When(c => c.Research is not null);
    }
}

internal sealed class UpdateFamilyResearchHandler(BeneficiariesDbContext db) : ICommandHandler<UpdateFamilyResearchCommand>
{
    public async Task<Result> HandleAsync(UpdateFamilyResearchCommand command, CancellationToken ct = default)
    {
        // RVF: the family key first - two first saves can't both insert the 1:1 row (a 23505 became a generic 409).
        await AdvisoryLock.AcquireXactAsync(db, [FamilyLinkLock.KeyFor(command.FamilyId)], ct);
        if (!await db.Families.AnyAsync(f => f.Id == command.FamilyId, ct))
        {
            return Result.Failure(FamilyErrors.NotFound);
        }

        ResearchRequest r = command.Research;
        if (!CaseEnums.TryParse(r.ResearcherOpinion, out ResearcherOpinion? opinion))
        {
            return Result.Failure(CaseDataErrors.EnumInvalid);
        }

        FamilyResearch? row = await db.FamilyResearch.FirstOrDefaultAsync(x => x.Id == command.FamilyId, ct);
        if (row is null)
        {
            row = FamilyResearch.For(command.FamilyId);
            db.FamilyResearch.Add(row);
        }

        row.Update(r.ResearcherName, r.ResearchDate, opinion, r.AidInKind, r.AidCash, r.ResearcherNotes, r.ReviewerName, r.ReviewDate, r.ReviewerNotes);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
