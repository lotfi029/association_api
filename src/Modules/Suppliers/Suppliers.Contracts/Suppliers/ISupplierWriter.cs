namespace Suppliers.Contracts;

/// <summary>
/// MC-A2 (§4.3, C4/C7): the one minimal write another module may make into Suppliers - a walk-in donor accepted
/// on a kitchen donation quote. It commits in the Suppliers module's own transaction - a caller in another module cannot
/// enlist it in its own (see the caller's note).
/// <para>
/// <b>FIX-2 (B9/B10), matching before creating:</b> phones are normalised on both sides in memory
/// (<see cref="EgyptianPhone.Normalize"/>: <c>+20</c> / <c>0020</c> / <c>20</c> → a leading <c>0</c>; stored phones are never
/// rewritten). An <b>active</b> supplier with the same phone is returned (donor types preferred) - <see cref="DonorWriteOutcome.Matched"/>;
/// only an inactive match → <see cref="DonorWriteOutcome.InactiveMatch"/> (nothing created). With <b>no phone</b>, an
/// active supplier with exactly the same Arabic name is returned, else <see cref="DonorWriteOutcome.PhoneRequired"/> (a
/// nameless-phone walk-in would otherwise create a new donor on every accept). Otherwise the donor is created
/// (<see cref="DonorWriteOutcome.Created"/>).
/// </para>
/// </summary>
public interface ISupplierWriter
{
    Task<DonorWriteResult> CreateDonorAsync(string nameAr, string? phone, string supplierType, CancellationToken ct = default);
}

/// <summary><see cref="SupplierId"/> is null only for <see cref="DonorWriteOutcome.PhoneRequired"/>; for
/// <see cref="DonorWriteOutcome.InactiveMatch"/> it names the inactive supplier.</summary>
public sealed record DonorWriteResult(Guid? SupplierId, bool Created, DonorWriteOutcome Outcome = DonorWriteOutcome.Matched);

public enum DonorWriteOutcome
{
    Matched = 1,
    Created = 2,
    InactiveMatch = 3,
    PhoneRequired = 4,
}

/// <summary>FIX-2 (B10): Egyptian phone numbers compared by digits, with the country code folded into the trunk 0 -
/// <c>+201012345678</c>, <c>00201012345678</c>, <c>201012345678</c> and <c>01012345678</c> are the same number. Anything
/// else is compared by its digits as they are. Null when there are no digits.</summary>
public static class EgyptianPhone
{
    public static string? Normalize(string? phone)
    {
        string digits = new([.. (phone ?? string.Empty).Where(char.IsDigit)]);
        if (digits.Length == 0)
        {
            return null;
        }

        if (digits.StartsWith("0020", StringComparison.Ordinal))
        {
            return "0" + digits[4..];
        }

        return digits.StartsWith("20", StringComparison.Ordinal) && digits.Length == 12 ? "0" + digits[2..] : digits;
    }
}
