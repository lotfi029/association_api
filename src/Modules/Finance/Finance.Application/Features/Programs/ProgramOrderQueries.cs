using Beneficiaries.Contracts;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Web.Files;
using Finance.Application.Features.SponsorMonth;
using Finance.Contracts;
using Finance.Contracts.Programs;
using Finance.Domain.Errors;
using Finance.Domain.Programs;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using FluentValidation;
using Hr.Contracts;
using Inventory.Contracts;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Finance.Application.Features.Programs;

/// <summary>SE-3: one order's summary, built from its active lines (a cancelled order keeps the lines it had).</summary>
internal static class ProgramOrderReads
{
    public static ProgramOrderSummary Summary(
        ProgramOrder o, IReadOnlyCollection<ProgramOrderLine> lines, IReadOnlyDictionary<Guid, string> employees)
    {
        List<ProgramOrderLine> live = o.Status == ProgramOrderStatus.Cancelled ? [.. lines] : [.. lines.Where(l => l.IsActive)];
        decimal? quantity = o.Kind == SupportKind.Goods ? live.Sum(l => l.Quantity ?? 0m) : null;
        return new ProgramOrderSummary(
            o.Id, o.Number, o.Kind.ToString(), o.IsEmergency, o.Reason, o.Status.ToString(), live.Count,
            live.Count(l => l.Delivery != DeliveryState.Pending), live.Sum(l => l.Value), quantity, o.PreparedBy,
            employees.GetValueOrDefault(o.PreparedBy), o.PreparedAtUtc, o.ApprovedBy,
            o.ApprovedBy is Guid a ? employees.GetValueOrDefault(a) : null, o.ApprovedAtUtc, o.CancelReason, o.CompletedAtUtc);
    }

    public static async Task<Dictionary<Guid, string>> EmployeeNamesAsync(
        IEmployeeDirectory employees, IEnumerable<ProgramOrder> orders, CancellationToken ct)
    {
        Guid[] ids = [.. orders.SelectMany(o => new[] { o.PreparedBy, o.ApprovedBy ?? Guid.Empty }).Where(g => g != Guid.Empty).Distinct()];
        return ids.Length == 0 ? [] : (await employees.GetAsync(ids, ct)).ToDictionary(e => e.Id, e => e.FullNameAr);
    }
}

internal sealed class GetProgramOrdersHandler(FinanceDbContext db, IFundContext fundContext, IEmployeeDirectory employees)
    : IQueryHandler<GetProgramOrdersQuery, IReadOnlyList<ProgramOrderSummary>>
{
    public async Task<Result<IReadOnlyList<ProgramOrderSummary>>> HandleAsync(GetProgramOrdersQuery query, CancellationToken ct)
    {
        Result<SupportProgram> program = await ProgramRules.LoadAsync(db, fundContext, query.ProgramId, ct);
        if (program.IsFailure)
        {
            return program.Error;
        }

        IQueryable<ProgramOrder> q = db.ProgramOrders.ApplyFundScope(fundContext).AsNoTracking().Where(o => o.ProgramId == query.ProgramId);
        if (EnumInput.TryParseDefined(query.Status, out ProgramOrderStatus status))
        {
            q = q.Where(o => o.Status == status);
        }

        List<ProgramOrder> orders = await q.OrderByDescending(o => o.PreparedAtUtc).ThenByDescending(o => o.Id).Take(500).ToListAsync(ct);
        Guid[] ids = [.. orders.Select(o => o.Id)];
        ILookup<Guid, ProgramOrderLine> lines = ids.Length == 0
            ? Array.Empty<ProgramOrderLine>().ToLookup(l => l.OrderId)
            : (await db.ProgramOrderLines.AsNoTracking().Where(l => ids.Contains(l.OrderId)).ToListAsync(ct)).ToLookup(l => l.OrderId);
        Dictionary<Guid, string> names = await ProgramOrderReads.EmployeeNamesAsync(employees, orders, ct);
        return orders.Select(o => ProgramOrderReads.Summary(o, [.. lines[o.Id]], names)).ToList();
    }
}

internal sealed class GetProgramOrdersValidator : AbstractValidator<GetProgramOrdersQuery>
{
    public GetProgramOrdersValidator() =>
        RuleFor(q => q.Status).Must(s => s is null || EnumInput.TryParseDefined(s, out ProgramOrderStatus _)).WithMessage("حالة الأمر غير صحيحة.");
}

