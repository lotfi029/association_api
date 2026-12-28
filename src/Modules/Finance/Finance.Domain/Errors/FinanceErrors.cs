using System.Globalization;
using SharedKernel;

namespace Finance.Domain.Errors;

/// <summary>Funds, accounts, categories, settings and the money engine. Every code has an entry in both
/// <c>ErrorMessages.resx</c> (Arabic) and <c>ErrorMessages.en.resx</c>.</summary>
internal static class FinanceErrors
{
    // ---------------- funds ----------------
    public static readonly Error FundNotFound = Error.NotFound("Finance.FundNotFound", "The fund was not found.");

    public static readonly Error FundCodeTaken = Error.Conflict("Finance.FundCodeTaken", "Another fund already uses this code.");

    /// <summary>The general fund is never stopped; every other fund may be, the kitchen's and the loans' too.</summary>
    public static readonly Error SystemFund = Error.Conflict("Finance.SystemFund", "The general fund is never stopped.");

    public static readonly Error FundNotEmpty = Error.Conflict(
        "Finance.FundNotEmpty", "A fund stops only when its balance is zero.");

    /// <summary>Documents wait to post on the fund: it stops only once the caller confirms. {0} and the <c>waiting</c> extension: how many.</summary>
    public static Error FundHasWaiting(int waiting) =>
        Error.Conflict("Finance.FundHasWaiting", "Documents wait to post on this fund ({0}). They stay drafts until it runs again. Confirm to stop it.")
        with
        {
            Args = [waiting.ToString(CultureInfo.InvariantCulture)],
            Extensions = new Dictionary<string, object?> { ["waiting"] = waiting },
        };

    public static readonly Error FundModuleInvalid = Error.BadRequest(
        "Finance.FundModuleInvalid", "The module is Inventory, Kitchen, Needs, Sponsorships or Loans.");

    /// <summary>One active fund at most serves a module. {0}: the fund that serves it now.</summary>
    public static Error FundModuleTaken(string fundNameAr) =>
        Error.Conflict("Finance.FundModuleTaken", "«{0}» already serves this module. Take it off that fund first.") with { Args = [fundNameAr] };

    /// <summary>As <see cref="FundModuleTaken"/>, to a caller whose funds don't include the other one.</summary>
    public static readonly Error FundModuleTakenHidden = Error.Conflict(
        "Finance.FundModuleTakenHidden", "Another fund already serves this module.");

    /// <summary>A pocket is its program's: its name, its access and whether it runs are never set by hand.</summary>
    public static readonly Error PocketSettings = Error.Conflict(
        "Finance.PocketSettings", "This is the pocket of a sponsorship program. It has no settings: it opens and closes with its program.");

    /// <summary>The fund that holds the programs' pockets keeps running and keeps serving the sponsorships.</summary>
    public static readonly Error FundHasPockets = Error.Conflict(
        "Finance.FundHasPockets", "The fund holds the pockets of sponsorship programs. Close the programs first.");

    public static readonly Error PocketNeedsSponsor = Error.BadRequest(
        "Finance.PocketNeedsSponsor", "Money that enters a program's pocket names its sponsor.");

    public static readonly Error PocketNotPermitted = Error.Forbidden(
        "Finance.PocketNotPermitted", "Taking money out of a program's pocket by hand needs Finance.Funds.AllowNegative.");

    public static readonly Error PocketReasonRequired = Error.BadRequest(
        "Finance.PocketReasonRequired", "Say why the money leaves the program's pocket.");

    public static Error PocketHasWaiting(int waiting) =>
        Error.Conflict("Finance.PocketHasWaiting", "Documents wait to post on the program's pocket ({0}). Post or cancel them first.") with
        {
            Args = [waiting.ToString(CultureInfo.InvariantCulture)],
        };

    public static readonly Error PocketTargetRequired = Error.BadRequest(
        "Finance.PocketTargetRequired", "The pocket still holds money. Choose the fund it goes to and say why.");

    /// <summary>«يسمح بالسالب» is <c>Finance.Funds.AllowNegative</c>'s, also while a fund is created.</summary>
    public static readonly Error AllowNegativeRequired = Error.Forbidden(
        "Finance.AllowNegativeRequired", "You may not change whether a fund goes below zero.");

