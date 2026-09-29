using Finance.Domain.Enums;
using SharedKernel;

namespace Finance.Domain.Sponsorships;

/// <summary>
/// O4 (owner decision): grace days and the overpayment policy per sponsor. The primary key is the sponsor's
/// <see cref="SupplierId"/> (a bare Guid into <c>sup</c>, no foreign key). A sponsor with no row uses the global defaults in
/// <c>fin.Settings</c> (<c>Finance.SponsorshipGraceDays</c> 7, <c>Finance.SponsorshipOverpaymentPolicy</c> Reject).
/// </summary>
internal sealed class SponsorSettings : IAuditable
{
    private SponsorSettings()
    {
    }

    public Guid SupplierId { get; private set; }
    public int GraceDays { get; private set; }
    public OverpaymentPolicy OverpaymentPolicy { get; private set; }
    public Guid ModifiedBy { get; private set; }
    public DateTime ModifiedAtUtc { get; private set; }

    public static SponsorSettings Create(Guid supplierId, int graceDays, OverpaymentPolicy policy, Guid modifiedBy, DateTime nowUtc)
    {
        if (supplierId == Guid.Empty)
        {
            throw new ArgumentException("Supplier id is required.", nameof(supplierId));
        }

        SponsorSettings s = new() { SupplierId = supplierId };
        s.Set(graceDays, policy, modifiedBy, nowUtc);
        return s;
    }

    public void Set(int graceDays, OverpaymentPolicy policy, Guid modifiedBy, DateTime nowUtc)
    {
        if (graceDays is < 0 or > 365)
        {
            throw new ArgumentOutOfRangeException(nameof(graceDays), "Grace days are between 0 and 365.");
        }

        GraceDays = graceDays;
        OverpaymentPolicy = policy;
        ModifiedBy = modifiedBy;
        ModifiedAtUtc = nowUtc;
    }
}
