using Kitchen.Domain.Planning;
using Kitchen.Domain.Requests;
using Kitchen.Infrastructure;

namespace Kitchen.Application.Features.Planning;

/// <summary>A generated request and its lines, not yet added to the context.</summary>
internal sealed record ShortageRequest(MaterialRequest Request, IReadOnlyList<MaterialRequestLine> Lines);

/// <summary>KW-A: builds the shortfall <c>MaterialRequest</c> (<c>KMR_</c> numbering,
/// <c>SourcePlanId</c> = the plan, <c>NeededBy</c> = the plan date) for release and re-request.
/// When <c>submit</c> is true the request goes straight to Submitted - the same domain transition
/// <c>SubmitMaterialRequest</c> uses (its no-lines guard holds by construction: a request is only
/// built for a non-empty shortfall). Like <see cref="PlanOrderFactory"/>, it only builds: the caller
/// adds the rows under its own kitchen scope check.</summary>
internal static class ShortageRequestFactory
{
    public static async Task<ShortageRequest> CreateAsync(
        KitchenDbContext db, ProductionPlan plan, IReadOnlyList<(Guid ProductId, decimal Qty)> shortfall, bool submit, CancellationToken ct)
    {
        string number = await DocumentNumbering.NextAsync(db, "kmr_number_seq", "KMR", 6, ct);
        var request = MaterialRequest.Create(number, plan.KitchenId, plan.PlanDate, plan.Id);
        List<MaterialRequestLine> lines = [.. shortfall.Select(s => MaterialRequestLine.Create(request.Id, s.ProductId, s.Qty))];

        if (submit)
        {
            request.Submit();
        }

        return new ShortageRequest(request, lines);
    }
}
