using SharedKernel;

namespace Beneficiaries.Domain;

/// <summary>An identity that passed <see cref="IdentityRules.Resolve"/>: what <see cref="Beneficiary"/> stores.</summary>
internal readonly record struct ResolvedIdentity(IdType IdType, string Number, DateOnly DateOfBirth, Gender Gender);

/// <summary>Which part of an Egyptian national id is wrong - the 400's message names it (ERD rule 3).</summary>
internal enum NationalIdProblem
{
    None = 0,
    Length = 1,
    Century = 2,
    Date = 3,
    Future = 4,
    Governorate = 5,
}

/// <summary>
/// FC A1 (ERD rule 3, decision E1): the one identity rule, used by registration, adding a person and every edit.
/// <list type="bullet">
/// <item><b>IdType 1 (national id):</b> required, normalised (<see cref="EgyptianNationalId.Normalize"/>), 14 digits, the
/// century digit 2 or 3, a real date that isn't in the future, a known governorate. The date of birth and gender are
/// DERIVED from it - whatever the caller sent is ignored.</item>
/// <item><b>IdType 2/3 (passport, refugee card):</b> the number is required (trimmed, 30 max), and the date of birth (not in
/// the future) and the gender are typed and required.</item>
/// </list>
/// </summary>
internal static class IdentityRules
{
    public const int NumberMax = 30;

    public static NationalIdProblem Check(string? normalised, DateOnly today)
    {
        if (normalised is null || normalised.Length != 14)
        {
            return NationalIdProblem.Length;
        }

        if (EgyptianNationalId.TryParse(normalised, today, out _))
        {
            return NationalIdProblem.None;
        }

        if (normalised[0] is not ('2' or '3'))
        {
            return NationalIdProblem.Century;
        }

        int year = (normalised[0] == '2' ? 1900 : 2000) + int.Parse(normalised.AsSpan(1, 2));
        int month = int.Parse(normalised.AsSpan(3, 2));
        int day = int.Parse(normalised.AsSpan(5, 2));
        if (month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(year, month))
        {
            return NationalIdProblem.Date;
        }

        return new DateOnly(year, month, day) > today ? NationalIdProblem.Future : NationalIdProblem.Governorate;
    }

    public static string ProblemAr(NationalIdProblem problem) => problem switch
    {
        NationalIdProblem.Length => "يجب أن يتكون من 14 رقمًا",
        NationalIdProblem.Century => "الرقم الأول (القرن) يجب أن يكون 2 أو 3",
        NationalIdProblem.Date => "تاريخ الميلاد داخل الرقم غير صحيح",
        NationalIdProblem.Future => "تاريخ الميلاد داخل الرقم في المستقبل",
        _ => "كود المحافظة داخل الرقم غير صحيح",
    };

    /// <summary>The identity to store, or the reason it can't be stored (a <see cref="IdentityError"/>).</summary>
    public static (ResolvedIdentity? Identity, IdentityError? Error) Resolve(
        IdType idType, string? number, DateOnly? dateOfBirth, Gender? gender, DateOnly today)
    {
        if (idType == IdType.NationalId)
        {
            string? normalised = EgyptianNationalId.Normalize(number);
            if (normalised is null)
            {
                return (null, new IdentityError(IdentityErrorKind.NumberRequired, NationalIdProblem.None));
            }

            NationalIdProblem problem = Check(normalised, today);
            if (problem != NationalIdProblem.None)
            {
                return (null, new IdentityError(IdentityErrorKind.NationalIdInvalid, problem));
            }

            EgyptianNationalId.TryParse(normalised, today, out NationalIdInfo info);
            return (new ResolvedIdentity(idType, normalised, info.DateOfBirth, info.Gender), null);
        }

        string? typed = string.IsNullOrWhiteSpace(number) ? null : number.Trim();
        if (typed is null)
        {
            return (null, new IdentityError(IdentityErrorKind.NumberRequired, NationalIdProblem.None));
        }

        if (dateOfBirth is null || dateOfBirth > today || gender is null)
        {
            return (null, new IdentityError(IdentityErrorKind.TypedFieldsRequired, NationalIdProblem.None));
        }

        return (new ResolvedIdentity(idType, typed, dateOfBirth.Value, gender.Value), null);
    }

    /// <summary>Whether a STORED identity is complete (rows from before A1 may not be).</summary>
    public static bool IsComplete(IdType idType, string? number, DateOnly? dateOfBirth, Gender? gender, DateOnly today) =>
        idType == IdType.NationalId
            ? number is not null && Check(number, today) == NationalIdProblem.None && dateOfBirth is not null && gender is not null
            : !string.IsNullOrWhiteSpace(number) && dateOfBirth is not null && gender is not null;

    /// <summary>Whole years at <paramref name="today"/>.</summary>
    public static int? AgeYears(DateOnly? dateOfBirth, DateOnly today)
    {
        if (dateOfBirth is not { } dob)
        {
            return null;
        }

        int age = today.Year - dob.Year;
        if (today < dob.AddYears(age))
        {
            age--;
        }

        return age;
    }
}

internal enum IdentityErrorKind
{
    NumberRequired = 1,
    NationalIdInvalid = 2,
    TypedFieldsRequired = 3,
}

internal sealed record IdentityError(IdentityErrorKind Kind, NationalIdProblem Problem);
