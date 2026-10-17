using SharedKernel;

namespace Finance.Domain.Sponsorships;

/// <summary>
/// O4 (owner decision): grace days per sponsor. The primary key is the sponsor's <see cref="SupplierId"/> (a bare Guid into
/// <c>sup</c>, no foreign key). A sponsor with no row uses the global default in <c>fin.Settings</c>
/// (<c>Finance.SponsorshipGraceDays</c>, 0 since BS-A9 D1a). There is no default for a new row: the caller sends the
/// value (the web pre-fills it from the GET, which returns the global default with <c>IsDefault</c>). BS-A5 (A6): the
/// overpayment policy is removed.
/// </summary>
internal sealed class SponsorSettings : IAuditable
{
    private SponsorSettings()
    {
    }

    public Guid SupplierId { get; private set; }
    public int GraceDays { get; private set; }
    public Guid ModifiedBy { get; private set; }
    public DateTime ModifiedAtUtc { get; private set; }

    public static SponsorSettings Create(Guid supplierId, int graceDays, Guid modifiedBy, DateTime nowUtc)
    {
        if (supplierId == Guid.Empty)
        {
            throw new ArgumentException("Supplier id is required.", nameof(supplierId));
        }

        SponsorSettings s = new() { SupplierId = supplierId };
        s.Set(graceDays, modifiedBy, nowUtc);
        return s;
    }

    public void Set(int graceDays, Guid modifiedBy, DateTime nowUtc)
    {
        if (graceDays is < 0 or > 365)
        {
            throw new ArgumentOutOfRangeException(nameof(graceDays), "Grace days are between 0 and 365.");
        }

        GraceDays = graceDays;
        ModifiedBy = modifiedBy;
        ModifiedAtUtc = nowUtc;
    }
}
