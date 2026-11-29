using SharedKernel;

namespace Finance.Domain.Errors;

/// <summary>SE-1 (sponsor engine): programs, sponsor commitments and enrollments. Every code has an entry in both resx files.</summary>
internal static class ProgramErrors
{
    public static readonly Error NotFound = Error.NotFound("Program.NotFound", "The program was not found.");
    public static readonly Error InvalidTransition = Error.Conflict(
        "Program.InvalidTransition", "The program is not in a status that allows this action.");
    public static readonly Error Closed = Error.Conflict("Program.Closed", "The program is closed.");
    public static readonly Error NameTaken = Error.Conflict("Program.NameTaken", "Another program has this name.");
    public static readonly Error DatesInvalid = Error.BadRequest("Program.DatesInvalid", "The end date is before the start date.");
    public static readonly Error NoSupportKind = Error.BadRequest(
        "Program.NoSupportKind", "A program supports money, goods or both.");
    public static readonly Error FundLocked = Error.Conflict(
        "Program.FundLocked", "The program's fund can't change once it has sponsors or enrollments.");
    public static readonly Error HasOpenWork = Error.Conflict(
        "Program.HasOpenWork", "The program still has active sponsors or enrollments.");
    public static readonly Error ActivateNeedsSponsorOrItem = Error.Conflict(
        "Program.ActivateIncomplete", "A program needs at least one item to be activated when it supports goods.");

    public static readonly Error ItemNotFound = Error.NotFound("Program.ItemNotFound", "The item is not on this program.");
    public static readonly Error ItemDuplicate = Error.Conflict("Program.ItemDuplicate", "The item is already on this program.");
    public static readonly Error ItemInvalid = Error.Conflict("Program.ItemInvalid", "The item does not exist or is inactive.");
    public static readonly Error WarehouseInvalid = Error.Conflict(
        "Program.WarehouseInvalid", "The warehouse does not exist or is inactive.");
    public static readonly Error GoodsNotSupported = Error.Conflict(
        "Program.GoodsNotSupported", "The program does not support goods.");

    public static readonly Error SponsorNotFound = Error.NotFound("Program.SponsorNotFound", "The sponsor commitment was not found.");
    public static readonly Error SponsorDuplicate = Error.Conflict(
        "Program.SponsorDuplicate", "The sponsor already has an active commitment on this program.");
    public static readonly Error CommitmentInvalidTransition = Error.Conflict(
        "Program.CommitmentInvalidTransition", "The commitment is not in a status that allows this action.");
    public static readonly Error CommitmentLinked = Error.Conflict(
        "Program.CommitmentLinked", "This commitment follows a monthly sponsorship - change it from the sponsorship.");

    public static readonly Error EnrollmentNotFound = Error.NotFound("Program.EnrollmentNotFound", "The enrollment was not found.");
    public static readonly Error AlreadyEnrolled = Error.Conflict(
        "Program.AlreadyEnrolled", "The family (or person) is already enrolled in this program.");
    public static readonly Error EnrollmentInvalidTransition = Error.Conflict(
        "Program.EnrollmentInvalidTransition", "The enrollment is not in a status that allows this action.");
    public static readonly Error FamilyInactive = Error.Conflict("Program.FamilyInactive", "The family is not active.");
    public static readonly Error MemberNotInFamily = Error.Conflict(
        "Program.MemberNotInFamily", "The person is not an active member of the family.");
    public static readonly Error NotEligible = Error.Conflict("Program.NotEligible", "The family does not meet the program's conditions.");
    public static readonly Error TargetReached = Error.Conflict(
        "Program.TargetReached", "The program has reached its target number of families.");
    public static readonly Error SharesOverHundred = Error.BadRequest(
        "Program.SharesOverHundred", "The sponsors' shares add up to more than 100%.");
    public static readonly Error ShareSponsorInvalid = Error.Conflict(
        "Program.ShareSponsorInvalid", "A share names a commitment that is not active on this program.");
    public static readonly Error ShareDuplicate = Error.BadRequest(
        "Program.ShareDuplicate", "A sponsor is named twice in the shares.");
    public static readonly Error EnrollmentLinked = Error.Conflict(
        "Program.EnrollmentLinked", "This enrollment follows a monthly sponsorship - change it from the sponsorship.");

    public static readonly Error EntryNotFound = Error.NotFound("Program.EntryNotFound", "The support entry was not found.");
    public static readonly Error EntryInvalidTransition = Error.Conflict(
        "Program.EntryInvalidTransition", "The support entry is not in a status that allows this action.");
    public static readonly Error CashNotSupported = Error.Conflict("Program.CashNotSupported", "The program does not support cash.");
    public static readonly Error EntryEnrollmentNotLive = Error.Conflict(
        "Program.EntryEnrollmentNotLive", "The enrollment has exited - its support can't change.");
    public static readonly Error EntryNeedLineInvalid = Error.Conflict(
        "Program.EntryNeedLineInvalid", "The need line is not an open line of the enrolled family.");
    public static readonly Error DueRangeInvalid = Error.BadRequest(
        "Program.DueRangeInvalid", "Pick a date range of at most 366 days.");
    public static readonly Error QuantityMustBeWhole = Error.BadRequest(
        "Program.QuantityMustBeWhole", "The item's unit takes whole numbers only.");
    public static readonly Error DueTooLarge = Error.BadRequest(
        "Program.DueTooLarge", "The range holds too many due rows - pick a shorter range.");
}