    /// <summary>The posting would take the fund below zero (the fund check in <c>MoneyLedgerEngine</c>).</summary>
    public static readonly Error FundShort = Error.Conflict(
        "Finance.FundShort", "The fund does not have enough for this movement.");

    public static readonly Error FundInactive = Error.Conflict("Finance.FundInactive", "The fund is inactive.");

    public static readonly Error EmployeeNotFound = Error.NotFound("Finance.EmployeeNotFound", "An employee in the list was not found.");

    // ---------------- accounts ----------------
    public static readonly Error AccountNotFound = Error.NotFound("Finance.AccountNotFound", "The account was not found.");

    public static readonly Error AccountInactive = Error.Conflict("Finance.AccountInactive", "The account is inactive.");

    /// <summary>D-FIN-10 / FR-17: the definitive no-overdraft answer, from MoneyLedgerEngine's conditional update.</summary>
    public static readonly Error InsufficientBalance = Error.Conflict(
        "Finance.InsufficientBalance", "The account's balance is not enough for this movement.");

    public static readonly Error AccountNeedsDefault = Error.Conflict(
        "Finance.AccountNeedsDefault", "The account is the default account for needs - choose another default in the finance settings first.");

    /// <summary>The association's main box is where collections start: an active cash box.</summary>
    public static readonly Error MainBoxCashOnly = Error.Conflict(
        "Finance.MainBoxCashOnly", "Only an active cash box can be the main one.");

    public static readonly Error AccountNotEmpty = Error.Conflict(
        "Finance.AccountNotEmpty", "The account still has a balance or open documents; it cannot be deactivated.");

    /// <summary>Whose an account's starting balance was can't change once the account has a movement.</summary>
    public static readonly Error AccountFundLocked = Error.Conflict(
        "Finance.AccountFundLocked", "The account already has movements; the fund of its starting balance cannot change.");

    public static readonly Error OpeningBalanceLocked = Error.Conflict(
        "Finance.OpeningBalanceLocked", "The account already has movements; its opening balance cannot change.");

    public static readonly Error AccountTypeInvalid = Error.BadRequest("Finance.AccountTypeInvalid", "The account type must be Cash or Bank.");

    public static readonly Error BankFieldsRequired = Error.BadRequest(
        "Finance.BankFieldsRequired", "A bank account needs its bank name and account number.");

    public static readonly Error CustodianNotFound = Error.NotFound("Finance.CustodianNotFound", "The custodian employee was not found.");

    // ---------------- dates ----------------

    /// <summary>R11: "today" is <c>OrganizationCalendar.Today</c> (Cairo), never the UTC date.</summary>
    public static readonly Error FutureDate = Error.BadRequest("Finance.FutureDate", "The date cannot be later than today.");

    // ---------------- categories ----------------
    public static readonly Error CategoryNotFound = Error.NotFound("Finance.CategoryNotFound", "The category was not found.");

    public static readonly Error CategoryCodeTaken = Error.Conflict("Finance.CategoryCodeTaken", "Another category already uses this code.");

    public static readonly Error CategoryNameTaken = Error.Conflict(
        "Finance.CategoryNameTaken", "Another category of the same direction already uses this name.");

    public static readonly Error CategoryParentInvalid = Error.Conflict(
        "Finance.CategoryParentInvalid", "The parent must be an active top-level category of the same direction.");

    public static readonly Error CategoryDirectionInvalid = Error.BadRequest(
        "Finance.CategoryDirectionInvalid", "The direction must be Income or Expense.");

    public static readonly Error CategoryAppliesToInvalid = Error.BadRequest(
        "Finance.CategoryAppliesToInvalid", "AppliesTo must be AnyFund, General or Kitchen.");

    public static readonly Error SystemCategory = Error.Conflict(
        "Finance.SystemCategory", "A system category is used by the system only: it cannot be chosen by hand, deactivated, re-parented or moved to other funds.");

    // ---------------- settings ----------------
    public static readonly Error SettingNotFound = Error.NotFound("Finance.SettingNotFound", "The setting was not found.");

    public static readonly Error SettingInvalid = Error.BadRequest("Finance.SettingInvalid", "The value is not valid for this setting.");
}
