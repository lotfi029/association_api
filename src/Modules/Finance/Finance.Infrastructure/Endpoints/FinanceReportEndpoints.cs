using System.Text;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Csv;
using BuildingBlocks.Web.Results;
using Finance.Contracts;
using Finance.Contracts.Parties;
using Finance.Contracts.Reports;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Finance.Infrastructure.Endpoints;

/// <summary>
/// Plan §5 (F8): the reports under <c>/api/finance/reports</c> (<c>Finance.Reports.View</c>) and the dashboard
/// (<c>Finance.Dashboard.View</c>). Every report answers JSON, or CSV with <c>?format=csv</c> - which needs
/// <c>Finance.Reports.Export</c>, checked here before the query runs (403 <c>Report.ExportNotPermitted</c>, the
/// Inventory INV-FIX-5/H6 shape; any other format is 400). CSV cells go through <see cref="CsvFormat"/> (the one
/// formula-injection guard, promoted from Kitchen in F8).
/// </summary>
internal sealed class FinanceReportEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder reports = app.MapGroup("/api/finance/reports").WithTags("Finance.Reports");

        reports.MapGet("/summary", async (
            ICurrentUser user, IQueryHandler<GetSummaryReportQuery, SummaryReport> handler, CancellationToken ct,
            DateOnly from, DateOnly to, Guid? fundId = null, string? format = null) =>
            await Respond(user, format, _ => handler.HandleAsync(new GetSummaryReportQuery(from, to, fundId), ct), FinanceReportCsv.Summary,
                r => $"summary-{r.From:yyyyMMdd}-{r.To:yyyyMMdd}.csv"))
            .RequirePermission(FinancePermissions.Reports.View);

        reports.MapGet("/fund-statement", async (
            ICurrentUser user, IQueryHandler<GetFundStatementQuery, FundStatement> handler, CancellationToken ct,
            Guid fundId, DateOnly from, DateOnly to, string? format = null) =>
            await Respond(user, format, _ => handler.HandleAsync(new GetFundStatementQuery(fundId, from, to), ct), FinanceReportCsv.FundStatement,
                r => $"fund-statement-{r.From:yyyyMMdd}-{r.To:yyyyMMdd}.csv"))
            .RequirePermission(FinancePermissions.Reports.View);

        reports.MapGet("/account-statement", async (
            ICurrentUser user, IQueryHandler<GetAccountStatementQuery, AccountStatement> handler, CancellationToken ct,
            Guid accountId, DateOnly from, DateOnly to, int page = 1, int size = 20, string? sort = null, string? format = null) =>
            await Respond(user, format, export => handler.HandleAsync(new GetAccountStatementQuery(accountId, from, to, page, size, export, sort), ct),
                FinanceReportCsv.AccountStatement, r => $"account-statement-{r.Number}-{r.From:yyyyMMdd}-{r.To:yyyyMMdd}.csv"))
            .RequirePermission(FinancePermissions.Reports.View);

        reports.MapGet("/balances", async (
            ICurrentUser user, IQueryHandler<GetBalancesQuery, BalancesReport> handler, CancellationToken ct,
            DateOnly? asOf = null, Guid? fundId = null, string? format = null) =>
            await Respond(user, format, _ => handler.HandleAsync(new GetBalancesQuery(asOf, fundId), ct), FinanceReportCsv.Balances,
                r => $"balances-{r.AsOf:yyyyMMdd}.csv"))
            .RequirePermission(FinancePermissions.Reports.View);

        reports.MapGet("/cash-movement", async (
            ICurrentUser user, IQueryHandler<GetMovementReportQuery, MovementReport> handler, CancellationToken ct,
            DateOnly from, DateOnly to, Guid? fundId = null, string? format = null) =>
            await Respond(user, format, _ => handler.HandleAsync(new GetMovementReportQuery("Cash", from, to, fundId), ct), FinanceReportCsv.Movement,
                r => $"cash-movement-{r.From:yyyyMMdd}-{r.To:yyyyMMdd}.csv"))
            .RequirePermission(FinancePermissions.Reports.View);

        reports.MapGet("/bank-movement", async (
            ICurrentUser user, IQueryHandler<GetMovementReportQuery, MovementReport> handler, CancellationToken ct,
            DateOnly from, DateOnly to, Guid? fundId = null, string? format = null) =>
            await Respond(user, format, _ => handler.HandleAsync(new GetMovementReportQuery("Bank", from, to, fundId), ct), FinanceReportCsv.Movement,
                r => $"bank-movement-{r.From:yyyyMMdd}-{r.To:yyyyMMdd}.csv"))
            .RequirePermission(FinancePermissions.Reports.View);

        reports.MapGet("/income-expense", async (
            ICurrentUser user, IQueryHandler<GetIncomeExpenseQuery, IncomeExpenseReport> handler, CancellationToken ct,
            DateOnly from, DateOnly to, Guid? fundId = null, Guid? accountId = null, Guid? categoryId = null, string? format = null) =>
            await Respond(user, format, _ => handler.HandleAsync(new GetIncomeExpenseQuery(from, to, fundId, accountId, categoryId), ct),
                FinanceReportCsv.IncomeExpense, r => $"income-expense-{r.From:yyyyMMdd}-{r.To:yyyyMMdd}.csv"))
            .RequirePermission(FinancePermissions.Reports.View);

        reports.MapGet("/kitchen", async (
            ICurrentUser user, IQueryHandler<GetKitchenReportQuery, KitchenReport> handler, CancellationToken ct,
            DateOnly from, DateOnly to, Guid? fundId = null, string? format = null) =>
            await Respond(user, format, _ => handler.HandleAsync(new GetKitchenReportQuery(from, to, fundId), ct), FinanceReportCsv.Kitchen,
                r => $"kitchen-{r.From:yyyyMMdd}-{r.To:yyyyMMdd}.csv"))
            .RequirePermission(FinancePermissions.Reports.View);

        reports.MapGet("/register", async (
            ICurrentUser user, IQueryHandler<GetRegisterQuery, RegisterPage> handler, CancellationToken ct,
            DateOnly? from = null, DateOnly? to = null, string? type = null, string? status = null, Guid? fundId = null, Guid? accountId = null,
            Guid? categoryId = null, int page = 1, int size = 20, string? sort = null, string? format = null, string? source = null) =>
            await Respond(user, format, export => handler.HandleAsync(new GetRegisterQuery(
                    from, to, type, status, fundId, accountId, categoryId, page, size, export, sort, source), ct),
                FinanceReportCsv.Register, _ => "register.csv"))
            .RequirePermission(FinancePermissions.Reports.View);

        // PTY phase 5: the party reports - fund-scoped, JSON or CSV (PartyCsv).
        reports.MapGet("/party-balances", async (
            ICurrentUser user, IQueryHandler<GetPartyBalancesReportQuery, PartyBalancesReport> handler, CancellationToken ct,
            DateOnly? asOf = null, string? type = null, Guid? fundId = null, string? format = null) =>
            await Respond(user, format, _ => handler.HandleAsync(new GetPartyBalancesReportQuery(asOf, type, fundId), ct),
                PartyCsv.Balances, r => $"party-balances-{r.AsOf:yyyyMMdd}.csv"))
            .RequirePermission(FinancePermissions.Reports.View);

        reports.MapGet("/family-received", async (
            ICurrentUser user, IQueryHandler<GetFamilyReceivedReportQuery, FamilyReceivedReport> handler, CancellationToken ct,
            DateOnly? from = null, DateOnly? to = null, Guid? familyId = null, string? format = null) =>
            await Respond(user, format, _ => handler.HandleAsync(new GetFamilyReceivedReportQuery(from, to, familyId), ct),
                PartyCsv.FamilyReceived, r => $"family-received-{r.From:yyyyMMdd}-{r.To:yyyyMMdd}.csv"))
            .RequirePermission(FinancePermissions.Reports.View);

        reports.MapGet("/association-money", async (
            ICurrentUser user, IQueryHandler<GetAssociationMoneyReportQuery, AssociationMoneyReport> handler, CancellationToken ct,
            DateOnly? asOf = null, string? format = null) =>
            await Respond(user, format, _ => handler.HandleAsync(new GetAssociationMoneyReportQuery(asOf), ct),
                PartyCsv.AssociationMoney, r => $"association-money-{r.AsOf:yyyyMMdd}.csv"))
            .RequirePermission(FinancePermissions.Reports.View);

        app.MapGet("/api/finance/dashboard", async (IQueryHandler<GetFinanceDashboardQuery, FinanceDashboard> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetFinanceDashboardQuery(), ct)).Match(Results.Ok, r => r.ToProblem()))
            .WithTags("Finance.Reports")
            .RequirePermission(FinancePermissions.Dashboard.View);
    }

    internal static async Task<IResult> Respond<T>(
        ICurrentUser user, string? format, Func<bool, Task<Result<T>>> run, Func<T, string> csv, Func<T, string> fileName,
        Action<T>? onJson = null)
    {
        bool export = string.Equals(format, "csv", StringComparison.OrdinalIgnoreCase);
        if (!export && format is not null && !string.Equals(format, "json", StringComparison.OrdinalIgnoreCase))
        {
            return Result.Failure(FinanceReportErrors.FormatInvalid).ToProblem();
        }

        if (export && !user.HasPermission(FinancePermissions.Reports.Export))
        {
            return Result.Failure(FinanceReportErrors.ExportNotPermitted).ToProblem();
        }

        Result<T> result = await run(export);
        if (result.IsFailure)
        {
            return result.ToProblem();
        }

        if (export)
        {
            return CsvFormat.File(csv(result.Value!), fileName(result.Value!));
        }

        // RV6 (FIN-F6): a report whose rows page optionally writes X-Total-Count; a CSV export always carries every row.
        onJson?.Invoke(result.Value!);
        return Results.Ok(result.Value);
    }
}

