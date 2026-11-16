using Inventory.Domain.Errors;
using SharedKernel;

namespace Inventory.Domain.Items;

/// <summary>An attribute of the template, with the values the caller picked for it (in its sort order).</summary>
internal sealed record VariantAxis(Guid AttributeId, string AttributeNameAr, int SortOrder, IReadOnlyList<VariantValue> Values);

/// <summary>INV3-UA: <c>UomId</c> is set only for a unit attribute's value (U2).</summary>
internal sealed record VariantValue(Guid ValueId, string Value, string Code, int SortOrder, Guid? UomId = null);

/// <summary>One combination: the code, the name and the stable key, and whether a variant with it exists already.</summary>
/// <summary>INV3-UA (U5): <c>UomId</c> is the unit value's unit, or null when the template has no unit attribute.</summary>
internal sealed record VariantCombo(string Code, string NameAr, string VariantKey, IReadOnlyList<VariantValue> Values, bool Exists)
{
    public Guid? UomId => Values.FirstOrDefault(v => v.UomId is not null)?.UomId;
}

/// <summary>
/// INV3 (plan §5), pure. The cartesian product of the picked values, one value per template attribute:
/// code <c>TEMPLATE-V1-V2</c> (attribute order), name «Template – v1 – v2», key = the value ids sorted and joined, so the
/// same combination always has the same key whatever order the caller picked it in. A template attribute with no picked
/// value is <c>Variant.MissingAttribute</c>; combinations whose key exists already are marked, not dropped.
/// </summary>
internal static class VariantGenerator
{
    public static string KeyOf(IEnumerable<Guid> valueIds) =>
        string.Join('|', valueIds.Select(v => v.ToString("N")).Order(StringComparer.Ordinal));

    public static Result<IReadOnlyList<VariantCombo>> Generate(
        string templateCode, string templateNameAr, IReadOnlyList<Guid> templateAttributeIds,
        IReadOnlyList<VariantAxis> axes, IReadOnlySet<string> existingKeys)
    {
        if (templateAttributeIds.Count == 0)
        {
            return ItemErrors.TemplateAttributesRequired;
        }

        var byAttribute = axes.ToDictionary(a => a.AttributeId);
        if (byAttribute.Count != axes.Count
            || templateAttributeIds.Any(a => !byAttribute.TryGetValue(a, out VariantAxis? axis) || axis.Values.Count == 0)
            || axes.Any(a => !templateAttributeIds.Contains(a.AttributeId)))
        {
            return ItemErrors.VariantMissingAttribute;
        }

        List<VariantAxis> ordered = [.. axes.OrderBy(a => a.SortOrder).ThenBy(a => templateAttributeIds.ToList().IndexOf(a.AttributeId))];
        IEnumerable<IReadOnlyList<VariantValue>> product = [[]];
        foreach (VariantAxis axis in ordered)
        {
            List<VariantValue> values = [.. axis.Values.OrderBy(v => v.SortOrder).ThenBy(v => v.Code, StringComparer.Ordinal)];
            product = [.. product.SelectMany(prefix => values.Select(v => (IReadOnlyList<VariantValue>)[.. prefix, v]))];
        }

        List<VariantCombo> combos = [];
        foreach (IReadOnlyList<VariantValue> values in product)
        {
            string key = KeyOf(values.Select(v => v.ValueId));
            string code = string.Join('-', [templateCode.Trim().ToUpperInvariant(), .. values.Select(v => v.Code)]);
            string name = string.Join(" – ", [templateNameAr.Trim(), .. values.Select(v => v.Value)]);
            combos.Add(new VariantCombo(code, name, key, values, existingKeys.Contains(key)));
        }

        return combos;
    }
}
