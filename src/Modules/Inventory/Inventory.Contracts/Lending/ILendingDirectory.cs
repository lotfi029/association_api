namespace Inventory.Contracts.Lending;

/// <summary>Plan §7.2 summary of a household's lending (open units and history counts). Unit values are never here (BEN D3).</summary>
public sealed record FamilyLendingSummary(
    int OpenUnits, int OverdueUnits, int OpenEndedUnits, int DueSoonUnits, int TotalUnitsEverLent, int ReturnedOnTime, int ReturnedLate,
    int Lost, int ReturnedDamaged, DateOnly? LastLentOn, DateOnly? LastReturnedOn);

/// <summary>One unit ever lent to the household (plan §7.2 item row). <see cref="State"/>: <c>open</c> | <c>closed</c>;
/// <see cref="ActualEndDate"/> = the line's own return date; <see cref="CanManage"/> = the caller holds Inventory.Lending.Manage
/// in the lending warehouse's scope; <see cref="NeedId"/> = the need it was made for, for the server only, never sent.</summary>
public sealed record FamilyLendingItem(
    Guid LendingId, string LendingNumber, string LendingStatus, Guid LendingItemId, Guid UnitId, string UnitNumber, Guid ProductId, string ProductNameAr,
    string? SerialNumber, Guid? BeneficiaryId, string Purpose, Guid WarehouseId, DateOnly LentOn, string PeriodType, string PeriodTypeAr,
    DateOnly? ExpectedReturnDate, DateOnly? ActualEndDate, int DaysWithFamily, string ConditionOut, string ConditionOutAr, string? ConditionIn,
    string? ConditionInAr, string State, string? Outcome, string? OutcomeAr, Guid? ReturnId, string? ReturnNumber, bool IsOverdue, bool IsDueSoon,
    bool IsOpenFollowUp, bool ReturnedLate, bool CanManage, Guid FamilyId,
    [property: System.Text.Json.Serialization.JsonIgnore] Guid? NeedId);

/// <summary>A unit event raised while lent to the household (handover, period change, return, loss, retirement).</summary>
public sealed record FamilyLendingEvent(
    Guid Id, DateTime AtUtc, string EventType, string EventTypeAr, string UnitNumber, string ProductNameAr, string? DocumentType, Guid? DocumentId,
    string? DocumentNumber, Guid? BeneficiaryId, string? Note);

public sealed record FamilyPledge(Guid AttachmentId, Guid LendingId, string LendingNumber, string OriginalName, DateTime UploadedAtUtc);

/// <summary>LR-FIX-1: a signed pledge's file on disk, for the household route.</summary>
public sealed record FamilyPledgeFile(string FullPath, string ContentType, string FileName);

public sealed record FamilyLendingCounts(Guid FamilyId, int OpenUnits, int OverdueUnits, int OpenEndedUnits);


public sealed record UnitHolderRef(Guid UnitId, Guid LendingId, string LendingNumber, Guid FamilyId, Guid? BeneficiaryId);

public sealed record SupplierProductUnits(Guid ProductId, string ProductNameAr, int Units, int OnLoan, int Retired, int TimesLent);

/// <summary>Plan §8 «أجهزة معارة»: <see cref="HouseholdsServed"/> is a count only.</summary>
public sealed record SupplierLendingUnits(int Units, int Available, int OnLoan, int TotalLoans, int HouseholdsServed, int Retired, IReadOnlyList<SupplierProductUnits> ByProduct);

/// <summary>
/// LR (plan §7.1): the read Beneficiaries (and Suppliers' sponsor page) make of lending - implemented in Inventory, set-based,
/// org-wide (a Beneficiaries.View user reads the household's rows without any inventory permission; values never leave).
/// <c>familyIds</c> is the household plus the families merged into it (owner review R6) - the caller resolves them.
/// The due flags use the organisation's today (R7).
/// <para>Health (D15): for a caller without Members.Health the household reads leave out, and never count, a lending whose purpose is
/// health data or whose need they can't see. So no business rule may rely on them: a guard reads the lendings itself (the usage and
/// restructure probes). <see cref="GetCurrentHolderAsync"/> and <see cref="BySupplierAsync"/> are not filtered.</para>
/// </summary>
public interface ILendingDirectory
{
    Task<FamilyLendingSummary> GetFamilySummaryAsync(IReadOnlyCollection<Guid> familyIds, CancellationToken ct = default);

    /// <summary><paramref name="state"/>: <c>open</c> | <c>closed</c> | <c>all</c>; <paramref name="from"/>/<paramref name="to"/> bound
    /// the lent-on date; 0-based paging (≤ 200).</summary>
    Task<(IReadOnlyList<FamilyLendingItem> Items, int Total)> GetFamilyItemsAsync(
        IReadOnlyCollection<Guid> familyIds, Guid? memberId, string state, DateOnly? from, DateOnly? to, int? page, int? pageSize,
        CancellationToken ct = default);

    Task<(IReadOnlyList<FamilyLendingEvent> Items, int Total)> GetFamilyEventsAsync(
        IReadOnlyCollection<Guid> familyIds, int? page, int? pageSize, CancellationToken ct = default);

    Task<IReadOnlyList<FamilyPledge>> GetFamilyAttachmentsAsync(IReadOnlyCollection<Guid> familyIds, CancellationToken ct = default);

    /// <summary>LR-FIX-1: one signed pledge of a lending of these households (merged-in ones included), or null - so a
    /// Beneficiaries-only reader can open «طباعة الإقرار» without Inventory.Lending.View.</summary>
    Task<FamilyPledgeFile?> GetPledgeFileAsync(IReadOnlyCollection<Guid> familyIds, Guid attachmentId, CancellationToken ct = default);

    /// <summary>Open / overdue / open-ended unit counts per family. <paramref name="familyIds"/> null = every family holding any
    /// open unit (the list facet); only families with an open unit are present.</summary>
    Task<IReadOnlyDictionary<Guid, FamilyLendingCounts>> OpenCountsAsync(IReadOnlyCollection<Guid>? familyIds, CancellationToken ct = default);

    /// <summary>Open units per person (the «عهدة» badge on the members table).</summary>
    Task<IReadOnlyDictionary<Guid, int>> GetMemberOpenCountsAsync(IReadOnlyCollection<Guid> memberIds, CancellationToken ct = default);


    Task<IReadOnlyList<UnitHolderRef>> GetCurrentHolderAsync(IReadOnlyCollection<Guid> unitIds, CancellationToken ct = default);

    Task<SupplierLendingUnits> BySupplierAsync(Guid supplierId, CancellationToken ct = default);
}