/// <summary>The CSV shape of each report: Arabic headers, one section per block, cells through <see cref="CsvFormat"/>.
/// CSV-1: every enum value goes through <see cref="FinanceEnumLabels"/>; dates, UTC stamps and booleans are formatted by
/// <see cref="CsvFormat"/> (BS-A6: <c>dd/MM/yyyy</c> dates, local <c>dd/MM/yyyy HH:mm</c>, «نعم»/«لا»).</summary>
internal static class FinanceReportCsv
{
    /// <summary>A pocket's money is already in its fund's row, so its own row says that it is a part of it.</summary>
    public static string FundName(string nameAr, Guid? parentFundId) => parentFundId is null ? nameAr : $"منه جيب: {nameAr}";

    public static string Summary(SummaryReport r)
    {
        var sb = new StringBuilder();
        void Row(params object?[] cells) => sb.AppendLine(CsvFormat.Row(cells));
        Row("من", r.From, "إلى", r.To);
        Row("الصندوق", "أول الفترة", "دخل", "مصروف", "الصافي", "تحويلات وقروض وفروق", "آخر الفترة");
        foreach (SummaryFund f in r.Funds)
        {
            Row(FundName(f.FundNameAr, f.ParentFundId), f.Opening, f.Income, f.Expense, f.Net, f.Other, f.Closing);
        }

        Row("الإجمالي", r.Total.Opening, r.Total.Income, r.Total.Expense, r.Total.Net, r.Total.Other, r.Total.Closing);
        Row();
        Row("الحساب", "الاسم", "النوع", "أول الفترة", "آخر الفترة");
        foreach (SummaryAccount a in r.Accounts)
        {
            Row(a.Number, a.NameAr, FinanceEnumLabels.Ar<AccountType>(a.Type), a.Opening, a.Closing);
        }

        Row("إجمالي الخزائن", null, null, r.CashOpening, r.CashClosing);
        Row("إجمالي البنك", null, null, r.BankOpening, r.BankClosing);
        if (r.Loans is SummaryLoans loans)
        {
            Row();
            Row("القرض الحسن", "المبلغ");
            Row("المطلوب في الفترة", loans.Required);
            Row("المحصَّل في الفترة", loans.Collected);
            Row("الفرق", loans.Difference);
        }

        return sb.ToString();
    }

