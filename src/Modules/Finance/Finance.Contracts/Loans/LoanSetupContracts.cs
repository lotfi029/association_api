using BuildingBlocks.Messaging;

namespace Finance.Contracts.Loans;

// ---------------- centers, villages, projects (SR-5.2) ----------------

public sealed record LoanCenterItem(Guid Id, string NameAr, bool IsActive);

public sealed record GetLoanCentersQuery(bool IncludeInactive) : IQuery<IReadOnlyList<LoanCenterItem>>;

public sealed record CreateLoanCenterCommand(string NameAr) : ICommand<Guid>;

public sealed record UpdateLoanCenterCommand(Guid Id, string NameAr) : ICommand;

public sealed record SetLoanCenterActiveCommand(Guid Id, bool IsActive) : ICommand;

public sealed record LoanVillageItem(Guid Id, Guid CenterId, string CenterNameAr, string NameAr, bool IsActive);

public sealed record GetLoanVillagesQuery(Guid? CenterId, bool IncludeInactive) : IQuery<IReadOnlyList<LoanVillageItem>>;

public sealed record CreateLoanVillageCommand(Guid CenterId, string NameAr) : ICommand<Guid>;

public sealed record UpdateLoanVillageCommand(Guid Id, Guid CenterId, string NameAr) : ICommand;

public sealed record SetLoanVillageActiveCommand(Guid Id, bool IsActive) : ICommand;

public sealed record LoanProjectItem(Guid Id, string NameAr, bool IsActive);

public sealed record GetLoanProjectsQuery(bool IncludeInactive) : IQuery<IReadOnlyList<LoanProjectItem>>;

public sealed record CreateLoanProjectCommand(string NameAr) : ICommand<Guid>;

public sealed record UpdateLoanProjectCommand(Guid Id, string NameAr) : ICommand;

public sealed record SetLoanProjectActiveCommand(Guid Id, bool IsActive) : ICommand;

// ---------------- funding types (SR-5.3-5.5) ----------------

/// <summary>A funding type with its computed terms (stored at save) and, per SR-5.4, how many borrowers it has and how
/// much was collected and remains on its loans. <see cref="DiscountRate"/> is a fraction (0.1 = 10 %).</summary>
public sealed record LoanProductItem(
    Guid Id, string NameAr, decimal Amount, decimal DiscountRate, decimal DiscountAmount, int Months, decimal NetDue,
    decimal Installment, decimal LastInstallment, string? Notes, bool IsLocked, bool IsActive, int BorrowerCount,
    decimal Collected, decimal Remaining);

public sealed record GetLoanProductsQuery(bool IncludeInactive) : IQuery<IReadOnlyList<LoanProductItem>>;

public sealed record GetLoanProductQuery(Guid Id) : IQuery<LoanProductItem>;

public sealed record CreateLoanProductCommand(string NameAr, decimal Amount, decimal DiscountRate, int Months, string? Notes) : ICommand<Guid>;

/// <summary>409 <c>Loan.ProductLocked</c> once a loan uses the product (SR-5.5); copy it instead (GET, then POST).</summary>
public sealed record UpdateLoanProductCommand(Guid Id, string NameAr, decimal Amount, decimal DiscountRate, int Months, string? Notes) : ICommand;

public sealed record SetLoanProductActiveCommand(Guid Id, bool IsActive) : ICommand;

// ---------------- loan settings (SR-5.1) ----------------

public sealed record LoanSettings(int DaysToExecution, int LateGraceDays);

public sealed record GetLoanSettingsQuery : IQuery<LoanSettings>;

public sealed record UpdateLoanSettingsCommand(int DaysToExecution, int LateGraceDays) : ICommand;

// ---------------- borrowers (SR-5.6) ----------------

public sealed record BorrowerItem(
    Guid Id, string FullName, string NationalId, string? Phone, Guid CenterId, string CenterNameAr, Guid VillageId,
    string VillageNameAr, Guid? FamilyId, string? Notes, bool IsActive, int LoanCount, int OpenLoanCount);

/// <summary>Search covers the name, the national ID and the phone. Paged (0-based) when <see cref="Page"/> is given.</summary>
public sealed record GetBorrowersQuery(string? Search, Guid? CenterId, Guid? VillageId, bool IncludeInactive, int? Page, int? PageSize)
    : IQuery<IReadOnlyList<BorrowerItem>>;

public sealed record CreateBorrowerCommand(
    string FullName, string NationalId, string? Phone, Guid CenterId, Guid VillageId, Guid? FamilyId, string? Notes) : ICommand<Guid>;

public sealed record UpdateBorrowerCommand(
    Guid Id, string FullName, string NationalId, string? Phone, Guid CenterId, Guid VillageId, Guid? FamilyId, string? Notes) : ICommand;

public sealed record SetBorrowerActiveCommand(Guid Id, bool IsActive) : ICommand;

// ---------------- the loans officer's lookups (plan §4) ----------------

public sealed record LoanLookupItem(Guid Id, string NameAr, bool IsActive);

/// <summary>An active loan-fund account in the caller's scope - the officer never needs <c>Accounts.View</c>.
/// <paramref name="IsMain"/>: the fund's main box, where the collection window starts; it comes first.</summary>
public sealed record LoanAccountLookupItem(Guid Id, string Number, string NameAr, string Type, bool IsMain = false);

public sealed record GetLoanAccountLookupQuery : IQuery<IReadOnlyList<LoanAccountLookupItem>>;

public sealed record LoanProductLookupItem(
    Guid Id, string NameAr, decimal Amount, decimal DiscountRate, int Months, decimal NetDue, decimal Installment, decimal LastInstallment);

public sealed record GetLoanProductLookupQuery : IQuery<IReadOnlyList<LoanProductLookupItem>>;
