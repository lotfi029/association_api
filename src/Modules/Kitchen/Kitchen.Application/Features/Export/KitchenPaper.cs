using Beneficiaries.Contracts;
using BuildingBlocks;
using BuildingBlocks.Documents;
using Finance.Contracts;
using Hr.Contracts;
using Inventory.Contracts;
using Kitchen.Contracts;
using Kitchen.Domain.Errors;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Endpoints;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Kitchen.Application.Features.Export;

/// <summary>EXP-K: what the kitchen's papers share. A name is on the paper for who may read it on the screen (the lookup that names it
/// there, web <c>data/reference/reference-store.ts</c>); for anyone else it is left out.</summary>
internal static class KitchenPaper
{
    /// <summary>Under every paper of the kitchen.</summary>
    public const string Footer = "مستند من المطبخ";

    /// <summary>Who may read a warehouse's name (<c>GET /api/kitchen/lookups/warehouses</c>) and an employee's (<c>…/employees</c>).</summary>
    private static readonly string[] MayName =
    [
        InventoryPermissions.Warehouses.View, KitchenPermissions.Production.View, KitchenPermissions.Meals.View, KitchenPermissions.Stock.View,
        KitchenPermissions.Settings.View,
    ];

    /// <summary>Who may read a sponsor's (<c>GET /api/suppliers/lookup</c>).</summary>
    private static readonly string[] MayNameSponsors =
    [
        SuppliersPermissions.Suppliers.View, KitchenPermissions.Store.View, KitchenPermissions.Production.Create, KitchenPermissions.MealDistributions.Create,
        KitchenPermissions.MealDistributions.View, FinancePermissions.Transactions.Create, BeneficiariesPermissions.Sponsorships.View,
    ];

    public static SelectedExport File(IOrganizationBrandingSource branding, TimeProvider time, ICurrentUser user) =>
        new(branding, time, user, KitchenPermissions.Reports.Export, KitchenReportErrors.ExportNotPermitted);

    public static async Task<Dictionary<Guid, string>> WarehousesAsync(IWarehouseDirectory warehouses, ICurrentUser user, CancellationToken ct) =>
        MayName.Any(user.HasPermission) ? (await warehouses.GetAllAsync("All", ct)).ToDictionary(w => w.Id, w => w.NameAr) : [];

    public static async Task<Dictionary<Guid, string>> EmployeesAsync(
        IEmployeeDirectory employees, ICurrentUser user, IEnumerable<Guid?> ids, CancellationToken ct)
    {
        Guid[] wanted = [.. ids.OfType<Guid>().Distinct()];
        return wanted.Length > 0 && MayName.Any(user.HasPermission)
            ? (await employees.GetAsync(wanted, ct)).ToDictionary(e => e.Id, e => e.FullNameAr)
            : [];
    }

    public static async Task<Dictionary<Guid, string>> SponsorsAsync(
        ISupplierDirectory suppliers, ICurrentUser user, IEnumerable<Guid?> ids, CancellationToken ct) =>
        MayNameSponsors.Any(user.HasPermission) ? await Shared.Sponsors.NamesAsync(suppliers, ids, ct) : [];

    /// <summary>A line's own name, or its meal's: for who may open the line.</summary>
    public static async Task<Dictionary<Guid, string>> LinesAsync(KitchenDbContext db, ICurrentUser user, IEnumerable<Guid?> ids, CancellationToken ct)
    {
        Guid[] wanted = [.. ids.OfType<Guid>().Distinct()];
        if (wanted.Length == 0 || !user.HasPermission(KitchenPermissions.Production.View))
        {
            return [];
        }

        return await db.ProductionLines.AsNoTracking().Where(l => wanted.Contains(l.Id))
            .Select(l => new { l.Id, Name = l.NameAr ?? db.Meals.Where(m => m.Id == l.MealId).Select(m => m.NameAr).FirstOrDefault() ?? l.Number })
            .ToDictionaryAsync(l => l.Id, l => l.Name, ct);
    }

    public static string? Name(Dictionary<Guid, string> names, Guid? id) => id is { } known ? names.GetValueOrDefault(known) : null;

    /// <summary>A title and its table, or what to say when it is empty.</summary>
    public static DocBlock[] Section(int number, string title, string empty, PdfColumn[] columns, IEnumerable<IReadOnlyList<string>> rows)
    {
        List<IReadOnlyList<string>> all = [.. rows];
        return [new DocSection(number, title), all.Count == 0 ? new DocText(empty) : new DocTable(columns, all)];
    }
}

