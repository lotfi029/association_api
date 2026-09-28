using BuildingBlocks;
using Kitchen.Contracts;
using Kitchen.Contracts.Reports;

namespace Kitchen.Application.Features.Reports;

/// <summary>
/// FIX-2 (D2, rev R13): cost data is management-only (MC plan §6). Every Kitchen read that returns a money or cost field is
/// redacted <b>on read</b> for a caller without <c>Kitchen.Costing.View</c> (money, cost, the R1 4b per-meal block, §5) or
/// without <c>Kitchen.DonationQuotes.View</c> (R1 4c and R2's quotes); a stored snapshot (R2 frozen at close) is never
/// changed - only what this caller sees. The Cook holds neither; the KitchenManager holds both.
/// <para>Redacted reads: R1 (order, plan, CSV), R2 (season, sponsor, letters), production order detail
/// (<c>TotalCost</c>), meal batches (<c>UnitCost</c>), kitchen delivery lines (<c>UnitValue</c>), the K10 production cost
/// report (<c>TotalCost</c>), season sponsors (<c>PledgedAmount</c>). The costing and quote endpoints are already gated
/// on those permissions at the route.</para>
/// </summary>
internal sealed record CostVisibility(bool Money, bool Quotes)
{
    public static CostVisibility For(ICurrentUser user) =>
        new(user.HasPermission(KitchenPermissions.Costing.View), user.HasPermission(KitchenPermissions.DonationQuotes.View));

    /// <summary>The letter paragraph that states the in-kind value (see <c>SeasonReportBuilder.Letter</c>).</summary>
    public const string InKindValueParagraphPrefix = "وقد أسهمت تبرعاتكم العينية بقيمة تقديرية";

    private const string InKindNoValueParagraph = "وقد أسهمت تبرعاتكم العينية في إعداد الوجبات طوال الموسم.";

    public ProductionReport Apply(ProductionReport r)
    {
        ProductionReport result = r;
        if (!Money)
        {
            result = result with
            {
                Ingredients = [.. r.Ingredients.Select(i => i with { Batches = [.. i.Batches.Select(b => b with { UnitValue = null })] })],
                Cost = r.Cost with
                {
                    Lines = [.. r.Cost.Lines.Select(l => l with { ValuedCost = null, EstimatedUnitCost = null, EstimatedValue = null })],
                    ValuedCost = null,
                    EstimatedUnvaluedValue = null,
                    EstimatedFullCost = null,
                    CostPerServingActual = null,
                    CostPerServingFull = null,
                },
                Money = r.Money with
                {
                    Lines = [.. r.Money.Lines.Select(l => l with
                    {
                        EstimatedUnitCost = null, EstimatedValue = null, ActualUnitValue = null, ActualValue = null, Difference = null,
                        Budgeted = null, Variance = null,
                    })],
                    EstimatedTotal = null,
                    ActualTotal = null,
                    Difference = null,
                    MoneyStillNeeded = null,
                },
                PerMeal = null,
                Quote = r.Quote is null ? null : r.Quote with { ActualPerMeal = null, DifferencePerMeal = null, ActualTotal = null, DifferenceTotal = null },
            };
        }

        return Quotes ? result : result with { Quote = null };
    }

    public ProductionPlanReport Apply(ProductionPlanReport p) => Money
        ? p
        : p with
        {
            Orders = [.. p.Orders.Select(o => o with { ValuedCost = null, EstimatedFullCost = null, MoneyEstimated = null, MoneyActual = null, MoneyStillNeeded = null })],
            ValuedCost = null,
            EstimatedFullCost = null,
            MoneyEstimated = null,
            MoneyActual = null,
            MoneyStillNeeded = null,
        };

    public SeasonReport Apply(SeasonReport s) => s with
    {
        Summary = Money
            ? s.Summary
            : s.Summary with
            {
                ReceivedValue = null,
                PurchaseEstimated = null,
                PurchaseActual = null,
                PurchaseVariance = null,
                ActualCost = null,
                EstimatedFullCost = null,
                CostPerServingActual = null,
                CostPerServingFull = null,
            },
        Sponsors = [.. s.Sponsors.Select(Apply)],
    };

    public SeasonSponsorBlock Apply(SeasonSponsorBlock b)
    {
        SeasonSponsorBlock result = b;
        if (!Money)
        {
            result = result with
            {
                Declared = [.. b.Declared.Select(d => d with { PledgedAmount = null })],
                Meals = b.Meals with { ActualCost = null, EstimatedFullCost = null },
                InKind = b.InKind with { Lines = [.. b.InKind.Lines.Select(l => l with { Value = null })], TotalValue = null },
                Purchases = b.Purchases with
                {
                    Lines = [.. b.Purchases.Lines.Select(l => l with { EstimatedValue = null, ActualValue = null, Variance = null })],
                    EstimatedTotal = null,
                    ActualTotal = null,
                    Variance = null,
                },
                PledgedAmount = null,
                Letter = b.Letter is null ? null : b.Letter with
                {
                    ParagraphsAr = [.. b.Letter.ParagraphsAr.Select(p => p.StartsWith(InKindValueParagraphPrefix, StringComparison.Ordinal) ? InKindNoValueParagraph : p)],
                },
                Quotes = b.Quotes is null ? null : [.. b.Quotes.Select(q => q with { ActualTotal = null })],
            };
        }

        return Quotes ? result : result with { Quotes = null };
    }
}