    public static string FundStatement(FundStatement r)
    {
        var sb = new StringBuilder();
        void Row(params object?[] cells) => sb.AppendLine(CsvFormat.Row(cells));
        Row("الصندوق", r.FundNameAr, "من", r.From, "إلى", r.To);
        Row("البند", "المبلغ");
        Row("الرصيد الافتتاحي", r.Opening);
        Row("أرصدة افتتاحية لحسابات جديدة", r.NewAccountOpenings);
        Row("الإيرادات", r.Income);
        Row("المصروفات", r.Expense);
        Row("تحويلات واردة", r.TransfersIn);
        Row("تحويلات صادرة", r.TransfersOut);
        Row("منها بين الصناديق - وارد", r.InterFundIn);
        Row("منها بين الصناديق - صادر", r.InterFundOut);
        Row("تسويات الفروق (زيادة)", r.AdjustmentsIn);
        Row("تسويات الفروق (عجز)", r.AdjustmentsOut);
        Row("عكس وارد", r.ReversalsIn);
        Row("عكس صادر", r.ReversalsOut);
        Row("الرصيد الختامي", r.Closing);
        Row();
        Row("إيرادات حسب البند", "المبلغ");
        foreach (CategoryAmount c in r.IncomeByCategory)
        {
            Row(c.CategoryNameAr, c.Amount);
        }

        Row("مصروفات حسب البند", "المبلغ");
        foreach (CategoryAmount c in r.ExpenseByCategory)
        {
            Row(c.CategoryNameAr, c.Amount);
        }

        Row();
        Accounts(sb, r.Accounts);
        return sb.ToString();
    }

