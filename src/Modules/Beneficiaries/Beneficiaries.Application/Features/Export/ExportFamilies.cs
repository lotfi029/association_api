using Beneficiaries.Contracts;
using Beneficiaries.Contracts.Exports;
using Beneficiaries.Domain;
using Beneficiaries.Domain.Errors;
using Beneficiaries.Infrastructure;
using BuildingBlocks;
using BuildingBlocks.Documents;
using BuildingBlocks.Exports;
using BuildingBlocks.Messaging;
using FluentValidation;
using Hr.Contracts;
using Inventory.Contracts;
using Inventory.Contracts.Needs;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Beneficiaries.Application.Features.Export;

internal sealed class ExportFamiliesValidator : AbstractValidator<ExportFamiliesCommand>
{
    public ExportFamiliesValidator() => SelectedExportRules.Apply(this);
}

/// <summary>EXP-B: the families chosen in the list. PDF: the same whole dossier as <see cref="ExportFamilyFileHandler"/>, each from a new
/// page. Sheet: a row each, what the list and the family's page say. Either way every family takes its own number and audit row. The
/// medical parts only with <c>Members.Health</c>, the money of needs only with <c>Finance.Transactions.View</c>.</summary>
internal sealed class ExportFamiliesHandler(
    BeneficiariesDbContext db, ICurrentUser currentUser, TimeProvider timeProvider, IEmployeeDirectory employees,
    IEnumerable<IFamilyUsageProbe> probes, IOrganizationBrandingSource brandingSource, IProductDirectory products, INeedSupplyReader supply,
    Finance.Contracts.Needs.INeedExpenseReader expenses) : ICommandHandler<ExportFamiliesCommand, ExportFile>
{
    private static readonly ExportKind Kind = new(
        "ملفات المستفيدين", FamilyDossierModel.Confidential,
        [
            "رقم المستفيد", "الاسم", "الحالة", "العائل", "الهاتف", "المحافظة", "المركز / القسم", "القرية / الشياخة", "العنوان", "الأفراد", "الأولوية",
            "تصنيف الخدمة", "إجمالي الدخل", "إجمالي المصروفات", "صافي الدخل", "نصيب الفرد", "احتياجات مفتوحة", "تاريخ التسجيل", "رقم التصدير",
        ]);

    public async Task<Result<ExportFile>> HandleAsync(ExportFamiliesCommand command, CancellationToken ct = default)
    {
        bool sheet = command.Format == "xlsx";
        bool health = currentUser.HasHealth();
        bool money = Needs.NeedView.CanSeeMoney(currentUser);
        DateTime now = timeProvider.GetUtcNow().UtcDateTime;
        DateOnly today = OrganizationCalendar.Today(timeProvider);
        Guid[] ids = [.. command.Ids!.Distinct()];

        // Every read happens before the first number is taken, so a family that is not there uses none up (FC-FIX-2).
        List<FamilyDossier> dossiers = [];
        Dictionary<Guid, FamilySummary> families = [];
        if (sheet)
        {
            List<FamilyReadModel.Row> rows = await FamilyReadModel.Rows(db, db.Families.Where(f => ids.Contains(f.Id)), money).ToListAsync(ct);
            families = (await FamilyReadModel.ToSummariesAsync(db, rows, health, null, ct)).ToDictionary(f => f.Id);
            if (families.Count < ids.Length)
            {
                return Result.Failure<ExportFile>(FamilyErrors.NotFound);
            }
        }
        else
        {
            var sources = new DossierSources(employees, probes, products, supply, expenses, money);
            foreach (Guid id in ids)
            {
                FamilyDossier? dossier = await FamilyDossierReader.ReadAsync(db, sources, id, health, today, ct);
                if (dossier is null)
                {
                    return Result.Failure<ExportFile>(FamilyErrors.NotFound);
                }

                dossiers.Add(dossier);
            }
        }

        (Guid? actor, string issuedBy) = await ExportFamilyFileHandler.IssuerAsync(currentUser, employees, ct);
        OrganizationBranding branding = await brandingSource.GetAsync(ct);
        IReadOnlySet<int> sections = Enumerable.Range(1, DossierSections.Count).ToHashSet();
        string printed = ExportSections.Format(health ? sections : sections.Where(n => n != 5).ToHashSet());
        var numbers = new List<string>();
        foreach (Guid id in ids)
        {
            string number = await ExportFamilyFileHandler.NextNumberAsync(db, today, ct);
            numbers.Add(number);
            db.FamilyExports.Add(FamilyExport.Record(number, id, sheet ? "list" : "dossier", command.Format!, sheet ? "list" : printed, health, actor, now));
        }

        ExportFile file;
        if (sheet)
        {
            var export = new SelectedExport(brandingSource, timeProvider, currentUser, BeneficiariesPermissions.Beneficiaries.Export, SponsorErrors.ExportNotPermitted);
            file = await export.FileAsync(command.Format!, Kind, [.. ids.Select((id, i) => Row(families[id], numbers[i]))], ct);
        }
        else
        {
            byte[] pdf = PdfDocumentRenderer.Render(
                [.. dossiers.Select((d, i) => FamilyDossierModel.Build(d, branding, new ExportStamp(numbers[i], issuedBy, now), sections))], branding);
            string name = dossiers.Count == 1 ? $"ملف-مستفيد-{dossiers[0].Family.FamilyNumber}" : $"{Kind.ManyAr}-{ArabicFormat.Date(today).Replace('/', '-')}";
            file = new ExportFile(pdf, "application/pdf", name + ".pdf");
        }

        await db.SaveChangesAsync(ct);
        return file;
    }

    private static ExportDocument Row(FamilySummary f, string number) => new(FamilyDossierModel.Title, f.FamilyNumber, null, [],
        [
            f.FamilyNumber, f.NameAr, f.StatusAr, f.Head?.FullNameAr ?? "", f.Phone ?? "", f.StandardAddress.GovernorateAr ?? "",
            f.StandardAddress.CenterAr ?? "", f.StandardAddress.VillageAr ?? "", f.StandardAddress.Detail ?? f.Address ?? "",
            SelectedExport.Cell(f.Totals.MembersCount), f.Priority?.NameAr ?? "", string.Join("، ", f.CaseTypes.Select(c => c.NameAr)),
            SelectedExport.Cell(f.Totals.TotalIncome), SelectedExport.Cell(f.Totals.TotalExpenses), SelectedExport.Cell(f.Totals.NetIncome),
            SelectedExport.Cell(f.Totals.IncomePerCapita), SelectedExport.Cell(f.Totals.OpenNeedsCount), SelectedExport.Cell(f.RegisteredOn), number,
        ]);
}
