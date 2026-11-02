using BuildingBlocks.Messaging;

namespace Beneficiaries.Contracts;

/// <summary>FC A4/A5 (plan §6): <c>GET /api/families/{id}/export?format=pdf|docx&amp;template=dossier|form&amp;sections=1,2,…</c>
/// (<c>Inventory.Beneficiaries.Export</c>) and the blank form <c>GET /api/families/export/blank-form?format=</c>
/// (<c>Inventory.Beneficiaries.View</c>, <see cref="FamilyId"/> null). The health parts (dossier section 5, the form's
/// medical table, health cells, sensitive links) only with <c>Members.Health</c>. Every export gets an
/// <c>EXP-YYYY-NNNNNN</c> number, printed on the file and audited; the file is never stored.</summary>
public sealed record ExportFamilyFileCommand(Guid? FamilyId, string? Format, string? Template, string? Sections) : ICommand<ExportedFile>;

public sealed record ExportedFile(byte[] Content, string ContentType, string FileName, string ExportNumber);

/// <summary>The dossier's ten sections (plan §6), in order.</summary>
public static class DossierSections
{
    public const int Count = 10;
}