    public static string AccountStatement(AccountStatement r)
    {
        var sb = new StringBuilder();
        void Row(params object?[] cells) => sb.AppendLine(CsvFormat.Row(cells));
        Row("الحساب", r.Number, r.NameAr, "من", r.From, "إلى", r.To, "افتتاحي", r.Opening, "ختامي", r.Closing);
        Row("التاريخ", "النوع", "المستند", "البند", "الطرف", "المرجع", "المبلغ", "الرصيد");
        foreach (AccountStatementRow x in r.Rows)
        {
            Row(x.Date, FinanceEnumLabels.Ar<LedgerEntryType>(x.EntryType), x.Number, x.CategoryNameAr, x.CounterpartyAr, x.Reference, x.Amount, x.Running);
        }

        return sb.ToString();
    }

    public static string Balances(BalancesReport r)
    {
        var sb = new StringBuilder();
        void Row(params object?[] cells) => sb.AppendLine(CsvFormat.Row(cells));
        Row("حتى تاريخ", r.AsOf, "نقدية", r.CashTotal, "بنوك", r.BankTotal, "الإجمالي", r.Total);
        Row("الصندوق", "الحساب", "الاسم", "النوع", "نشط", "الرصيد");
        foreach (FundBalance f in r.Funds)
        {
            foreach (AccountBalance a in f.Accounts)
            {
                Row(FundName(f.FundNameAr, f.ParentFundId), a.Number, a.NameAr, FinanceEnumLabels.Ar<AccountType>(a.Type), a.IsActive, a.Balance);
            }

            Row(FundName(f.FundNameAr, f.ParentFundId), "إجمالي", null, null, null, f.Total);
        }

        return sb.ToString();
    }

