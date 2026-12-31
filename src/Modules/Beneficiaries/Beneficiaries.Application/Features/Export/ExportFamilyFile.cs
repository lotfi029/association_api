using System.Globalization;
using Beneficiaries.Contracts;
using Beneficiaries.Domain;
using Beneficiaries.Domain.Errors;
using Beneficiaries.Infrastructure;
using BuildingBlocks;
using BuildingBlocks.Documents;
using BuildingBlocks.Messaging;
using Hr.Contracts;
using Inventory.Contracts;
using Inventory.Contracts.Needs;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using SharedKernel;

namespace Beneficiaries.Application.Features.Export;

/// <summary>FC A4/A5 (plan §6): one family export - the dossier or the case-study form (filled, or blank with no family),
/// as PDF or DOCX, both drawn from the same <see cref="DocumentModel"/>. The route already checked
/// <c>Inventory.Beneficiaries.Export</c> (or View for the blank form); health comes from <c>Members.Health</c>. It numbers the
/// export (<c>EXP-YYYY-NNNNNN</c> from <c>ben.export_number_seq</c>), renders, and writes a <see cref="FamilyExport"/> row -
/// the audit row (D-10). Nothing is stored but that row.</summary>
internal sealed class ExportFamilyFileHandler(
    BeneficiariesDbContext db, ICurrentUser currentUser, TimeProvider timeProvider, IEmployeeDirectory employees,
    IEnumerable<IFamilyUsageProbe> probes, IOrganizationBrandingSource brandingSource,
    IProductDirectory products, INeedSupplyReader supply, Finance.Contracts.Needs.INeedExpenseReader expenses) : ICommandHandler<ExportFamilyFileCommand, ExportedFile>
{
    public async Task<Result<ExportedFile>> HandleAsync(ExportFamilyFileCommand command, CancellationToken ct = default)
    {
        string format = (command.Format ?? "pdf").Trim().ToLowerInvariant();
        string template = (command.Template ?? "dossier").Trim().ToLowerInvariant();
        if (format is not ("pdf" or "docx") || template is not ("dossier" or "form") || command.FamilyId is null && template != "form")
        {
            return Result.Failure<ExportedFile>(ExportErrors.InvalidFormat);
        }

        if (!ExportSections.TryParse(command.Sections, out IReadOnlySet<int> sections))
        {
            return Result.Failure<ExportedFile>(ExportErrors.InvalidSections);
        }

        bool health = currentUser.HasHealth();
        DateTime now = timeProvider.GetUtcNow().UtcDateTime;
        DateOnly today = OrganizationCalendar.Today(timeProvider);
        FamilyDossier? dossier = null;
        if (command.FamilyId is Guid familyId)
        {
            var sources = new DossierSources(employees, probes, products, supply, expenses, Needs.NeedView.CanSeeMoney(currentUser));
            dossier = await FamilyDossierReader.ReadAsync(db, sources, familyId, health, today, ct);
            if (dossier is null)
            {
                return Result.Failure<ExportedFile>(FamilyErrors.NotFound);
            }
        }

        (Guid? actor, string issuedBy) = await IssuerAsync(currentUser, employees, ct);
        // FC-FIX-2 (Part B): every read happens before the number is taken - the stamp is printed in the file, so the
        // number must exist before the render, but a failing read never uses up an EXP number.
        CaseStudyFormData? form = template == "form" ? await CaseStudyFormReader.ReadAsync(db, dossier, health, ct) : null;
        string number = await NextNumberAsync(db, today, ct);
        var stamp = new ExportStamp(number, issuedBy, now);
        OrganizationBranding branding = await brandingSource.GetAsync(ct);
        DocumentModel model = form is null
            ? FamilyDossierModel.Build(dossier!, branding, stamp, sections)
            : CaseStudyFormModel.Build(form, stamp);
        byte[] content = format == "pdf" ? PdfDocumentRenderer.Render(model, branding) : DocxDocumentRenderer.Render(model, branding);

        // FC-FIX-1: the audit row records the sections actually printed (section 5 only with Health).
        IReadOnlySet<int> printed = health ? sections : sections.Where(s => s != 5).ToHashSet();
        db.FamilyExports.Add(FamilyExport.Record(
            number, command.FamilyId, template, format, template == "dossier" ? ExportSections.Format(printed) : "form", health, actor, now));
        await db.SaveChangesAsync(ct);
        string name = template == "dossier" ? "ملف-مستفيد" : dossier is null ? "استمارة-بحث-حالة-فارغة" : "استمارة-بحث-حالة";
        string file = dossier is null ? $"{name}.{format}" : $"{name}-{dossier.Family.FamilyNumber}.{format}";
        return new ExportedFile(
            content, format == "pdf" ? "application/pdf" : "application/vnd.openxmlformats-officedocument.wordprocessingml.document", file, number);
    }

    public static async Task<(Guid? Actor, string NameAr)> IssuerAsync(ICurrentUser user, IEmployeeDirectory employees, CancellationToken ct) =>
        Guid.TryParse(user.UserId, out Guid id)
            ? (id, (await employees.GetAsync([id], ct)).FirstOrDefault()?.FullNameAr ?? ArabicFormat.Dash)
            : (null, ArabicFormat.Dash);

    public static async Task<string> NextNumberAsync(BeneficiariesDbContext db, DateOnly today, CancellationToken ct)
    {
        string raw = await DocumentNumbering.NextAsync(db, "export_number_seq", "EXP", 6, ct);
        return $"EXP-{today.Year.ToString(CultureInfo.InvariantCulture)}-{raw[4..]}";
    }
}

/// <summary>The <c>sections=</c> parameter: absent = all ten; otherwise distinct numbers 1..10 separated by commas.</summary>
internal static class ExportSections
{
    public static bool TryParse(string? text, out IReadOnlySet<int> sections)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            sections = Enumerable.Range(1, DossierSections.Count).ToHashSet();
            return true;
        }

        var set = new HashSet<int>();
        foreach (string part in text.Split(',', StringSplitOptions.TrimEntries))
        {
            if (!int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out int n) || n < 1 || n > DossierSections.Count)
            {
                sections = set;
                return false;
            }

            set.Add(n);
        }

        sections = set;
        return set.Count > 0;
    }

    public static string Format(IReadOnlySet<int> sections) => string.Join(",", sections.Order());
}
