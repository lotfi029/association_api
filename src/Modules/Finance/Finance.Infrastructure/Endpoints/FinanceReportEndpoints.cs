using System.Text;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Csv;
using BuildingBlocks.Web.Results;
using Finance.Contracts;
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

        reports.MapGet("/fund-statement", async (
            ICurrentUser user, IQueryHandler<GetFundStatementQuery, FundStatement> handler, CancellationToken ct,
            Guid fundId, DateOnly from, DateOnly to, string? format = null) =>
            await Respond(user, format, _ => handler.HandleAsync(new GetFundStatementQuery(fundId, from, to), ct), FinanceReportCsv.FundStatement,
                r => $"fund-statement-{r.From:yyyyMMdd}-{r.To:yyyyMMdd}.csv"))
            .RequirePermission(FinancePermissions.Reports.View);

        reports.MapGet("/account-statement", async (
            ICurrentUser user, IQueryHandler<GetAccountStatementQuery, AccountStatement> handler, CancellationToken ct,
            Guid accountId, DateOnly from, DateOnly to, int page = 1, int size = 20, string? format = null) =>
            await Respond(user, format, export => handler.HandleAsync(new GetAccountStatementQuery(accountId, from, to, page, size, export), ct),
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
            DateOnly from, DateOnly to, Guid? fundId = null, Guid? accountId = null, Guid? categoryId = null, Guid? kitchenId = null, string? format = null) =>
            await Respond(user, format, _ => handler.HandleAsync(new GetIncomeExpenseQuery(from, to, fundId, accountId, categoryId, kitchenId), ct),
                FinanceReportCsv.IncomeExpense, r => $"income-expense-{r.From:yyyyMMdd}-{r.To:yyyyMMdd}.csv"))
            .RequirePermission(FinancePermissions.Reports.View);

        reports.MapGet("/kitchen", async (
            ICurrentUser user, IQueryHandler<GetKitchenReportQuery, KitchenReport> handler, CancellationToken ct,
            DateOnly from, DateOnly to, Guid? kitchenId = null, Guid? seasonId = null, string? format = null) =>
            await Respond(user, format, _ => handler.HandleAsync(new GetKitchenReportQuery(from, to, kitchenId, seasonId), ct), FinanceReportCsv.Kitchen,
                r => $"kitchen-{r.From:yyyyMMdd}-{r.To:yyyyMMdd}.csv"))
            .RequirePermission(FinancePermissions.Reports.View);

        reports.MapGet("/sponsorships", async (
            ICurrentUser user, IQueryHandler<GetSponsorshipReportQuery, SponsorshipReport> handler, HttpContext http, CancellationToken ct,
            string? groupBy = null, string? status = null, Guid? sponsorId = null, Guid? familyId = null, string? format = null,
            int? page = null, int? pageSize = null) =>
            await Respond(user, format, export => handler.HandleAsync(
                    new GetSponsorshipReportQuery(groupBy, status, sponsorId, familyId, export ? null : page, pageSize), ct),
                FinanceReportCsv.Sponsorships, r => $"sponsorships-{r.GroupBy}.csv", r => ListResults.WriteTotal(r.Rows, http)))
            .RequirePermission(FinancePermissions.Reports.View);

        reports.MapGet("/overdue-aging", async (
            ICurrentUser user, IQueryHandler<GetOverdueAgingQuery, OverdueAgingReport> handler, HttpContext http, CancellationToken ct,
            Guid? sponsorId = null, string? format = null, int? page = null, int? pageSize = null, Guid? fundId = null) =>
            await Respond(user, format, export => handler.HandleAsync(new GetOverdueAgingQuery(sponsorId, export ? null : page, pageSize, fundId), ct),
                FinanceReportCsv.OverdueAging, r => $"overdue-aging-{r.AsOf:yyyyMMdd}.csv", r => ListResults.WriteTotal(r.Rows, http)))
            .RequirePermission(FinancePermissions.Reports.View);

        // BS-A9 (D5): the sponsorship reports R-S1..R-S3 (R-S4 is /overdue-aging above). Fund-scoped; ?fundId out of scope is 404.
        reports.MapGet("/sponsorships/monthly", async (
            ICurrentUser user, IQueryHandler<GetMonthlySponsorshipReportQuery, MonthlySponsorshipReport> handler, CancellationToken ct,
            DateOnly? from = null, DateOnly? to = null, Guid? fundId = null, string? format = null) =>
            await Respond(user, format, _ => handler.HandleAsync(new GetMonthlySponsorshipReportQuery(from, to, fundId), ct),
                FinanceReportCsv.SponsorshipsMonthly, r => $"sponsorships-monthly-{r.Range.From:yyyyMMdd}-{r.Range.To:yyyyMMdd}.csv"))
            .RequirePermission(FinancePermissions.Reports.View);

        reports.MapGet("/sponsorships/sponsors-due", async (
            ICurrentUser user, IQueryHandler<GetSponsorsDueReportQuery, SponsorsDueReport> handler, HttpContext http, CancellationToken ct,
            string? month = null, Guid? fundId = null, bool onlyWithDue = true, string? format = null, int? page = null, int? pageSize = null) =>
            await Respond(user, format, export => handler.HandleAsync(
                    new GetSponsorsDueReportQuery(month, fundId, onlyWithDue, export ? null : page, pageSize), ct),
                FinanceReportCsv.SponsorsDue, r => $"sponsors-due-{r.MonthStart:yyyyMM}.csv", r => ListResults.WriteTotal(r.Rows, http)))
            .RequirePermission(FinancePermissions.Reports.View);

        reports.MapGet("/sponsorships/paid-out", async (
            ICurrentUser user, IQueryHandler<GetSponsorshipPaidOutReportQuery, SponsorshipPaidOutReport> handler, HttpContext http, CancellationToken ct,
            DateOnly? from = null, DateOnly? to = null, Guid? fundId = null, Guid? familyId = null, string? format = null,
            int? page = null, int? pageSize = null) =>
            await Respond(user, format, export => handler.HandleAsync(
                    new GetSponsorshipPaidOutReportQuery(from, to, fundId, familyId, export ? null : page, pageSize), ct),
                FinanceReportCsv.SponsorshipsPaidOut, r => $"sponsorships-paid-out-{r.Range.From:yyyyMMdd}-{r.Range.To:yyyyMMdd}.csv",
                r => ListResults.WriteTotal(r.Rows, http)))
            .RequirePermission(FinancePermissions.Reports.View);

        reports.MapGet("/register", async (
            ICurrentUser user, IQueryHandler<GetRegisterQuery, RegisterPage> handler, CancellationToken ct,
            DateOnly? from = null, DateOnly? to = null, string? type = null, string? status = null, Guid? fundId = null, Guid? accountId = null,
            Guid? categoryId = null, Guid? kitchenId = null, Guid? seasonId = null, int page = 1, int size = 20, string? format = null) =>
            await Respond(user, format, export => handler.HandleAsync(new GetRegisterQuery(
                    from, to, type, status, fundId, accountId, categoryId, kitchenId, seasonId, page, size, export), ct),
                FinanceReportCsv.Register, _ => "register.csv"))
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
        Row("تسويات بالزيادة", r.AdjustmentsIn);
        Row("تسويات بالنقص", r.AdjustmentsOut);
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
                Row(f.FundNameAr, a.Number, a.NameAr, FinanceEnumLabels.Ar<AccountType>(a.Type), a.IsActive, a.Balance);
            }

            Row(f.FundNameAr, "إجمالي", null, null, null, f.Total);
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

        Row("حسب المطبخ", "المبلغ");
        foreach (KitchenAmount k in r.ByKitchen)
        {
            Row(k.NameAr, k.Amount);
        }

        Row("حسب الموسم", "المبلغ");
        foreach (KitchenAmount s in r.BySeason)
        {
            Row(s.NameAr, s.Amount);
        }

        return sb.ToString();
    }

    public static string Sponsorships(SponsorshipReport r)
    {
        var sb = new StringBuilder();
        void Row(params object?[] cells) => sb.AppendLine(CsvFormat.Row(cells));
        // BS-A8 (review L6): grouped by sponsorship, each row also carries its start and end dates and whether it is open-ended.
        bool dated = r.GroupBy == "sponsorship";
        object?[] header = ["الاسم", "عدد الكفالات", "المتوقع", "المستحق حتى اليوم", "المحصّل", "المتبقي", "المتأخر", "أقساط متأخرة", "رصيد دائن", "نسبة التحصيل %"];
        // SPM (S5): the monthly model's two columns are APPENDED - the existing column order is unchanged.
        Row([.. dated ? [.. header, "تاريخ البدء", "تاريخ الانتهاء", "مفتوحة"] : header, "المبلغ الشهري (نظام الشهر)", "كفالات نظام الشهر"]);
        foreach (SponsorshipReportRow x in r.Rows.Append(r.Total))
        {
            object?[] cells = [x.NameAr, x.Sponsorships, x.Expected, x.DueToDate, x.Received, x.Remaining, x.Overdue, x.OverdueCount, x.Credit, x.CollectionRate];
            Row([.. dated ? [.. cells, x.StartDate, x.EndDate, x.IsOpenEnded] : cells, x.MonthlyAmount, x.MonthlySponsorships]);
        }

        return sb.ToString();
    }

    /// <summary>FIX-S1: «سجل قديم» / «شهرية» (FinanceEnumLabels, twin of web <c>sponsorshipModel</c>).</summary>
    private static string? ModelAr(int model) => FinanceEnumLabels.Ar<Domain.Sponsorships.SponsorshipModel>(((Domain.Sponsorships.SponsorshipModel)model).ToString());

    /// <summary>BS-A9 R-S1, with the P5 note as the last line.</summary>
    public static string SponsorshipsMonthly(MonthlySponsorshipReport r)
    {
        var sb = new StringBuilder();
        void Row(params object?[] cells) => sb.AppendLine(CsvFormat.Row(cells));
        Row("من", r.Range.From, "إلى", r.Range.To);
        Row("الشهر", "المطلوب", "المحصّل عن الشهر", "المتبقي", "غير المسدد حتى اليوم", "المصروف للمستفيدين", "المقبوض فعليًا في الشهر");
        foreach (MonthlySponsorshipRow x in r.Rows)
        {
            Row(x.MonthStart, x.Required, x.CollectedForMonth, x.Remaining, x.UnpaidNow, x.PaidOut, x.CashReceived);
        }

        Row("الإجمالي", r.Total.Required, r.Total.CollectedForMonth, r.Total.Remaining, r.Total.UnpaidNow, r.Total.PaidOut, r.Total.CashReceived);
        Row("ملاحظة", r.Note);
        return sb.ToString();
    }

    /// <summary>BS-A9 R-S2.</summary>
    public static string SponsorsDue(SponsorsDueReport r)
    {
        var sb = new StringBuilder();
        void Row(params object?[] cells) => sb.AppendLine(CsvFormat.Row(cells));
        Row("الشهر", r.MonthStart, "إلى", r.MonthEnd);
        Row("الكافل", "الهاتف", "البريد", "عدد الكفالات", "المطلوب هذا الشهر", "المدفوع", "المتبقي", "المتأخر من الشهور السابقة", "إجمالي المستحق",
            "مدفوع مقدمًا", "آخر دفعة", "النظام");
        foreach (Contracts.Sponsorships.SponsorDueRow x in r.Rows)
        {
            Row(x.SponsorNameAr, x.Phone, x.Email, x.Sponsorships, x.RequiredThisMonth, x.PaidThisMonth, x.RemainingThisMonth, x.LateEarlierMonths,
                x.TotalDue, x.Advance, x.LastPaymentDate, ModelAr(x.Model));
        }

        Contracts.Sponsorships.SponsorDueRow t = r.Total;
        Row(t.SponsorNameAr, t.Phone, t.Email, t.Sponsorships, t.RequiredThisMonth, t.PaidThisMonth, t.RemainingThisMonth, t.LateEarlierMonths,
            t.TotalDue, t.Advance, t.LastPaymentDate);

        return sb.ToString();
    }

    /// <summary>BS-A9 R-S3: the rows, then the subtotals per month and per beneficiary, then the total.</summary>
    public static string SponsorshipsPaidOut(SponsorshipPaidOutReport r)
    {
        var sb = new StringBuilder();
        void Row(params object?[] cells) => sb.AppendLine(CsvFormat.Row(cells));
        Row("من", r.Range.From, "إلى", r.Range.To);
        Row("التاريخ", "الرقم", "عكس", "المستفيد", "المبلغ", "التصنيف", "الحساب");
        foreach (SponsorshipPaidOutRow x in r.Rows)
        {
            Row(x.Date, x.Number, x.IsReversal, x.FamilyNameAr, x.Amount, x.CategoryNameAr, x.AccountNameAr);
        }

        Row("حسب الشهر");
        foreach (PaidOutMonthTotal x in r.ByMonth)
        {
            Row(x.MonthStart, x.Amount);
        }

        Row("حسب المستفيد");
        foreach (PaidOutBeneficiaryTotal x in r.ByBeneficiary)
        {
            Row(x.FamilyNameAr, x.Amount);
        }

        Row("الإجمالي", r.Total);
        return sb.ToString();
    }

    public static string OverdueAging(OverdueAgingReport r)
    {
        var sb = new StringBuilder();
        void Row(params object?[] cells) => sb.AppendLine(CsvFormat.Row(cells));
        Row("الكفالة", "الكافل", "المستفيد", "القسط", "تاريخ الاستحقاق", "أيام السماح", "أيام التأخير", "الفئة", "المتبقي", "هاتف الكافل", "النظام");
        foreach (OverdueInstallmentRow x in r.Rows)
        {
            Row(x.SponsorshipNumber, x.SponsorNameAr, x.FamilyNameAr, x.Model == 2 ? null : x.SeqNo, x.DueDate, x.GraceDays, x.DaysOverdue, x.Bucket,
                x.Outstanding, x.SponsorPhone, ModelAr(x.Model));
        }

        foreach (AgingBucket b in r.Buckets)
        {
            Row("الفئة", b.Bucket, b.Count, b.Amount);
        }

        return sb.ToString();
    }

    public static string Register(RegisterPage r)
    {
        var sb = new StringBuilder();
        void Row(params object?[] cells) => sb.AppendLine(CsvFormat.Row(cells));
        Row("الرقم", "النوع", "الحالة", "التاريخ", "المبلغ", "الصندوق", "الحساب", "البند", "آلي", "يحتاج مراجعة",
            "أنشأه", "في", "قدّمه", "في", "اعتمده", "في", "رفضه", "في", "ألغاه", "في");
        foreach (RegisterRow x in r.Rows)
        {
            Row(x.Number, FinanceEnumLabels.Ar<TransactionType>(x.Type), FinanceEnumLabels.Ar<TransactionStatus>(x.Status), x.Date, x.Amount, x.FundNameAr, x.AccountNameAr, x.CategoryNameAr, x.IsSystemGenerated, x.NeedsReview,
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