/// <summary>SE-3: an order with its lines - families, items, the payout document's number and status, the stock issue,
/// the delivery and the sponsors each line charges. A fixed number of reads whatever the line count.</summary>
internal sealed class GetProgramOrderHandler(
    FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, IEmployeeDirectory employees, IFamilyDirectory families,
    INeedLineDirectory needLines, IProductDirectory products, IWarehouseDirectory warehouses, ISupplierDirectory suppliers,
    IProgramIssueReader issues) : IQueryHandler<GetProgramOrderQuery, ProgramOrderDetail>
{
    public async Task<Result<ProgramOrderDetail>> HandleAsync(GetProgramOrderQuery query, CancellationToken ct)
    {
        ProgramOrder? order = await db.ProgramOrders.ApplyFundScope(fundContext).AsNoTracking()
            .FirstOrDefaultAsync(o => o.Id == query.OrderId && o.ProgramId == query.ProgramId, ct);
        if (order is null)
        {
            return ProgramErrors.OrderNotFound;
        }

        List<ProgramOrderLine> all = await db.ProgramOrderLines.AsNoTracking().Where(l => l.OrderId == order.Id).ToListAsync(ct);
        List<ProgramOrderLine> lines = order.Status == ProgramOrderStatus.Cancelled ? all : [.. all.Where(l => l.IsActive)];
        lines = [.. lines.OrderBy(l => l.DueDate).ThenBy(l => l.Id)];
        Guid[] lineIds = [.. lines.Select(l => l.Id)];
        List<ProgramOrderCharge> charges = lineIds.Length == 0 ? [] : await db.ProgramOrderCharges.AsNoTracking()
            .Where(c => lineIds.Contains(c.LineId) && (c.IsActive || order.Status == ProgramOrderStatus.Cancelled)).ToListAsync(ct);

        Guid[] txIds = [.. lines.Where(l => l.TransactionId is not null).Select(l => l.TransactionId!.Value)];
        Dictionary<Guid, (string Number, string Status)> tx = txIds.Length == 0 ? [] : await db.FinancialTransactions.ApplyFundScope(fundContext)
            .AsNoTracking().Where(t => txIds.Contains(t.Id))
            .ToDictionaryAsync(t => t.Id, t => (t.Number, t.ReversedByTransactionId != null ? "Reversed" : t.Status.ToString()), ct);
        Guid[] groups = [.. lines.Where(l => l.IssueGroupId is not null).Select(l => l.IssueGroupId!.Value).Distinct()];
        Dictionary<Guid, ProgramIssueRef> issueByGroup = groups.Length == 0 ? [] : (await issues.GetAsync(groups, ct))
            .GroupBy(r => r.GroupId).ToDictionary(g => g.Key, g => g.OrderBy(r => r.Status == "Cancelled").First());

        Guid[] familyIds = [.. lines.Select(l => l.FamilyId).Distinct()];
        Guid[] personIds = [.. lines.Where(l => l.BeneficiaryId is not null).Select(l => l.BeneficiaryId!.Value).Distinct()];
        Guid[] needIds = [.. lines.Where(l => l.NeedLineId is not null).Select(l => l.NeedLineId!.Value).Distinct()];
        Guid[] itemIds = [.. lines.Where(l => l.ItemId is not null).Select(l => l.ItemId!.Value).Distinct()];
        Dictionary<Guid, FamilyRef> fam = familyIds.Length == 0 ? [] : (await families.GetAsync(familyIds, ct)).ToDictionary(f => f.Id);
        Dictionary<Guid, string> people = personIds.Length == 0 ? []
            : (await families.GetBeneficiariesByIdAsync(personIds, ct)).ToDictionary(p => p.Id, p => p.FullNameAr);
        Dictionary<Guid, NeedLineRef> needs = needIds.Length == 0 ? []
            : (await needLines.GetAsync(needIds, SponsorMonthAccess.Health(currentUser), ct)).ToDictionary(n => n.Id);
        Dictionary<Guid, string> items = itemIds.Length == 0 ? [] : (await products.GetAsync(itemIds, ct)).ToDictionary(p => p.Id, p => p.NameAr);
        Dictionary<Guid, string> wh = order.Kind != SupportKind.Goods ? []
            : (await warehouses.GetAllAsync("All", ct)).ToDictionary(w => w.Id, w => w.NameAr);
        Dictionary<Guid, string> sponsors = await ProgramReads.SupplierNamesAsync(suppliers, charges.Select(c => c.SponsorSupplierId), ct);
        Dictionary<Guid, string> emp = await ProgramOrderReads.EmployeeNamesAsync(employees, [order], ct);
        ILookup<Guid, ProgramOrderCharge> chargeByLine = charges.ToLookup(c => c.LineId);

        List<ProgramOrderLineDto> rows = [.. lines.Select(l =>
        {
            fam.TryGetValue(l.FamilyId, out FamilyRef? f);
            (string Number, string Status)? t = l.TransactionId is Guid id && tx.TryGetValue(id, out (string, string) found) ? found : null;
            ProgramIssueRef? issue = l.IssueGroupId is Guid g ? issueByGroup.GetValueOrDefault(g) : null;
            return new ProgramOrderLineDto(
                l.Id, l.EnrollmentId, l.FamilyId, f?.Number ?? "—", f?.FullNameAr ?? "—", l.BeneficiaryId,
                l.BeneficiaryId is Guid b ? people.GetValueOrDefault(b) : null, l.SupportEntryId, l.DueDate, l.NeedLineId,
                l.NeedLineId is Guid n ? needs.GetValueOrDefault(n)?.NeedNumber : null, l.Kind.ToString(), l.Amount, l.ItemId,
                l.ItemId is Guid i ? items.GetValueOrDefault(i, "—") : null, l.WarehouseId,
                l.WarehouseId is Guid w ? wh.GetValueOrDefault(w, "—") : null, l.Quantity, l.UnitValue, l.Value, l.Funding.ToString(),
                l.PoolPart, l.DebtAmount, l.TransactionId, t?.Number, t?.Status, issue?.DocumentId, issue?.Number, issue?.Status,
                l.Delivery.ToString(), l.DeliveryNote, l.DeliveredAtUtc, l.ProofFileName,
                [.. chargeByLine[l.Id].Select(c => new OrderChargeDto(
                    c.SponsorSupplierId, sponsors.GetValueOrDefault(c.SponsorSupplierId, "—"), c.Amount, c.DebtAmount))]);
        })];

        return new ProgramOrderDetail(ProgramOrderReads.Summary(order, all, emp), rows);
    }
}

