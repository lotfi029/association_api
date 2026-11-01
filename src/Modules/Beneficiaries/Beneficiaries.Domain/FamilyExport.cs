using SharedKernel;

namespace Beneficiaries.Domain;

/// <summary>FC A4 (plan §6): one export of a family file - its number (<c>EXP-YYYY-NNNNNN</c>, printed on the file), what was
/// exported and by whom. The file itself is never stored. <see cref="IAuditable"/>: its insert is the export's
/// <c>shared.audit_logs</c> row - the audit trail records entity changes only (B18: <c>AuditLog.Record</c> stays internal),
/// so the export is audited by writing this row (RUN-STATE D-10). <see cref="FamilyId"/> is null for the blank form.</summary>
internal sealed class FamilyExport : Entity, IAuditable
{
    private FamilyExport()
    {
    }

    public string ExportNumber { get; private set; } = null!;
    public Guid? FamilyId { get; private set; }
    public string Template { get; private set; } = null!;
    public string Format { get; private set; } = null!;
    public string Sections { get; private set; } = null!;
    public bool IncludeHealth { get; private set; }
    public Guid? ExportedByEmployeeId { get; private set; }
    public DateTime ExportedAtUtc { get; private set; }

    public static FamilyExport Record(
        string exportNumber, Guid? familyId, string template, string format, string sections, bool includeHealth, Guid? by, DateTime atUtc) =>
        new()
        {
            ExportNumber = exportNumber,
            FamilyId = familyId,
            Template = template,
            Format = format,
            Sections = sections,
            IncludeHealth = includeHealth,
            ExportedByEmployeeId = by,
            ExportedAtUtc = atUtc,
        };
}
