using System.Collections.Frozen;

namespace SharedKernel;

/// <summary>
/// What <see cref="EgyptianNationalId.TryParse"/> recovers from a well-formed 14-digit id:
/// <c>C YYMMDD GG SSSS C</c>. <see cref="Gender"/> is display-only - it has no backing column and
/// is never persisted; <see cref="GovernorateCode"/> is kept for completeness even though nothing
/// consumes it yet.
/// </summary>
public readonly record struct NationalIdInfo(DateOnly DateOfBirth, Gender Gender, int GovernorateCode);

/// <summary>
/// Structural validation only (FR-EMP-001) - <c>static class</c>, no I/O. Promoted from
/// Hr.Domain to SharedKernel (N0.2) - FR-BEN-005 (Inventory's beneficiary date-of-birth
/// derivation) needs the identical parser Hr already uses, not a second implementation. The
/// deliberate exception to CLAUDE.md's "SharedKernel frozen at ~9 files" rule: one parser, not
/// two copies of the same century/checksum arithmetic drifting apart.
/// <para>
/// <b>The 14th digit (check digit) is never computed or enforced.</b> Egypt has never officially
/// published the checksum algorithm; the weighted mod-11 version circulating online is a
/// reconstruction, and implementations disagree on the weights. Enforcing a guessed algorithm
/// would reject real, valid ids a clerk is certain are right.
/// </para>
/// </summary>
public static class EgyptianNationalId
{
    private const int Length = 14;

    /// <summary>The 27 governorate codes actually issued, plus 88 (born abroad). A real gap
    /// list, not a contiguous range - 05-10, 20 and 30 are never assigned.</summary>
    private static readonly FrozenSet<int> KnownGovernorateCodes = FrozenSet.ToFrozenSet(
    [
        1, 2, 3, 4,
        11, 12, 13, 14, 15, 16, 17, 18, 19,
        21, 22, 23, 24, 25, 26, 27, 28, 29,
        31, 32, 33, 34, 35,
        88,
    ]);

    /// <summary>FAM-A1 (FAM-A0 R2/M5): the one normalisation rule for a typed national id - trimmed, Arabic-Indic
    /// (U+0660-0669) and Persian (U+06F0-06F9) digits mapped to 0-9, every other non-digit removed, and an empty result
    /// becomes null. Family members store this form, so spacing, dashes or Arabic digits never hide a duplicate. The
    /// <c>FamiliesV1</c> migration's SQL applies the identical rule (<c>btrim</c> → <c>translate</c> → strip
    /// <c>[^0-9]</c> → <c>nullif ''</c>), and its proof compares the two on every row. Structural validity is still
    /// <see cref="TryParse"/>'s job: a normalised value may be malformed (a warning, FR-BEN-005).</summary>
    public static string? Normalize(string? value)
    {
        if (value is null)
        {
            return null;
        }

        var digits = new System.Text.StringBuilder(value.Length);
        foreach (char c in value.Trim())
        {
            if (c is >= '0' and <= '9')
            {
                digits.Append(c);
            }
            else if (c is >= '٠' and <= '٩')
            {
                digits.Append((char)('0' + (c - '٠')));
            }
            else if (c is >= '۰' and <= '۹')
            {
                digits.Append((char)('0' + (c - '۰')));
            }
        }

        return digits.Length == 0 ? null : digits.ToString();
    }

    /// <summary><paramref name="today"/> is a parameter, never <c>DateTime.Now</c> (CLAUDE.md:
    /// no clock in domain code) - callers pass <c>DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime)</c>.</summary>
    public static bool TryParse(string? value, DateOnly today, out NationalIdInfo info)
    {
        info = default;

        if (string.IsNullOrWhiteSpace(value) || value.Length != Length)
        {
            return false;
        }

        // Deliberately NOT char.IsDigit - it accepts Arabic-Indic digits (٠-٩) and other Unicode
        // decimal digits, which would silently parse into a different number than what is
        // printed on the card. A pasted Arabic-digit id must fail the format check, not parse wrong.
        for (int i = 0; i < Length; i++)
        {
            if (value[i] is < '0' or > '9')
            {
                return false;
            }
        }

        char centuryDigit = value[0];
        if (centuryDigit is not ('2' or '3'))
        {
            return false;
        }

        int century = centuryDigit == '2' ? 1900 : 2000;
        int yy = (value[1] - '0') * 10 + (value[2] - '0');
        int month = (value[3] - '0') * 10 + (value[4] - '0');
        int day = (value[5] - '0') * 10 + (value[6] - '0');
        int year = century + yy;

        if (month is < 1 or > 12)
        {
            return false;
        }

        if (day < 1 || day > DateTime.DaysInMonth(year, month))
        {
            return false;
        }

        var dateOfBirth = new DateOnly(year, month, day);
        if (dateOfBirth > today)
        {
            return false;
        }

        int governorateCode = (value[7] - '0') * 10 + (value[8] - '0');
        if (!KnownGovernorateCodes.Contains(governorateCode))
        {
            return false;
        }

        int genderDigit = value[12] - '0';
        Gender gender = genderDigit % 2 == 0 ? Gender.Female : Gender.Male;

        info = new NationalIdInfo(dateOfBirth, gender, governorateCode);
        return true;
    }
}
