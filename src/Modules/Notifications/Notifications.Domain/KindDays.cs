using SharedKernel;

namespace Notifications.Domain;

/// <summary>The number of days «مدير النظام» set for a kind, for everyone. No row: the default. Audited, like every setting.</summary>
internal sealed class KindDays : IAuditable
{
    public const int Least = 1;
    public const int Most = 365;

    private KindDays()
    {
    }

    public KindDays(int kind, int days)
    {
        Kind = kind;
        Days = days;
    }

    public int Kind { get; private init; }
    public int Days { get; private set; }

    public void Set(int days) => Days = days;
}
