using System.Text.Json;
using Beneficiaries.Contracts;
using Beneficiaries.Domain;
using Microsoft.EntityFrameworkCore;

namespace Beneficiaries.Infrastructure;

/// <summary>Reads the rows that <c>LendingWarnings</c> writes: the person's id and new status are in the payload.</summary>
internal sealed class MemberDepartureReader(BeneficiariesDbContext db) : IMemberDepartureReader
{
    public async Task<IReadOnlyList<MemberDeparture>> GetWithLendingAsync(DateTime sinceUtc, CancellationToken ct = default)
    {
        var events = await db.FamilyEvents.AsNoTracking()
            .Where(e => e.Kind == FamilyEventKind.MemberDiedWithLending && e.AtUtc >= sinceUtc)
            .OrderBy(e => e.AtUtc).ThenBy(e => e.Id)
            .Select(e => new { e.Payload, e.AtUtc })
            .ToListAsync(ct);

        return [.. events.Select(e =>
        {
            using var payload = JsonDocument.Parse(e.Payload);
            return new MemberDeparture(
                payload.RootElement.GetProperty("memberId").GetGuid(),
                payload.RootElement.GetProperty("to").GetString() == nameof(BeneficiaryStatus.Deceased), e.AtUtc);
        })];
    }
}
