using Finance.Domain.Errors;
using SharedKernel;

namespace Finance.Domain.Programs;

/// <summary>
/// SE-2 (sponsor engine): «بند دعم» - what one enrollment receives and how often. Cash = an amount; Goods = a quantity of one
/// of the program's items. Optionally tied to one of the family's need lines. The due list is computed from the entries over
/// any range (<see cref="SupportSchedule"/>) - nothing is stored per cycle. Active ↔ Paused → Ended; an entry is never deleted
/// (BR-007), ending it sets its end date.
/// </summary>
internal sealed class SupportEntry : Entity, IAuditable
{
    public const int MaxQuantity = 1_000_000;
    public const decimal MaxAmount = 10_000_000m;

    private SupportEntry()
    {
    }

    public Guid ProgramId { get; private set; }
    public Guid EnrollmentId { get; private set; }
    public Guid? NeedLineId { get; private set; }
    public SupportKind Kind { get; private set; }
    public decimal? Amount { get; private set; }
    public Guid? ProgramItemId { get; private set; }
    public decimal? Quantity { get; private set; }
    public DateOnly StartDate { get; private set; }
    public DateOnly? EndDate { get; private set; }
    public SupportFrequency Frequency { get; private set; }
    public SupportEntryStatus Status { get; private set; }
    public string? Notes { get; private set; }

    public static Result<SupportEntry> Create(
        Guid programId, Guid enrollmentId, Guid? needLineId, SupportKind kind, decimal? amount, Guid? programItemId, decimal? quantity,
        DateOnly startDate, DateOnly? endDate, SupportFrequency frequency, string? notes)
    {
        if (programId == Guid.Empty || enrollmentId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (!Enum.IsDefined(kind))
        {
            return DomainErrors.ValueInvalid;
        }

        var entry = new SupportEntry { ProgramId = programId, EnrollmentId = enrollmentId, Kind = kind, Status = SupportEntryStatus.Active };
        Result set = entry.Set(needLineId, amount, programItemId, quantity, startDate, endDate, frequency, notes);
        return set.IsFailure ? set.Error : entry;
    }

    public Result Update(
        Guid? needLineId, decimal? amount, Guid? programItemId, decimal? quantity, DateOnly startDate, DateOnly? endDate,
        SupportFrequency frequency, string? notes)
    {
        if (Status == SupportEntryStatus.Ended)
        {
            return ProgramErrors.EntryInvalidTransition;
        }

        Result set = Set(needLineId, amount, programItemId, quantity, startDate, endDate, frequency, notes);
        if (set.IsSuccess)
        {
            Touch();
        }

        return set;
    }

    public Result Pause()
    {
        if (Status != SupportEntryStatus.Active)
        {
            return ProgramErrors.EntryInvalidTransition;
        }

        Status = SupportEntryStatus.Paused;
        Touch();
        return Result.Success();
    }

    public Result Resume()
    {
        if (Status != SupportEntryStatus.Paused)
        {
            return ProgramErrors.EntryInvalidTransition;
        }

        Status = SupportEntryStatus.Active;
        Touch();
        return Result.Success();
    }

    /// <summary>Ends the entry; its end date becomes the earlier of its own and today (never before its start).</summary>
    public Result End(DateOnly today)
    {
        if (Status == SupportEntryStatus.Ended)
        {
            return ProgramErrors.EntryInvalidTransition;
        }

        DateOnly end = EndDate is DateOnly e && e < today ? e : today;
        EndDate = end < StartDate ? StartDate : end;
        Status = SupportEntryStatus.Ended;
        Touch();
        return Result.Success();
    }

    private Result Set(
        Guid? needLineId, decimal? amount, Guid? programItemId, decimal? quantity, DateOnly startDate, DateOnly? endDate,
        SupportFrequency frequency, string? notes)
    {
        if (!Enum.IsDefined(frequency))
        {
            return DomainErrors.ValueInvalid;
        }

        if (Kind == SupportKind.Cash)
        {
            if (amount is not decimal a || a <= 0 || a > MaxAmount || programItemId is not null || quantity is not null)
            {
                return DomainErrors.ValueOutOfRange;
            }
        }
        else if (programItemId is not Guid item || item == Guid.Empty || quantity is not decimal q || q <= 0 || q > MaxQuantity
            || amount is not null)
        {
            return DomainErrors.ValueOutOfRange;
        }

        if (frequency == SupportFrequency.OneTime && endDate is not null || endDate is DateOnly end && end < startDate)
        {
            return ProgramErrors.DatesInvalid;
        }

        NeedLineId = needLineId;
        Amount = amount is decimal am ? decimal.Round(am, 2) : null;
        ProgramItemId = programItemId;
        Quantity = quantity is decimal qt ? decimal.Round(qt, 3) : null;
        StartDate = startDate;
        EndDate = endDate;
        Frequency = frequency;
        Notes = SupportProgram.Trim(notes, SupportProgram.TextMax);
        return Result.Success();
    }
}

/// <summary>SE-2: the one occurrence rule. Pure - no clock, no I/O. Occurrence k of an entry falls on: OneTime = the start
/// (k = 0 only); Daily = start + k days; Weekly = start + 7k days; Monthly = start.AddMonths(k); Yearly = start.AddYears(k) -
/// always counted from the start, so a 31st stays the 31st in a long month. Nothing after the end date.</summary>
internal static class SupportSchedule
{
    public static IEnumerable<DateOnly> Occurrences(SupportFrequency frequency, DateOnly start, DateOnly? end, DateOnly from, DateOnly to)
    {
        DateOnly last = end is DateOnly e && e < to ? e : to;
        if (last < from || last < start)
        {
            yield break;
        }

        if (frequency == SupportFrequency.OneTime)
        {
            if (start >= from && start <= last)
            {
                yield return start;
            }

            yield break;
        }

        // Jump close to `from` instead of walking from the start.
        int k = frequency switch
        {
            SupportFrequency.Daily => Math.Max(0, from.DayNumber - start.DayNumber),
            SupportFrequency.Weekly => Math.Max(0, (from.DayNumber - start.DayNumber) / 7),
            SupportFrequency.Monthly => Math.Max(0, (from.Year - start.Year) * 12 + from.Month - start.Month - 1),
            _ => Math.Max(0, from.Year - start.Year - 1),
        };

        while (true)
        {
            DateOnly d = At(frequency, start, k);
            if (d > last)
            {
                yield break;
            }

            if (d >= from)
            {
                yield return d;
            }

            k++;
        }
    }

    private static DateOnly At(SupportFrequency frequency, DateOnly start, int k) => frequency switch
    {
        SupportFrequency.Daily => start.AddDays(k),
        SupportFrequency.Weekly => start.AddDays(7 * k),
        SupportFrequency.Monthly => start.AddMonths(k),
        _ => start.AddYears(k),
    };
}
