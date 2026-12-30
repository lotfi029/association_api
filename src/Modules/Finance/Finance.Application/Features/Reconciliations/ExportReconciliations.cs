using BuildingBlocks;
using BuildingBlocks.Documents;
using BuildingBlocks.Exports;
using BuildingBlocks.Messaging;
using Finance.Contracts;
using Finance.Contracts.Exports;
using Finance.Contracts.Reconciliations;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Infrastructure.Endpoints;
using FluentValidation;
using SharedKernel;

namespace Finance.Application.Features.Reconciliations;

internal sealed class ExportReconciliationsValidator : AbstractValidator<ExportReconciliationsQuery>
{
    public ExportReconciliationsValidator() => SelectedExportRules.Apply(this);
}

/// <summary>EXP-F: cash counts and bank checks. The figures are the ones saved with it, or today's while it is not saved yet, as in its
/// window. A movement of a fund the caller may not see is «حركة من صندوق آخر», with no number.</summary>
internal sealed class ExportReconciliationsHandler(
    IQueryHandler<GetReconciliationQuery, ReconciliationDetail> one,
    IQueryHandler<GetReconciliationCandidatesQuery, IReadOnlyList<ReconciliationCandidate>> movements,
    IOrganizationBrandingSource branding, TimeProvider time, ICurrentUser user)
    : IQueryHandler<ExportReconciliationsQuery, ExportFile>
{
    private const string OtherFund = "حركة من صندوق آخر";

    private static readonly ExportKind Kind = new(
        "الجرد والمطابقة", "جرد ومطابقة",
        ["الرقم", "النوع", "الحساب", "حتى تاريخ", "رصيد السجل", "المعدود / رصيد الكشف", "الفرق", "السبب", "تسوية فرق", "الحالة"]);

    public async Task<Result<ExportFile>> HandleAsync(ExportReconciliationsQuery query, CancellationToken ct = default)
    {
        var export = new SelectedExport(branding, time, user, FinancePermissions.Reports.Export, FinanceReportErrors.ExportNotPermitted);
        Result<IReadOnlyList<ReconciliationDetail>> read = await export.ReadAsync(query, one, id => new GetReconciliationQuery(id), ct);
        if (read.IsFailure)
        {
            return Result.Failure<ExportFile>(read.Error);
        }

        var papers = new List<ExportDocument>();
        foreach (ReconciliationDetail d in read.Value!)
        {
            IReadOnlyList<ReconciliationCandidate> lines = [];
            if (query.Format == "pdf" && d.Kind == nameof(ReconciliationKind.BankStatement))
            {
                Result<IReadOnlyList<ReconciliationCandidate>> found = await movements.HandleAsync(new GetReconciliationCandidatesQuery(d.Id, null, null), ct);
                if (found.IsFailure)
                {
                    return Result.Failure<ExportFile>(found.Error);
                }

                lines = found.Value!;
            }

            papers.Add(Paper(d, lines));
        }

        return Result.Success(await export.FileAsync(query.Format!, Kind, papers, ct));
    }

    private static ExportDocument Paper(ReconciliationDetail d, IReadOnlyList<ReconciliationCandidate> lines)
    {
        bool cash = d.Kind == nameof(ReconciliationKind.CashCount);
        string title = FinanceEnumLabels.Ar<ReconciliationKind>(d.Kind)!;
        string status = FinanceEnumLabels.Ar<ReconciliationStatus>(d.Status)!;
        // Saved once it is submitted. A cancelled draft has none, and no longer means anything against today's books.
        bool live = d.SystemBalance is null && d.Status == nameof(ReconciliationStatus.Draft);
        decimal? system = live ? d.PreviewSystemBalance : d.SystemBalance;
        decimal? difference = live ? d.PreviewDifference : d.Difference;
        decimal? outstandingIn = live ? d.PreviewOutstandingIn : d.SystemBalance is null ? null : d.OutstandingIn;
        decimal? outstandingOut = live ? d.PreviewOutstandingOut : d.SystemBalance is null ? null : d.OutstandingOut;
        decimal? found = cash ? d.CountedBalance : d.StatementBalance;
        // An amount typed as one figure is kept as pounds and piastres: no denominations were counted.
        bool counted = d.CashCount.Any(c => c.Denomination > 1);
        // Nothing was ticked yet, so nothing is said of the statement.
        bool ticked = d.StatementBalance is not null || lines.Any(m => m.Cleared);
        return new ExportDocument(title, d.Number, SelectedExport.Stamp(d.Status),
            [
                SelectedExport.Facts(
                    (cash ? "الخزينة" : "الحساب البنكي", $"{d.AccountNameAr} ({ArabicFormat.Ltr(d.AccountNumber)})"),
                    (cash ? "حتى تاريخ" : "تاريخ الكشف", ArabicFormat.Date(d.AsOfDate)), ("الحالة", status),
                    ("رصيد السجل حتى التاريخ", ArabicFormat.Money(system)), (cash ? "المعدود فعليًا" : "رصيد الكشف", ArabicFormat.Money(found)),
                    ("إيداعات في الطريق", cash ? null : ArabicFormat.Money(outstandingIn)),
                    ("مدفوعات لم تُصرف", cash ? null : ArabicFormat.Money(outstandingOut)),
                    ("الفرق", ArabicFormat.Money(difference)), ("سبب الفرق", d.Reason), ("تسوية فرق", d.AdjustmentNumber is null ? null : ArabicFormat.Ltr(d.AdjustmentNumber)),
                    ("حُفظ في", d.ApprovedAtUtc is null ? null : ArabicFormat.Instant(d.ApprovedAtUtc)), ("سبب الإلغاء", d.CancelReason), ("ملاحظات", d.Notes)),
                .. !counted ? Array.Empty<DocBlock>() :
                [
                    new DocSection(1, "العد بالفئات"),
                    new DocTable(
                        [new PdfColumn("الفئة", 2), new PdfColumn("العدد", 2), new PdfColumn("القيمة", 2)],
                        [.. d.CashCount.Select(c => (IReadOnlyList<string>)
                            [ArabicFormat.Number(c.Denomination), ArabicFormat.Number(c.Count), ArabicFormat.Money(c.Total)])]),
                ],
                .. lines.Count == 0 ? Array.Empty<DocBlock>() :
                [
                    new DocSection(1, "حركات الحساب حتى التاريخ"),
                    new DocTable(
                        [
                            new PdfColumn("التاريخ", 2), new PdfColumn("الحركة", 3), new PdfColumn("المستند", 2.4f), new PdfColumn("المبلغ", 2),
                            new PdfColumn("في الكشف", 1.6f),
                        ],
                        [.. lines.Select(m => (IReadOnlyList<string>)
                            [
                                ArabicFormat.Date(m.Date), m.OtherFund ? OtherFund : FinanceEnumLabels.Ar<LedgerEntryType>(m.EntryType)!,
                                m.TransactionNumber is null ? ArabicFormat.Dash : ArabicFormat.Ltr(m.TransactionNumber), ArabicFormat.Money(m.Amount),
                                !ticked ? ArabicFormat.Dash : m.Cleared ? "ظهرت" : "لم تظهر",
                            ])]),
                ],
                SelectedExport.Signatures(cash ? "أمين الخزينة" : "المحاسب", "المدير المالي"),
            ],
            [
                d.Number, title, d.AccountNameAr, SelectedExport.Cell(d.AsOfDate), SelectedExport.Cell(system), SelectedExport.Cell(found),
                SelectedExport.Cell(difference), d.Reason ?? "", d.AdjustmentNumber ?? "", status,
            ]);
    }
}
