using System.Text;
using Beneficiaries.Contracts;
using BuildingBlocks.Documents;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Csv;
using Inventory.Contracts.Lending;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Net.Http.Headers;

namespace Beneficiaries.Infrastructure.Endpoints;

/// <summary>
/// LR B1 (plan §7.2): a household's lending on the beneficiary pages, gated <c>Beneficiaries.View</c> (no inventory permission
/// for the rows; unit values never returned - BEN D3). Inventory owns the data; everything is read live through
/// <c>Inventory.Contracts.ILendingDirectory</c>. The household includes the families merged into it (owner review R6).
/// The CSV is gated by <c>Beneficiaries.Export</c> (owner review R11). Lists are bare arrays + <c>X-Total-Count</c>, 0-based paging.
/// </summary>
internal sealed class FamilyLendingEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder g = app.MapGroup("/api/families/{id:guid}/lendings").WithTags("Families.Lending");

        g.MapGet("/summary", async (Guid id, BeneficiariesDbContext db, ILendingDirectory lendings, CancellationToken ct) =>
            await HouseholdAsync(db, id, ct) is { } ids ? Results.Ok(await lendings.GetFamilySummaryAsync(ids, ct)) : NotFound())
            .RequirePermission(BeneficiariesPermissions.Beneficiaries.View);

        g.MapGet("/", async (
            Guid id, BeneficiariesDbContext db, ILendingDirectory lendings, HttpContext http, CancellationToken ct,
            string? state = null, Guid? memberId = null, DateOnly? from = null, DateOnly? to = null, int? page = null, int? pageSize = null) =>
        {
            if (state is not (null or "open" or "closed" or "all") || pageSize is < 1 or > 200 || page is < 0)
            {
                return Results.Problem(statusCode: 400, title: "Validation.General", detail: "state: open أو closed أو all؛ حجم الصفحة من 1 إلى 200.");
            }

            if (await HouseholdAsync(db, id, ct) is not { } ids)
            {
                return NotFound();
            }

            (IReadOnlyList<FamilyLendingItem> items, int total) = await lendings.GetFamilyItemsAsync(ids, memberId, state ?? "all", from, to, page, pageSize, ct);
            http.Response.Headers["X-Total-Count"] = total.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return Results.Ok(items);
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.View);

        g.MapGet("/events", async (
            Guid id, BeneficiariesDbContext db, ILendingDirectory lendings, HttpContext http, CancellationToken ct, int? page = null, int? pageSize = null) =>
        {
            if (pageSize is < 1 or > 200 || page is < 0) // LR-FIX-1: a negative page was a 500
            {
                return Results.Problem(statusCode: 400, title: "Validation.General", detail: "رقم الصفحة غير صالح؛ حجم الصفحة من 1 إلى 200.");
            }

            if (await HouseholdAsync(db, id, ct) is not { } ids)
            {
                return NotFound();
            }

            (IReadOnlyList<FamilyLendingEvent> items, int total) = await lendings.GetFamilyEventsAsync(ids, page, pageSize, ct);
            http.Response.Headers["X-Total-Count"] = total.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return Results.Ok(items);
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.View);

        g.MapGet("/attachments", async (Guid id, BeneficiariesDbContext db, ILendingDirectory lendings, CancellationToken ct) =>
            await HouseholdAsync(db, id, ct) is { } ids ? Results.Ok(await lendings.GetFamilyAttachmentsAsync(ids, ct)) : NotFound())
            .RequirePermission(BeneficiariesPermissions.Beneficiaries.View);

        // LR-FIX-1: «طباعة الإقرار» for a Beneficiaries-only reader - a signed pledge of this household's lending.
        g.MapGet("/attachments/{attachmentId:guid}", async (Guid id, Guid attachmentId, BeneficiariesDbContext db, ILendingDirectory lendings, CancellationToken ct) =>
        {
            if (await HouseholdAsync(db, id, ct) is not { } ids || await lendings.GetPledgeFileAsync(ids, attachmentId, ct) is not { } file)
            {
                return NotFound();
            }

            return Results.File(file.FullPath, file.ContentType, file.FileName);
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.View);

        // The need-line links («إعارة LND_… · منذ … · لدى المستفيد») for the needs tab - one read for the household's lines.
        g.MapGet("/need-links", async (Guid id, BeneficiariesDbContext db, ILendingDirectory lendings, BuildingBlocks.ICurrentUser currentUser, CancellationToken ct) =>
        {
            if (await HouseholdAsync(db, id, ct) is not { } ids)
            {
                return NotFound();
            }

            // RVF (H6): a medical line is hidden from a reader without Members.Health - exactly like /needs (F4).
            bool health = currentUser.HasPermission(BeneficiariesPermissions.Members.Health);
            IQueryable<Guid> sensitive = SensitiveNeeds.LineIds(db);
            List<Guid> lines = await db.NeedLines
                .Where(l => db.Needs.Any(n => n.Id == l.NeedId && ids.Contains(n.FamilyId)) && (health || !sensitive.Contains(l.Id)))
                .Select(l => l.Id).ToListAsync(ct);
            return Results.Ok(await lendings.GetNeedLineLinksAsync(lines, ct));
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.View);

        // The «عهدة» badge on the members table: open units per person.
        g.MapGet("/member-counts", async (Guid id, BeneficiariesDbContext db, ILendingDirectory lendings, CancellationToken ct) =>
        {
            if (await HouseholdAsync(db, id, ct) is null)
            {
                return NotFound();
            }

            List<Guid> members = await db.Beneficiaries.Where(m => m.FamilyId == id).Select(m => m.Id).ToListAsync(ct);
            return Results.Ok(await lendings.GetMemberOpenCountsAsync(members, ct));
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.View);

        g.MapGet("/export.csv", async (Guid id, BeneficiariesDbContext db, ILendingDirectory lendings, CancellationToken ct) =>
        {
            if (await HouseholdAsync(db, id, ct) is not { } ids)
            {
                return NotFound();
            }

            (IReadOnlyList<FamilyLendingItem> items, _) = await lendings.GetFamilyItemsAsync(ids, null, "all", null, null, null, null, ct);
            var csv = new StringBuilder();
            csv.AppendLine(CsvFormat.Row("رقم الإعارة", "رقم الجهاز", "الصنف", "من", "إلى", "المدة بالأيام", "الحالة عند التسليم", "الحالة عند الإرجاع", "النتيجة", "رقم المرتجع"));
            foreach (FamilyLendingItem i in items)
            {
                csv.AppendLine(CsvFormat.Row(
                    i.LendingNumber, i.UnitNumber, i.ProductNameAr, CsvFormat.Date(i.LentOn), i.ActualEndDate is { } end ? CsvFormat.Date(end) : "لدى المستفيد",
                    i.DaysWithFamily, i.ConditionOutAr, i.ConditionInAr ?? "—", i.OutcomeAr ?? "—", i.ReturnNumber ?? "—"));
            }

            return CsvFormat.File(csv.ToString(), $"lendings-{id:N}.csv");
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.Export);

        g.MapGet("/statement", async (
            Guid id, BeneficiariesDbContext db, ILendingDirectory lendings, IOrganizationBrandingSource brandingSource, TimeProvider timeProvider, BuildingBlocks.ICurrentUser currentUser, HttpContext http, CancellationToken ct) =>
        {
            if (await HouseholdAsync(db, id, ct) is not { } ids)
            {
                return NotFound();
            }

            var family = await db.Families.Where(f => f.Id == id).Select(f => new { f.FamilyNumber, f.NameAr }).FirstAsync(ct);
            (IReadOnlyList<FamilyLendingItem> items, _) = await lendings.GetFamilyItemsAsync(ids, null, "all", null, null, null, null, ct);
            FamilyLendingSummary sum = await lendings.GetFamilySummaryAsync(ids, ct);
            string today = CsvFormat.Date(BuildingBlocks.OrganizationCalendar.Today(timeProvider));
            var model = new DocumentModel(
                new PdfPageInfo("كشف عهد المستفيد", family.FamilyNumber, family.FamilyNumber, $"{family.FamilyNumber} · {today}", "عهد مُعارة - ليست تمليكًا",
                    currentUser.DisplayName, timeProvider.GetUtcNow().UtcDateTime),
                [
                    new DocTitle($"كشف عهد المستفيد - {family.NameAr}", []),
                    new DocKeyValues([("رقم المستفيد", family.FamilyNumber), ("تاريخ الطباعة", today), ("لديه الآن", sum.OpenUnits.ToString()),
                        ("متأخرة", sum.OverdueUnits.ToString()), ("إجمالي ما استعاره", sum.TotalUnitsEverLent.ToString()), ("مفقود/تالف", (sum.Lost + sum.ReturnedDamaged).ToString())]),
                    new DocSection(1, "العهد الحالية"),
                    new DocTable(
                        [new PdfColumn("رقم الإعارة", 2), new PdfColumn("الجهاز", 2), new PdfColumn("الصنف", 3), new PdfColumn("منذ", 2), new PdfColumn("المدة", 2), new PdfColumn("التوقيع", 2)],
                        [.. items.Where(i => i.State == "open").Select(i => (IReadOnlyList<string>)[i.LendingNumber, i.UnitNumber, i.ProductNameAr,
                            CsvFormat.Date(i.LentOn), i.PeriodType == "Open" ? "مفتوحة" : $"حتى {(i.ExpectedReturnDate is { } e ? CsvFormat.Date(e) : "—")}", ""])]),
                    new DocSection(2, "السجل"),
                    new DocTable(
                        [new PdfColumn("رقم الإعارة", 2), new PdfColumn("الجهاز", 2), new PdfColumn("الصنف", 3), new PdfColumn("من", 2), new PdfColumn("إلى", 2),
                            new PdfColumn("المدة", 1), new PdfColumn("النتيجة", 2)],
                        [.. items.Where(i => i.State == "closed").Select(i => (IReadOnlyList<string>)[i.LendingNumber, i.UnitNumber, i.ProductNameAr,
                            CsvFormat.Date(i.LentOn), i.ActualEndDate is { } d ? CsvFormat.Date(d) : "—", $"{i.DaysWithFamily} يومًا", i.OutcomeAr ?? "—"])]),
                ]);
            byte[] pdf = PdfDocumentRenderer.Render(model, await brandingSource.GetAsync(ct));
            var disposition = new ContentDispositionHeaderValue("attachment");
            disposition.SetHttpFileName($"كشف-عهد-{family.FamilyNumber}.pdf");
            http.Response.Headers.ContentDisposition = disposition.ToString();
            http.Response.Headers.CacheControl = "no-store";
            return Results.File(pdf, "application/pdf");
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.View);

        // Plan §7.2 «/api/beneficiaries/{memberId}/lendings» - here under the person's canonical route (FC F3: people are
        // /api/families/{familyId}/beneficiaries/{id}); DEVIATION recorded.
        app.MapGet("/api/families/{id:guid}/beneficiaries/{memberId:guid}/lendings", async (
            Guid id, Guid memberId, BeneficiariesDbContext db, ILendingDirectory lendings, HttpContext http, CancellationToken ct, string? state = null) =>
        {
            if (await HouseholdAsync(db, id, ct) is not { } ids || !await db.Beneficiaries.AnyAsync(m => m.Id == memberId && m.FamilyId == id, ct))
            {
                return NotFound();
            }

            (IReadOnlyList<FamilyLendingItem> items, int total) = await lendings.GetFamilyItemsAsync(ids, memberId, state ?? "all", null, null, null, null, ct);
            http.Response.Headers["X-Total-Count"] = total.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return Results.Ok(items);
        }).WithTags("Families.Lending").RequirePermission(BeneficiariesPermissions.Beneficiaries.View);
    }

    private static IResult NotFound() => Results.Problem(statusCode: 404, title: "Beneficiary.NotFound", detail: "المستفيد غير موجود.");

    /// <summary>The household and every family merged into it (R6: their closed lendings stay on them), or null when it doesn't exist.</summary>
    private static async Task<IReadOnlyList<Guid>?> HouseholdAsync(BeneficiariesDbContext db, Guid id, CancellationToken ct)
    {
        if (!await db.Families.AnyAsync(f => f.Id == id, ct))
        {
            return null;
        }

        List<Guid> ids = [id];
        List<Guid> frontier = [id];
        for (int depth = 0; depth < 10 && frontier.Count > 0; depth++)
        {
            List<Guid> current = frontier;
            frontier = await db.Families.Where(f => f.MergedIntoId != null && current.Contains(f.MergedIntoId.Value)).Select(f => f.Id).ToListAsync(ct);
            ids.AddRange(frontier.Where(f => !ids.Contains(f)));
        }

        return ids;
    }
}
