namespace Kitchen.Contracts;

/// <summary>RD2 (redesign v2, P5): which suppliers sponsor something in the kitchen - a meal's default sponsor, a production
/// order's sponsor or a season sponsor (active rows). The sponsors list's «رعاية المطبخ» facet. Ids only, org-wide;
/// implemented <c>internal</c> in <c>Kitchen.Infrastructure</c>, <c>AsNoTracking</c>.</summary>
public interface IKitchenSponsorReader
{
    Task<IReadOnlyList<Guid>> SponsoredSupplierIdsAsync(CancellationToken ct = default);
}
