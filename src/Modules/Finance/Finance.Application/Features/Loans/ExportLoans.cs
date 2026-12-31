using BuildingBlocks;
using BuildingBlocks.Documents;
using BuildingBlocks.Exports;
using BuildingBlocks.Messaging;
using Finance.Contracts;
using Finance.Contracts.Exports;
using Finance.Contracts.Loans;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Infrastructure.Endpoints;
using FluentValidation;
using SharedKernel;

namespace Finance.Application.Features.Loans;

internal sealed class ExportLoansValidator : AbstractValidator<ExportLoansQuery>
{
    public ExportLoansValidator() => SelectedExportRules.Apply(this);
}

/// <summary>EXP-F: loans of «القرض الحسن». The paper is the borrower's statement, as the web prints it (<c>loan-sheet.html</c>): change both
/// together. A loan outside the caller's funds is not there (404).</summary>
internal sealed class ExportLoansHandler(
    IQueryHandler<GetLoanQuery, LoanDetail> one, IOrganizationBrandingSource branding, TimeProvider time, ICurrentUser user)
    : IQueryHandler<ExportLoansQuery, ExportFile>
{
    private static readonly ExportKind Kind = new(
        "القروض", "القرض الحسن",
        [
            "رقم القرض", "المستفيد", "الرقم القومي", "الهاتف", "المركز", "القرية", "المشروع", "نوع التمويل", "قيمة التمويل", "صافي المستحق", "عدد الأقساط",
            "القسط", "تاريخ التنفيذ", "المحصل", "المتبقي", "أقساط متأخرة", "الحالة", "حالة القرض",
        ]);

    public async Task<Result<ExportFile>> HandleAsync(ExportLoansQuery query, CancellationToken ct = default)
    {
        var export = new SelectedExport(branding, time, user, FinancePermissions.Reports.Export, FinanceReportErrors.ExportNotPermitted);
        Result<IReadOnlyList<LoanDetail>> read = await export.ReadAsync(query, one, id => new GetLoanQuery(id), ct);
        return read.IsFailure
            ? Result.Failure<ExportFile>(read.Error)
            : Result.Success(await export.FileAsync(query.Format!, Kind, [.. read.Value!.Select(Paper)], ct));
    }

    private static ExportDocument Paper(LoanDetail d)
    {
        LoanListItem l = d.Loan;
        LoanFiguresDto f = l.Figures;
        string status = FinanceEnumLabels.Ar<LoanDisplayStatus>(f.DisplayStatus)!;
        return new ExportDocument("كشف حساب مستفيد", l.Number, SelectedExport.Stamp(l.Status),
            [
                SelectedExport.Facts(
                    ("المستفيد", l.BorrowerName), ("الرقم القومي", ArabicFormat.Ltr(l.NationalId)), ("الهاتف", l.Phone is null ? null : ArabicFormat.Ltr(l.Phone)),
                    ("المركز والقرية", $"{l.CenterNameAr} - {l.VillageNameAr}"), ("اسم المشروع", l.ProjectNameAr), ("نوع التمويل", l.ProductNameAr),
                    ("الحالة", status), ("قيمة التمويل", ArabicFormat.Money(l.Amount)), ("نسبة الخصم", Percent(l.DiscountRate)),
                    ("صافي المستحق", ArabicFormat.Money(l.NetDue)), ("تاريخ التنفيذ", ArabicFormat.Date(l.ExecutionDate)),
                    ("القسط المقرر", ArabicFormat.Money(l.InstallmentAmount)), ("عدد الأقساط", ArabicFormat.Number(l.InstallmentCount)),
                    ("الأقساط المحصلة", ArabicFormat.Number(f.PaidCount)), ("الأقساط المتبقية", ArabicFormat.Number(f.RemainingCount)),
                    ("المبلغ المحصل", ArabicFormat.Money(f.Collected)), ("الرصيد المتبقي", ArabicFormat.Money(f.Remaining)),
                    ("أقساط متأخرة", ArabicFormat.Number(f.Late)), ("المطلوب هذا الشهر", ArabicFormat.Money(f.AmountThisMonth)),
                    ("أول قسط غير مدفوع", ArabicFormat.Date(f.FirstUnpaid)), ("نسبة السداد", Percent(f.PaymentRatio)), ("قرض قائم", d.OpeningLine)),
                new DocSection(1, "سجل الأقساط المدفوعة"),
                d.Payments.Count == 0
                    ? new DocText("لا تحصيل بعد.")
                    : new DocTable(
                        [
                            new PdfColumn("رقم", 1), new PdfColumn("تاريخ التحصيل", 2), new PdfColumn("المدفوع", 2), new PdfColumn("المقرر", 2),
                            new PdfColumn("التحقق", 3),
                        ],
                        [.. d.Payments.Select(p => (IReadOnlyList<string>)
                            [ArabicFormat.Number(p.Index), ArabicFormat.Date(p.Date), ArabicFormat.Money(p.Amount), ArabicFormat.Money(p.Scheduled), Check(p)])]),
                new DocSection(2, "جدول الأقساط الكامل"),
                d.Schedule.Count == 0
                    ? new DocText("لا جدول قبل صرف القرض.")
                    : new DocTable(
                        [
                            new PdfColumn("القسط", 1), new PdfColumn("تاريخ الاستحقاق", 2), new PdfColumn("المبلغ", 2), new PdfColumn("المدفوع", 2),
                            new PdfColumn("الحالة", 3),
                        ],
                        [.. d.Schedule.OrderBy(i => i.SeqNo).Select(i => (IReadOnlyList<string>)
                            [
                                ArabicFormat.Number(i.SeqNo), ArabicFormat.Date(i.DueDate), ArabicFormat.Money(i.Amount), ArabicFormat.Money(i.PaidAmount),
                                FinanceEnumLabels.Code(FinanceEnumLabels.Groups.LoanInstallmentState, i.State)!,
                            ])]),
                SelectedExport.Signatures("توقيع المستفيد", "توقيع المسؤول"),
            ],
            [
                l.Number, l.BorrowerName, l.NationalId, l.Phone ?? "", l.CenterNameAr, l.VillageNameAr, l.ProjectNameAr, l.ProductNameAr,
                SelectedExport.Cell(l.Amount), SelectedExport.Cell(l.NetDue), SelectedExport.Cell(l.InstallmentCount), SelectedExport.Cell(l.InstallmentAmount),
                SelectedExport.Cell(l.ExecutionDate), SelectedExport.Cell(f.Collected), SelectedExport.Cell(f.Remaining), SelectedExport.Cell(f.Late), status,
                FinanceEnumLabels.Ar<LoanStatus>(l.Status)!,
            ]);
    }

    /// <summary>A collection that is not in the loan's figures says so, or the lines would add up to more than «المبلغ المحصل».</summary>
    private static string Check(LoanPaymentItem p) =>
        p.Reversed ? "معكوس"
        : p.DocumentStatus != nameof(TransactionStatus.Approved) ? FinanceEnumLabels.Ar<TransactionStatus>(p.DocumentStatus)!
        : FinanceEnumLabels.Code(FinanceEnumLabels.Groups.LoanPaymentCheck, p.Check)!;

    private static string Percent(decimal fraction) =>
        $"{(fraction * 100).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)}٪";
}
