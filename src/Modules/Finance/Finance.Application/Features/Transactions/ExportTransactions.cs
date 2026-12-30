using BuildingBlocks;
using BuildingBlocks.Documents;
using BuildingBlocks.Exports;
using BuildingBlocks.Messaging;
using Finance.Contracts;
using Finance.Contracts.Exports;
using Finance.Contracts.Transactions;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Infrastructure.Endpoints;
using FluentValidation;
using SharedKernel;

namespace Finance.Application.Features.Transactions;

internal sealed class ExportTransactionsValidator : AbstractValidator<ExportTransactionsQuery>
{
    public ExportTransactionsValidator() => SelectedExportRules.Apply(this);
}

/// <summary>EXP-F: movements on paper and in a sheet. The paper says what the web's voucher says (<c>transaction-print.ts</c>): change
/// both together. A document outside the caller's funds is not there (404).</summary>
internal sealed class ExportTransactionsHandler(
    IQueryHandler<GetTransactionQuery, TransactionDetail> one, IOrganizationBrandingSource branding, TimeProvider time, ICurrentUser user)
    : IQueryHandler<ExportTransactionsQuery, ExportFile>
{
    private const string Undecided = "لم يُحدَّد";

    private static readonly ExportKind Kind = new(
        "الحركات", "مستند مالي",
        ["الرقم", "النوع", "التاريخ", "المبلغ", "الصندوق", "إلى صندوق", "الحساب", "إلى حساب", "البند", "الطرف", "القرض", "طريقة الدفع", "المرجع", "البيان", "الحالة", "عكس / معكوس بـ"]);

    public async Task<Result<ExportFile>> HandleAsync(ExportTransactionsQuery query, CancellationToken ct = default)
    {
        var export = new SelectedExport(branding, time, user, FinancePermissions.Reports.Export, FinanceReportErrors.ExportNotPermitted);
        Result<IReadOnlyList<TransactionDetail>> read = await export.ReadAsync(query, one, id => new GetTransactionQuery(id), ct);
        return read.IsFailure
            ? Result.Failure<ExportFile>(read.Error)
            : Result.Success(await export.FileAsync(query.Format!, Kind, [.. read.Value!.Select(Paper)], ct));
    }

    private static ExportDocument Paper(TransactionDetail d)
    {
        string title = FinanceEnumLabels.Ar<TransactionType>(d.Type)!;
        string status = FinanceEnumLabels.Ar<TransactionStatus>(d.Status)!;
        string? party = d.Type == nameof(TransactionType.Income)
            ? d.SourceSupplierNameAr ?? d.SourceText
            : d.PayeeSupplierNameAr ?? d.PayeeFamilyNameAr ?? d.PayeeText;
        string? method = FinanceEnumLabels.Ar<PaymentMethod>(d.PaymentMethod);
        string? reversal = d.ReversesNumber ?? d.ReversedByNumber;
        (string, string?)[] money = d.Type switch
        {
            nameof(TransactionType.Transfer) => [("من حساب", Text(d.FromAccountNameAr)), ("إلى حساب", Text(d.ToAccountNameAr))],
            nameof(TransactionType.FundTransfer) => [("الحساب", Text(d.AccountNameAr)), ("إلى صندوق", Text(d.ToFundNameAr))],
            _ =>
            [
                ("الحساب", Text(d.AccountNameAr)), ("البند", Text(d.CategoryNameAr)),
                (d.Type == nameof(TransactionType.Income) ? "استلمنا من" : "صُرف إلى", Text(party)), ("طريقة الدفع", Text(method)),
            ],
        };
        return new ExportDocument(title, d.Number, SelectedExport.Stamp(d.Status),
            [
                SelectedExport.Facts(
                [
                    ("التاريخ", ArabicFormat.Date(d.Date)), ("المبلغ", d.Amount > 0 ? ArabicFormat.Money(d.Amount) : Undecided),
                    (d.Type == nameof(TransactionType.FundTransfer) ? "من صندوق" : "الصندوق", d.FundNameAr),
                    .. (d.Linked ?? []).Where(l => !l.IsWhole).Select(l => (
                        d.Type == nameof(TransactionType.Reversal) ? "منه رجع إلى صندوق آخر" : "منه من صندوق آخر",
                        (string?)$"{Text(l.FundNameAr)}: {ArabicFormat.Money(l.Amount)} بالتحويل {ArabicFormat.Ltr(l.Number)}")),
                    .. money,
                    ("البيان", Text(d.Notes)), ("المرجع", Text(d.Reference)), ("الحالة", status),
                    ("يعكس المستند", d.ReversesNumber), ("معكوس بالمستند", d.ReversedByNumber),
                    ("أنشأه", Text(d.CreatedByNameAr)), ("رُحّل في", ArabicFormat.Instant(d.ApprovedAtUtc)),
                ]),
                SelectedExport.Signatures(d.Type switch
                {
                    nameof(TransactionType.Income) => ["المستلم", "المحاسب"],
                    nameof(TransactionType.Expense) => ["المستلم", "المحاسب", "المدير المالي"],
                    _ => ["المحاسب", "المدير المالي"],
                }),
            ],
            [
                d.Number, title, SelectedExport.Cell(d.Date), d.Amount > 0 ? SelectedExport.Cell(d.Amount) : "", d.FundNameAr, d.ToFundNameAr ?? "",
                d.AccountNameAr ?? d.FromAccountNameAr ?? "", d.ToAccountNameAr ?? "", d.CategoryNameAr ?? "", party ?? "", d.LoanNumber ?? "", method ?? "",
                d.Reference ?? "", d.Notes ?? "", status, reversal ?? "",
            ]);
    }

    private static string Text(string? value) => ArabicFormat.Text(value);
}
