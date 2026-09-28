using SharedKernel;

namespace Inventory.Domain.Errors;

/// <summary>SE-A1 (E3): the same code as Kitchen's own <c>Season.NoActiveSeason</c> (one resx entry, the
/// K10 <c>Report.ExportNotPermitted</c> precedent) - a kitchen-store receipt or purchase order needs the
/// kitchen's Active season.</summary>
internal static class SeasonErrors
{
    public static readonly Error NoActiveSeason = Error.Conflict(
        "Season.NoActiveSeason", "The kitchen has no active season; create or activate a season first.");
}
