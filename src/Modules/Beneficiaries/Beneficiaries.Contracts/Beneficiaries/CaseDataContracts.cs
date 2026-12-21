using System.Text.Json;
using System.Text.Json.Serialization;
using BuildingBlocks.Messaging;

namespace Beneficiaries.Contracts;

// FC A2 (schema v5 §2-§5, plan §4): the case-study data - lookups, address, money, housing, research, stored totals.

/// <summary>One row of a case-study lookup. <see cref="ParentId"/>: a centre's governorate, a village's centre (null for
/// the others). <see cref="Code"/>: a governorate's national-id code (null for the others).</summary>
public sealed record CaseLookupItem(Guid Id, string NameAr, int SortOrder, bool IsActive, Guid? ParentId, string? Code);

/// <summary>The lookup kinds: <c>governorates</c>, <c>centers</c> (parent = governorate), <c>villages</c> (parent = centre),
/// <c>income-types</c>, <c>expense-types</c>, <c>document-types</c>.</summary>
public static class CaseLookupKinds
{
    public const string Governorates = "governorates";
    public const string Centers = "centers";
    public const string Villages = "villages";
    public const string IncomeTypes = "income-types";
    public const string ExpenseTypes = "expense-types";
    public const string DocumentTypes = "document-types";

    public static readonly IReadOnlyList<string> All = [Governorates, Centers, Villages, IncomeTypes, ExpenseTypes, DocumentTypes];
}

public sealed record GetCaseLookupsQuery(string Kind, Guid? ParentId, bool IncludeInactive) : IQuery<IReadOnlyList<CaseLookupItem>>;

/// <summary>Create a lookup row. <see cref="ParentId"/> is required for centres and villages; <see cref="Code"/> is for
/// governorates only.</summary>
public sealed record CreateCaseLookupCommand(string Kind, string NameAr, int? SortOrder, Guid? ParentId, string? Code) : ICommand<Guid>;

public sealed record CaseLookupRequest(string NameAr, int? SortOrder, Guid? ParentId, string? Code, bool? IsActive);

/// <summary>Rename / reorder / (de)activate - the parent never moves (a different parent is a new row).</summary>
public sealed record UpdateCaseLookupCommand(string Kind, Guid Id, string NameAr, int? SortOrder, string? Code, bool IsActive) : ICommand;

/// <summary>The family's standard address: ids and names (null where not set).</summary>
public sealed record FamilyAddressRef(
    Guid? GovernorateId, string? GovernorateAr, Guid? CenterId, string? CenterAr, Guid? VillageId, string? VillageAr, string? Detail);

/// <summary>The stored totals (F8: recomputed from the source rows in the same transaction as any change to them).
/// <see cref="IncomePerCapita"/> = net ÷ active members (null with no active member). NWF (Q3): «احتياجات مفتوحة: n»
/// (<see cref="OpenNeedsCount"/> = Draft needs) and the open finance amount (Σ Draft finance needs), which is null (never 0)
/// for a caller without Finance.Transactions.View.</summary>
public sealed record FamilyTotals(
    int MembersCount, decimal TotalIncome, decimal TotalExpenses, decimal NetIncome, decimal? IncomePerCapita,
    int TotalNeedsCount, int OpenNeedsCount, decimal? OpenFinanceAmount);

/// <summary>One income or expense line. <see cref="IsRestricted"/>: before NWF the line was tied to a SENSITIVE need line and
/// the caller has no <c>Members.Health</c> - its note is hidden (F4) and a PUT keeps it as stored. D26: a line has no need
/// link. Expense lines only (D27/D28): <see cref="Status"/> (<c>Open</c> | <c>Completed</c>), <see cref="StatusDate"/> and the
/// needs made from the line, newest first; incomes leave the three out.</summary>
public sealed record MoneyLineDto(
    Guid Id, Guid? BeneficiaryId, string? BeneficiaryNameAr, Guid TypeId, string TypeAr, decimal Amount, string? Note,
    bool IsRestricted,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Status = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateOnly? StatusDate = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<ExpenseLineNeedDto>? Needs = null);

/// <summary>D27: a need made from an expense line. A health-hidden need is <c>{ hidden: true }</c> and nothing else; a finance
/// need's <see cref="Amount"/> is null (never 0, never left out) without Finance.Transactions.View - see
/// <see cref="ExpenseLineNeedJsonConverter"/>.</summary>
[JsonConverter(typeof(ExpenseLineNeedJsonConverter))]
public sealed record ExpenseLineNeedDto(Guid? Id, string? Number, string? Kind, string? Status, decimal? Amount, bool Hidden)
{
    public static ExpenseLineNeedDto HiddenNeed { get; } = new(null, null, null, null, null, true);
}

