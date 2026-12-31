using Beneficiaries.Application.Features.Export;
using Beneficiaries.Contracts;
using Beneficiaries.Contracts.Exports;
using Beneficiaries.Contracts.Needs;
using Beneficiaries.Domain.Errors;
using Beneficiaries.Infrastructure.Needs;
using BuildingBlocks;
using BuildingBlocks.Documents;
using BuildingBlocks.Exports;
using BuildingBlocks.Messaging;
using FluentValidation;
using SharedKernel;

namespace Beneficiaries.Application.Features.Needs;

internal sealed class ExportNeedsValidator : AbstractValidator<ExportNeedsQuery>
{
    public ExportNeedsValidator() => SelectedExportRules.Apply(this);
}

/// <summary>EXP-B: the needs chosen in a family's file, or the one that is open. Each is read by its own window's read, so a medical need
/// without Members.Health, and a stock need of who reads money needs only, are not there (404), and an amount the caller may not see is
/// left out. What the window says beside the record (free stock, fund check) is not the document's.</summary>
internal sealed class ExportNeedsHandler(
    IQueryHandler<GetNeedQuery, NeedDetailDto> one, NeedSources sources, IOrganizationBrandingSource branding, TimeProvider time, ICurrentUser user)
    : IQueryHandler<ExportNeedsQuery, ExportFile>
{
    private static readonly ExportKind Kind = new(
        "الاحتياجات", FamilyDossierModel.Confidential,
        [
            "رقم الاحتياج", "رقم المستفيد", "المستفيد", "الفرد", "النوع", "التصنيف", "الصنف", "الكمية", "الوحدة", "المبلغ", "الأولوية", "مطلوب قبل",
            "الحالة", "تاريخ الحالة", "السبب", "المستند", "الوصف", "ملاحظات",
        ]);

    public async Task<Result<ExportFile>> HandleAsync(ExportNeedsQuery query, CancellationToken ct = default)
    {
        var export = new SelectedExport(branding, time, user, BeneficiariesPermissions.Beneficiaries.Export, SponsorErrors.ExportNotPermitted);
        Result<IReadOnlyList<NeedDetailDto>> read = await export.ReadAsync(query, one, id => new GetNeedQuery(id), ct);
        if (read.IsFailure)
        {
            return Result.Failure<ExportFile>(read.Error);
        }

        var warehouses = (await sources.Warehouses.GetAllAsync("All", ct)).ToDictionary(w => w.Id, w => w.NameAr);
        bool money = NeedView.CanSeeMoney(user);
        var accounts = new Dictionary<Guid, string?>();
        var categories = new Dictionary<Guid, string?>();
        foreach (NeedDto n in read.Value!.Select(d => d.Need).Where(_ => money))
        {
            // An account outside the caller's funds has no name here, as in the window.
            if (n.AccountId is Guid account && !accounts.ContainsKey(account))
            {
                accounts[account] = (await sources.Accounts.GetInScopeAsync(account, ct))?.NameAr;
            }

            if (n.ExpenseCategoryId is Guid category && !categories.ContainsKey(category))
            {
                categories[category] = (await sources.ExpenseCategories.GetAsync(category, ct))?.NameAr;
            }
        }

        static string? Name(Dictionary<Guid, string?> names, Guid? id) => id is Guid key ? names.GetValueOrDefault(key) : null;
        return Result.Success(await export.FileAsync(
            query.Format!, Kind,
            [
                .. read.Value!.Select(d => Paper(
                    d, d.Need.WarehouseId is Guid w ? warehouses.GetValueOrDefault(w) : null, Name(accounts, d.Need.AccountId), Name(categories, d.Need.ExpenseCategoryId))),
            ], ct));
    }

    private static ExportDocument Paper(NeedDetailDto d, string? warehouse, string? account, string? category)
    {
        NeedDto n = d.Need;
        bool lending = n.Kind == NeedKindNames.Lending;
        List<(string Type, string Number, string Status)> made = [.. (d.MadeDocuments ?? []).Select(m => (DocType(m.DocType), m.Number, DocStatus(m.Status)))];
        if (made.Count == 0 && n.CompletedByDocNumber is not null)
        {
            made.Add((DocType(n.CompletedByDocType), n.CompletedByDocNumber, ArabicFormat.Dash));
        }

        var blocks = new List<DocBlock>
        {
            SelectedExport.Facts(
                ("المستفيد", $"{n.FamilyNumber} - {n.FamilyNameAr}"), ("الفرد", n.BeneficiaryNameAr ?? "الأسرة كلها"), ("النوع", n.KindAr),
                ("التصنيف", n.CategoryPathAr), ("المبلغ", n.Amount is null ? null : ArabicFormat.Money(n.Amount)), ("الحساب", account), ("بند المصروف", category),
                ("الصنف", n.ItemNameAr), ("الكمية", n.Quantity is null ? null : SelectedExport.Qty(n.Quantity, n.UnitNameAr)), ("المخزن", warehouse),
                ("المستلم", lending ? n.ReceiverName : null), ("هاتف المستلم", lending && n.ReceiverPhone is not null ? ArabicFormat.Ltr(n.ReceiverPhone) : null),
                ("المدة", lending ? Period(n.PeriodType) : null), ("الأولوية", n.PriorityAr), ("مطلوب قبل", n.NeededBy is null ? null : ArabicFormat.Date(n.NeededBy)),
                ("الحالة", n.StatusAr), ("منذ", ArabicFormat.Date(n.StatusDate)), ("السبب", n.StatusReason),
                ("سُجِّل في", ArabicFormat.Instant(n.CreatedAtUtc)), ("من المصروف", n.SourceExpenseLine?.TypeNameAr),
                ("بيانات ناقصة", n.Status == NeedStatusNames.Draft && n.Missing.Count > 0 ? string.Join("، ", n.Missing) : null),
                ("الوصف", n.Description), ("ملاحظات", n.Notes)),
        };
        if (made.Count > 0)
        {
            blocks.Add(new DocSection(1, "المستندات"));
            blocks.Add(new DocTable(
                [new PdfColumn("المستند", 2), new PdfColumn("الرقم", 2), new PdfColumn("الحالة", 2)],
                [.. made.Select(m => (IReadOnlyList<string>)[m.Type, m.Number, m.Status])]));
        }

        if (d.Documents.Count > 0)
        {
            blocks.Add(new DocSection(made.Count > 0 ? 2 : 1, "المرفقات"));
            blocks.Add(new DocTable(
                [new PdfColumn("العنوان", 3), new PdfColumn("النوع", 2), new PdfColumn("التاريخ", 1.5f)],
                [.. d.Documents.Select(x => (IReadOnlyList<string>)[x.Title, x.DocumentTypeAr, ArabicFormat.Date(x.DocumentDate)])]));
        }

        blocks.Add(SelectedExport.Signatures("مسؤول البحث", "المستلم"));
        return new ExportDocument("احتياج", n.Number, SelectedExport.Stamp(n.Status), blocks,
            [
                n.Number, n.FamilyNumber, n.FamilyNameAr, n.BeneficiaryNameAr ?? "", n.KindAr, n.CategoryPathAr, n.ItemNameAr ?? "", SelectedExport.Cell(n.Quantity),
                n.UnitNameAr ?? "", SelectedExport.Cell(n.Amount), n.PriorityAr, SelectedExport.Cell(n.NeededBy), n.StatusAr, SelectedExport.Cell(n.StatusDate),
                n.StatusReason ?? "", string.Join("، ", made.Select(m => m.Number)), n.Description ?? "", n.Notes ?? "",
            ]);
    }

    // Twins of the web's `docTypeAr`, `needDocStatus` and `lendingPeriodType`.
    private static string DocType(string? type) => type switch
    {
        NeedDocTypes.StockIssue => "إذن صرف",
        NeedDocTypes.Lending => "إعارة",
        NeedDocTypes.Expense => "صرف",
        "PurchaseOrder" => "أمر شراء",
        _ => ArabicFormat.Dash,
    };

    private static string DocStatus(string status) => status switch
    {
        "Draft" => "مسودة",
        "Submitted" => "منفَّذ",
        "InTransit" => "في الطريق",
        "Cancelled" => "ملغى",
        "Active" => "لدى الأسرة",
        "PartiallyReturned" => "مُعاد جزئيًا",
        "Returned" => "مُعاد",
        "InProgress" => "قيد التنفيذ",
        "PartiallyReceived" => "استُلم جزئيًا",
        "Received" => "مستلم",
        "ClosedShort" => "مغلق ناقصًا",
        "PendingApproval" => "بانتظار الترحيل",
        "Posted" => "مُرحّل",
        "Approved" => "مُرحّل",
        "Reversed" => "معكوس",
        "Rejected" => "مرفوض",
        _ => ArabicFormat.Dash,
    };

    private static string? Period(string? type) => type switch
    {
        "Fixed" => "لمدة محددة",
        "Open" => "مفتوحة حتى الإرجاع",
        _ => null,
    };
}