    public static string Movement(MovementReport r)
    {
        var sb = new StringBuilder();
        sb.AppendLine(CsvFormat.Row("النوع", FinanceEnumLabels.Ar<AccountType>(r.AccountType), "من", r.From, "إلى", r.To));
        Accounts(sb, r.Accounts);
        sb.AppendLine(CsvFormat.Row("الإجمالي", null, null, r.Opening, r.In, r.Out, r.Closing));
        return sb.ToString();
    }

    public static string IncomeExpense(IncomeExpenseReport r)
    {
        var sb = new StringBuilder();
        void Row(params object?[] cells) => sb.AppendLine(CsvFormat.Row(cells));
        Row("من", r.From, "إلى", r.To, "الإيرادات", r.Income, "المصروفات", r.Expense);
        Row("الشهر", "الاتجاه", "البند", "المبلغ", "المعكوس");
        foreach (IncomeExpenseRow x in r.Rows)
        {
            Row(x.Month, FinanceEnumLabels.Ar<CategoryDirection>(x.Direction), x.CategoryNameAr, x.Amount, x.Reversed);
        }

        return sb.ToString();
    }

    public static string Kitchen(KitchenReport r)
    {
        var sb = new StringBuilder();
        void Row(params object?[] cells) => sb.AppendLine(CsvFormat.Row(cells));
        Row("من", r.From, "إلى", r.To, "تمويل وارد", r.FundingReceived, "المصروفات", r.Expense, "الرصيد", r.Balance);
        Row("مصروفات معكوسة", r.ExpenseReversed, "تمويل معكوس", r.FundingReversed); // RV5 (FIN-F4)
        Row("مسودات آلية مفتوحة", r.OpenAutoDrafts, r.OpenAutoDraftsAmount, "تحتاج مراجعة", r.NeedsReview);
        Row("حسب البند", "المبلغ");
        foreach (CategoryAmount c in r.ExpenseByCategory)
        {
            Row(c.CategoryNameAr, c.Amount);
        }

        return sb.ToString();
    }

    public static string Register(RegisterPage r)
    {
        var sb = new StringBuilder();
        void Row(params object?[] cells) => sb.AppendLine(CsvFormat.Row(cells));
        Row("الرقم", "النوع", "الحالة", "التاريخ", "المبلغ", "الصندوق", "الحساب", "البند", "آلي", "يحتاج مراجعة", "المصدر",
            "أنشأه", "في", "قدّمه", "في", "رحّله", "في", "رفضه", "في", "ألغاه", "في");
        foreach (RegisterRow x in r.Rows)
        {
            Row(x.Number, FinanceEnumLabels.Ar<TransactionType>(x.Type), FinanceEnumLabels.Ar<TransactionStatus>(x.Status), x.Date, x.Amount, x.FundNameAr, x.AccountNameAr, x.CategoryNameAr, x.IsSystemGenerated, x.NeedsReview, FinanceEnumLabels.Ar<TransactionSource>(x.Source),
                x.CreatedByAr, x.CreatedAtUtc, x.SubmittedByAr, x.SubmittedAtUtc, x.ApprovedByAr, x.ApprovedAtUtc, x.RejectedByAr, x.RejectedAtUtc,
                x.CancelledByAr, x.CancelledAtUtc);
        }

        return sb.ToString();
    }

    private static void Accounts(StringBuilder sb, IReadOnlyList<AccountMovement> accounts)
    {
        sb.AppendLine(CsvFormat.Row("الحساب", "الاسم", "النوع", "افتتاحي", "وارد", "صادر", "ختامي"));
        foreach (AccountMovement a in accounts)
        {
            sb.AppendLine(CsvFormat.Row(a.Number, a.NameAr, FinanceEnumLabels.Ar<AccountType>(a.Type), a.Opening, a.In, a.Out, a.Closing));
        }
    }
}
