using Kitchen.Domain.Errors;
using SharedKernel;
using Suppliers.Contracts;

namespace Kitchen.Application.Features.Shared;

/// <summary>KS-A2 (P1/P2), KV2 (D2: requests and lines): the sponsor is a Suppliers-module supplier or donor (any type) - checked
/// active when set, and named server-side because kitchen roles don't hold <c>Suppliers.View</c>.</summary>
internal static class Sponsors
{
    /// <summary>PNK D13: active, and its type allowed by the line-sponsor rule.</summary>
    public static async Task<Result> CheckAsync(ISupplierDirectory suppliers, Guid? sponsorId, CancellationToken ct)
    {
        if (sponsorId is not { } id)
        {
            return Result.Success();
        }

        IReadOnlyList<SupplierRef> found = await suppliers.GetAsync([id], ct);
        if (found.Count == 0 || !found[0].IsActive)
        {
            return MealErrors.SponsorNotFound;
        }

        return found[0].Allows(SupplierFeatures.LineSponsor)
            ? Result.Success()
            : MealErrors.SponsorTypeNotAllowed(SupplierFeatures.NameAr(SupplierFeatures.LineSponsor));
    }

    public static async Task<Dictionary<Guid, string>> NamesAsync(ISupplierDirectory suppliers, IEnumerable<Guid?> ids, CancellationToken ct)
    {
        Guid[] distinct = [.. ids.Where(i => i is not null).Select(i => i!.Value).Distinct()];
        return distinct.Length == 0 ? [] : (await suppliers.GetAsync(distinct, ct)).ToDictionary(s => s.Id, s => s.NameAr);
    }

    public static string? Name(Dictionary<Guid, string> names, Guid? id) => id is { } k ? names.GetValueOrDefault(k) : null;
}
