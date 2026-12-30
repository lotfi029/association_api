using BuildingBlocks;
using BuildingBlocks.Documents;
using BuildingBlocks.Exports;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Exports;
using Inventory.Contracts.Lending;
using Inventory.Domain.Errors;
using Inventory.Domain.Lending;
using Inventory.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Lendings;

internal sealed class ExportLendingsValidator : AbstractValidator<ExportLendingsQuery>
{
    public ExportLendingsValidator() => SelectedExportRules.Apply(this);
}

/// <summary>EXP-C: loans of devices on paper and in a sheet: who has what, since when, and what came back. It is the loan's record; what the
/// receiver signs is the pledge (<see cref="GetLendingPledgePdfHandler"/>), which alone carries their national number. The purpose and the
/// family's name are as the loan's own read gives them to this caller.</summary>
internal sealed class ExportLendingsHandler(
    InventoryDbContext db, IQueryHandler<GetLendingQuery, LendingDetail> one, IOrganizationBrandingSource branding, TimeProvider time, ICurrentUser user)
    : IQueryHandler<ExportLendingsQuery, ExportFile>
{
    private static readonly ExportKind Kind = new(
        "إعارات الأجهزة", "إعارة أجهزة",
        ["الرقم", "الأسرة", "الفرد", "المستلم", "المخزن", "سُلِّمت في", "الموعد", "عدد الأجهزة", "لم يَعُد", "الحالة"]);

    public async Task<Result<ExportFile>> HandleAsync(ExportLendingsQuery query, CancellationToken ct = default)
    {
        var export = new SelectedExport(branding, time, user, InventoryPermissions.Reports.Export, ReportErrors.ExportNotPermitted);
        Result<IReadOnlyList<LendingDetail>> read = await export.ReadAsync(query, one, id => new GetLendingQuery(id), ct);
        if (read.IsFailure)
        {
            return Result.Failure<ExportFile>(read.Error);
        }

        Guid[] warehouseIds = [.. read.Value!.Select(l => l.Lending.WarehouseId).Distinct()];
        Dictionary<Guid, string> warehouses = await db.Warehouses.AsNoTracking().Where(w => warehouseIds.Contains(w.Id)).ToDictionaryAsync(w => w.Id, w => w.NameAr, ct);
        return Result.Success(await export.FileAsync(
            query.Format!, Kind, [.. read.Value!.Select(l => Paper(l, warehouses.GetValueOrDefault(l.Lending.WarehouseId, ArabicFormat.Dash)))], ct));
    }

    private static ExportDocument Paper(LendingDetail d, string warehouse)
    {
        LendingSummary l = d.Lending;
        bool draft = l.Status == nameof(LendingStatus.Draft);
        string due = l.PeriodType == nameof(LendingPeriodType.Open) ? "مفتوحة حتى الإرجاع" : ArabicFormat.Date(l.ExpectedReturnDate);
        return new ExportDocument("إعارة أجهزة", l.Number, SelectedExport.Stamp(l.Status),
            [
                SelectedExport.Facts(
                    ("الأسرة", l.FamilyNameAr is null ? ArabicFormat.Dash : $"{l.FamilyNumber} - {l.FamilyNameAr}"), ("الفرد", l.MemberNameAr),
                    ("المستلم", l.ReceiverName), ("هاتف المستلم", l.ReceiverPhone), ("المخزن", warehouse),
                    ("سُلِّمت في", draft ? ArabicFormat.Dash : ArabicFormat.Date(l.LentOn)), ("الموعد", due), ("الغرض", l.Purpose), ("الحالة", l.StatusAr),
                    ("سبب الإلغاء", d.CancelReason)),
                new DocSection(1, "الأجهزة"),
                new DocTable(
                    [
                        new PdfColumn("رقم الجهاز", 2), new PdfColumn("الصنف", 3), new PdfColumn("الرقم التسلسلي", 2), new PdfColumn("الحالة عند التسليم", 2),
                        new PdfColumn("أُعيد في", 1.8f), new PdfColumn("النتيجة", 1.8f),
                    ],
                    [.. d.Items.Select(i => (IReadOnlyList<string>)
                        [
                            i.UnitNumber, i.ProductNameAr, ArabicFormat.Text(i.SerialNumber), i.ConditionOutAr, ArabicFormat.Date(i.ReturnedOn),
                            ArabicFormat.Text(i.OutcomeAr),
                        ])]),
                .. d.Notes is { Length: > 0 } notes ? [new DocSection(2, "ملاحظات"), new DocText(notes)] : Array.Empty<DocBlock>(),
                SelectedExport.Signatures("أمين المخزن", "المستلم"),
            ],
            [
                l.Number, l.FamilyNameAr ?? "", l.MemberNameAr ?? "", l.ReceiverName, warehouse, draft ? "" : SelectedExport.Cell(l.LentOn), due,
                SelectedExport.Cell(l.UnitCount), SelectedExport.Cell(l.OpenUnitCount), l.StatusAr,
            ]);
    }
}
