namespace Beneficiaries.Contracts;

/// <summary>
/// Finance lists the money a family received, a sponsorship order's lines included. Which of those lines pay a health need is
/// known only here (the owner of the data). Org-wide by design; ids only.
/// </summary>
public interface ISponsorOrderLineDirectory
{
    /// <summary>The lines among <paramref name="orderLineIds"/> whose sponsorship need is health data: the caller hides them from
    /// a reader without <c>Members.Health</c>.</summary>
    Task<IReadOnlyCollection<Guid>> GetSensitiveAsync(IReadOnlyCollection<Guid> orderLineIds, CancellationToken ct = default);
}