/// <summary>The words of the kitchen's papers: twins of web <c>util/enum-labels.ts</c> and of the windows themselves.</summary>
internal static class KitchenWords
{
    private static readonly Dictionary<string, string> Requests = new()
    {
        ["Draft"] = "مسودة",
        ["Submitted"] = "مُرسل",
        ["PartiallyFulfilled"] = "مُلبّى جزئيًا",
        ["Fulfilled"] = "مُلبّى",
        ["Rejected"] = "مرفوض",
        ["Cancelled"] = "ملغى",
        ["Closed"] = "مغلق",
    };

    private static readonly Dictionary<string, string> Orders = new()
    {
        ["Draft"] = "مسودة",
        ["InProgress"] = "قيد التنفيذ",
        ["PartiallyReceived"] = "استُلم جزئيًا",
        ["Received"] = "مستلم",
        ["ClosedShort"] = "أُغلق بالمستلم",
        ["Cancelled"] = "ملغى",
    };

    private static readonly Dictionary<string, string> HandOuts = new()
    {
        ["Draft"] = "مسودة",
        ["Approved"] = "معتمد",
        ["Dispatched"] = "تم الصرف",
        ["Delivered"] = "تم التسليم",
        ["Cancelled"] = "ملغى",
    };

    private static readonly Dictionary<string, string> Payments = new()
    {
        ["Recording"] = "قيد التسجيل",
        ["Draft"] = "مسودة",
        ["PendingApproval"] = "بانتظار الترحيل",
        ["Approved"] = "مدفوع",
        ["Rejected"] = "مرفوض",
        ["Cancelled"] = "ملغي",
        ["Reversed"] = "معكوس",
    };

    public static string Line(string status) => KitchenLabels.Line(status);

    public static string Request(string status) => Requests.GetValueOrDefault(status, status);

    public static string Transfer(string? status) => KitchenReportCsv.Ar(KitchenReportCsv.TransferStatus, status) ?? ArabicFormat.Dash;

    public static string Document(string? status) => KitchenReportCsv.Ar(KitchenReportCsv.DocumentStatus, status) ?? ArabicFormat.Dash;

    public static string Order(string? status) => status is null ? ArabicFormat.Dash : Orders.GetValueOrDefault(status, status);

    public static string HandOut(string status) => HandOuts.GetValueOrDefault(status, status);

    public static string Payment(string status) => Payments.GetValueOrDefault(status, status);

    public static string WriteOff(string reason) => KitchenReportCsv.WriteOffReason.GetValueOrDefault(reason, reason);

    public static string Waste(string reason) => KitchenReportCsv.WasteReason.GetValueOrDefault(reason, reason);

    public static string Mode(string mode) => mode switch
    {
        "Beneficiaries" => "مستفيدون",
        "Bulk" => "عام",
        "Sponsor" => "كفلاء ومتبرعون",
        _ => mode,
    };

    public static string Batch(string status) => status switch
    {
        "Available" => "متاحة",
        "Expired" => "منتهية",
        "Depleted" => "نفدت",
        _ => status,
    };

    public static string CostPart(string part) => part switch
    {
        "Recipe" => "مواد الوصفة",
        "Extras" => "المواد الإضافية",
        "Other" => "تكاليف أخرى",
        _ => "أخرى",
    };

    public static string Supply(string kind) => kind switch
    {
        "Transfer" => "تحويل",
        "Purchase" => "أمر شراء",
        "Return" => "مرتجع",
        _ => "توريد",
    };

    public static string SupplyStatus(string kind, string? status) => kind switch
    {
        "Transfer" => Transfer(status),
        "Return" => Document(status),
        _ => Order(status),
    };

    /// <summary>Where waste came from (web <c>wasteSource</c>): a shortfall is written as <c>Other</c>, the servings of a cancelled hand-out
    /// as <c>Expired</c>, and the expiry job has no employee.</summary>
    public static string WasteSource(string reason, Guid? handOut, Guid? employee) =>
        handOut is not null ? (reason == "Expired" ? "صرف أُلغي بعد انتهاء الصلاحية" : "نقص عند التسليم")
        : employee is null ? "تلقائي: انتهت الصلاحية" : "يدوي";
}
