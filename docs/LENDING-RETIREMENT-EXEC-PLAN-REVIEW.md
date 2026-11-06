# Lending & Retirement — review of the execution plan (R1–R12)

> **Transcription.** The owner's review file was not uploaded to the session container. This file records the twelve
> changes exactly as the owner gave them in the session message, plus how each one is applied. The review's own §2
> (details and gates) was not available; where it is referenced, the gate text below is the session's reading.

| # | Owner's change | Applied as |
|---|---|---|
| R1 | Open lendings are NOT added to `IBeneficiaryUsageProbe.LiveAsync` (it also blocks death). Member MOVE is blocked by an Inventory `IFamilyRestructureBlockerProbe` check (`openLending`); member DEATH is never blocked: a warning in the response plus FamilyEvent `MemberDiedWithLending`. | Inventory blocker probe `openLending` (move) + `draftLending` (merge); `LiveAsync` returns nothing. Death: the member status response gets `warnings[]`, and a `MemberDiedWithLending` FamilyEvent is written. |
| R2 | Handover takes `lentOn` (default Cairo today, ≤ today, ≥ unit `AcquiredOn`). Add `Lendings.IsHistorical`: manager only (`Lending.Manage` + `Retirement.Approve`); past dates allowed, pledge optional, past expected date allowed. | `HandOverLendingCommand(LentOn?)`; `Lendings.IsHistorical` set at create. |
| R3 | Suspended household: same rule as distributions (quote `FamilyLinkGuard`'s behaviour). If warning-only, return a warning + wizard banner, record a DEVIATION and fix the L3 gate text. Inactive is refused. | `FamilyLinkGuard.CheckAsync` (`Beneficiaries.Contracts/Beneficiaries/FamilyLinks.cs:44`) returns `Inactive` only when `FamilyRef.IsActive` is false, which is only the Inactive status (FC A1: «موقوفة» is a warning flag, `IsSuspended`). `CreateDistribution.cs:62-66` refuses only NotFound / Inactive. So: warning-only. DEVIATION LR-DEV-3; L3 gate: suspended → 200 + `warnings[]`, inactive → 409. |
| R4 | Receipt cancel → units `Voided` (new terminal status + event, `IsDeleted`), never Retired; excluded from every list, report and count. | `LendableUnitStatus.Voided`, event `Voided`, `IsActive=false`. |
| R5 | `LendableUnitWriter.ChangeAsync` reads the old values under lock and CAS-updates in one transaction; the event row has StatusBefore/After, ConditionBefore/After, `WarehouseIdBefore`, `WarehouseId` (after). Replay checks all three. | As written. |
| R6 | Merge: open lendings move to the survivor (`MergedFromFamilyId` + FamilyEvent `LendingMovedByMerge`); closed stay; household reads include merged-in families; Draft blocks the merge. | As written. |
| R7 | One Cairo "today" from the existing clock helper, passed as a parameter to every overdue / due-soon / follow-up predicate; no `CURRENT_DATE` / `now()` in them. | `OrganizationCalendar.Today(timeProvider)` → `LendingDue` predicates. |
| R8 | Unit CHECK: OnLoan ⇒ `WarehouseId` NULL; Available / UnderMaintenance ⇒ NOT NULL; others free. | `CK_LendableUnits_Warehouse`. |
| R9 | Phase order L1 → L6 → B1 → W1 → W2 → W4 → L7 → W3 → Z. Cut line if short: RP4/RP6/RP8, CSVs, dashboard charts — record as BLOCKER "not reached", never claim done. | L2–L5 are L6's prerequisites and run between L1 and L6. |
| R10 | Z adds a ben-viewer (Beneficiaries.View only) dev user via script and runs acceptance 1–12 per role; facet/summary p95 ≤ 300 ms on the 2,000 seed. | Z. |
| R11 | Family lendings CSV gated by the Beneficiaries export permission (or View + redaction; record which). | Gated by `Inventory.Beneficiaries.Export`. |
| R12 | Update `docs/LENDING-RETIREMENT-ERD.md` in the L1 commit (LendingAttachments, HandedOverAtUtc, Cancelled, Voided, WarehouseIdBefore, MergedFromFamilyId, IsHistorical). | Done in L1. |