/// <summary>Writes a hidden need as <c>{"hidden":true}</c> only, and a visible one with every field, <c>amount</c> included
/// as null - the same money rule as the need reads. Read-only DTO: the API never accepts it.</summary>
public sealed class ExpenseLineNeedJsonConverter : JsonConverter<ExpenseLineNeedDto>
{
    public override ExpenseLineNeedDto Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        throw new NotSupportedException("ExpenseLineNeedDto is written only.");

    public override void Write(Utf8JsonWriter writer, ExpenseLineNeedDto value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        if (value.Hidden)
        {
            writer.WriteBoolean(Name("Hidden", options), true);
            writer.WriteEndObject();
            return;
        }

        writer.WriteString(Name("Id", options), value.Id?.ToString());
        writer.WriteString(Name("Number", options), value.Number);
        writer.WriteString(Name("Kind", options), value.Kind);
        writer.WriteString(Name("Status", options), value.Status);
        writer.WritePropertyName(Name("Amount", options));
        if (value.Amount is { } amount)
        {
            writer.WriteNumberValue(amount);
        }
        else
        {
            writer.WriteNullValue();
        }

        writer.WriteBoolean(Name("Hidden", options), false);
        writer.WriteEndObject();
    }

    private static string Name(string name, JsonSerializerOptions options) => options.PropertyNamingPolicy?.ConvertName(name) ?? name;
}

/// <summary>D28 (names on the wire).</summary>
public static class ExpenseLineStatusNames
{
    public const string Open = "Open";
    public const string Completed = "Completed";
}

/// <summary>Expense lines: Σ of the Open lines only (a completed line «لا يُحتسب», D28); incomes: Σ of every line.</summary>
public sealed record FamilyMoneyDto(IReadOnlyList<MoneyLineDto> Lines, decimal Total);

/// <summary>A line as sent by <c>PUT …/incomes</c> / <c>…/expenses</c>. With <see cref="Id"/> it edits that stored line in
/// place (its id and an expense line's status are kept); without, it is a new line. A stored line not sent is deleted.</summary>
public sealed record MoneyLineInput(Guid? Id, Guid? BeneficiaryId, Guid TypeId, decimal Amount, string? Note);

public sealed record MoneyListRequest(IReadOnlyList<MoneyLineInput> Lines);

/// <summary><c>kind</c> = <c>incomes</c> or <c>expenses</c>.</summary>
public sealed record GetFamilyMoneyQuery(Guid FamilyId, string Kind) : IQuery<FamilyMoneyDto>;

public sealed record ReplaceFamilyMoneyCommand(Guid FamilyId, string Kind, IReadOnlyList<MoneyLineInput> Lines) : ICommand<FamilyTotals>;

/// <summary>D28: «تعليم كمكتمل» (Open → Completed, today).</summary>
public sealed record CompleteExpenseLineCommand(Guid FamilyId, Guid LineId) : ICommand<FamilyTotals>;

/// <summary>D28: «إعادة فتح» (Completed → Open).</summary>
public sealed record ReopenExpenseLineCommand(Guid FamilyId, Guid LineId) : ICommand<FamilyTotals>;

/// <summary>Housing: every field optional; enums as their names (<c>Apartment</c>, <c>Owned</c>, …) with the Arabic label
/// beside them on reads.</summary>
public sealed record HousingDto(
    string? DwellingType, string? DwellingTypeAr, string? Tenure, string? TenureAr, short? FloorsCount, short? RoomsCount,
    string? Bathroom, string? BathroomAr, string? Roof, string? RoofAr, string? Walls, string? WallsAr,
    string? Flooring, string? FlooringAr, string? Paint, string? PaintAr, string? OverallCondition, string? OverallConditionAr,
    string? Notes);

public sealed record HousingRequest(
    string? DwellingType, string? Tenure, short? FloorsCount, short? RoomsCount, string? Bathroom, string? Roof,
    string? Walls, string? Flooring, string? Paint, string? OverallCondition, string? Notes);

public sealed record GetFamilyHousingQuery(Guid FamilyId) : IQuery<HousingDto>;

public sealed record UpdateFamilyHousingCommand(Guid FamilyId, HousingRequest Housing) : ICommand;

/// <summary>Research - information only: it changes no status.</summary>
public sealed record ResearchDto(
    string? ResearcherName, DateOnly? ResearchDate, string? ResearcherOpinion, string? ResearcherOpinionAr,
    bool AidInKind, bool AidCash, string? ResearcherNotes, string? ReviewerName, DateOnly? ReviewDate, string? ReviewerNotes);

public sealed record ResearchRequest(
    string? ResearcherName, DateOnly? ResearchDate, string? ResearcherOpinion, bool AidInKind, bool AidCash,
    string? ResearcherNotes, string? ReviewerName, DateOnly? ReviewDate, string? ReviewerNotes);

public sealed record GetFamilyResearchQuery(Guid FamilyId) : IQuery<ResearchDto>;

public sealed record UpdateFamilyResearchCommand(Guid FamilyId, ResearchRequest Research) : ICommand;