internal sealed class GetOrderLineProofHandler(FinanceDbContext db, IFundContext fundContext, IFileStorage fileStorage)
    : IQueryHandler<GetOrderLineProofQuery, OrderLineProof>
{
    public async Task<Result<OrderLineProof>> HandleAsync(GetOrderLineProofQuery query, CancellationToken ct)
    {
        bool found = await db.ProgramOrders.ApplyFundScope(fundContext).AnyAsync(o => o.Id == query.OrderId && o.ProgramId == query.ProgramId, ct);
        if (!found)
        {
            return ProgramErrors.OrderNotFound;
        }

        ProgramOrderLine? line = await db.ProgramOrderLines.AsNoTracking()
            .FirstOrDefaultAsync(l => l.Id == query.LineId && l.OrderId == query.OrderId, ct);
        if (line?.ProofPath is not string path)
        {
            return ProgramErrors.ProofNotFound;
        }

        string full = fileStorage.ResolveFullPath(path);
        return File.Exists(full)
            ? new OrderLineProof(full, line.ProofFileName ?? "proof", line.ProofContentType ?? "application/octet-stream")
            : ProgramErrors.ProofNotFound;
    }
}

/// <summary>SE-3: the program's money (the late-sponsor rule's figures) - per sponsor: contributed, charged, balance, debt.</summary>
internal sealed class GetProgramFundingHandler(FinanceDbContext db, IFundContext fundContext, ISupplierDirectory suppliers)
    : IQueryHandler<GetProgramFundingQuery, ProgramFundingDto>
{
    public async Task<Result<ProgramFundingDto>> HandleAsync(GetProgramFundingQuery query, CancellationToken ct)
    {
        Result<SupportProgram> loaded = await ProgramRules.LoadAsync(db, fundContext, query.ProgramId, ct);
        if (loaded.IsFailure)
        {
            return loaded.Error;
        }

        SupportProgram program = loaded.Value!;
        ProgramFunding funding = await ProgramFunding.LoadAsync(db, program, null, [], ct);
        var commitments = await db.ProgramSponsors.ApplyFundScope(db, fundContext).AsNoTracking()
            .Where(s => s.ProgramId == program.Id && s.SponsorshipId == null)
            .Select(s => new { s.SponsorSupplierId, s.IsEarmarked, s.Status }).ToListAsync(ct);
        var earmarked = commitments.GroupBy(c => c.SponsorSupplierId)
            .ToDictionary(g => g.Key, g => g.Any(c => c.IsEarmarked && c.Status == CommitmentStatus.Active));
        Guid[] ids = [.. earmarked.Keys.Union(funding.Contributed.Keys).Union(funding.Charged.Keys).Distinct()];
        Dictionary<Guid, string> names = await ProgramReads.SupplierNamesAsync(suppliers, ids, ct);

        List<ProgramSponsorFunding> sponsors = [.. ids.Select(id => new ProgramSponsorFunding(
                id, names.GetValueOrDefault(id, "—"), earmarked.GetValueOrDefault(id), funding.Contributed.GetValueOrDefault(id),
                funding.Charged.GetValueOrDefault(id), funding.Balance(id), funding.Debt.GetValueOrDefault(id)))
            .OrderBy(s => s.SponsorNameAr, StringComparer.Ordinal).ThenBy(s => s.SponsorSupplierId)];
        return new ProgramFundingDto(program.Id, funding.MoneyIn, funding.MoneyOut, funding.Pool, sponsors);
    }
}
