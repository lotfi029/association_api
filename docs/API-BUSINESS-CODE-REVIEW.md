# API review: business logic vs implementation, and code review

**Repo:** `association_api`, master `3e8ae30`, with snapshot gaps listed below.
**Method:** a static review (no build, no run) per module against its plan. Every HIGH finding was re-read in the code by hand, and then every claim and line number was fact-checked a second time (revision 2, 2026-10-02).
**Detail:** the per-module conformance tables, the fixes and the "verified OK" lists are in `API-REVIEW-DETAILS.md`.

## Verdict

The architecture is sound and the core rules hold:
- modules couple only through `*.Contracts`, with one schema per module;
- every one of the 405 endpoint mappings is gated: all carry a permission except 6 self-service routes that only require sign-in. Only `/auth/login` and `/auth/refresh` are anonymous, plus `/health` and the dev-only OpenAPI routes;
- BR-007 holds for the 20 `MapDelete` routes in the snapshot: they are soft deletes or documented exceptions. The Finance attachment delete isn't in the snapshot. Two service-level hard deletes aren't recorded as exceptions: warehouse keepers and kitchen staff (INV-F14, KIT-L8);
- the stock and fund ledgers are insert-only, enforced by triggers and REVOKE;
- stock decrements are conditional, with a CHECK constraint backing them;
- scope is enforced, and out-of-scope ids return 404, never 403;
- the outbox commits with the business write, and the inbox de-duplicates;
- refresh tokens rotate and detect reuse, the security stamp is checked on every request, and lockout works;
- CSV output has the formula guard and a UTF-8 BOM.

There are **5 HIGH** findings that should be fixed before production: three privilege paths in HR, a phantom-stock path in Inventory, and an outbox poison message that stalls every module. There are no CRITICAL findings.

| Module | Rules checked | Conformant | Partial | Missing / diverges | HIGH | MED | LOW |
|---|---|---|---|---|---|---|---|
| HR + Identity | 38 | 23 | 11 | 1 missing, 2 diverge, 1 N/A | **3** | 7 | 10 |
| Inventory / Suppliers / Beneficiaries | 32 | 23 (one with an undocumented BR-007 exception) | 7 | 1 missing, 1 diverges (owner-documented, CLAUDE.md:1882-1891) | **1** | 6 | 7 |
| Kitchen | 39 | 32 | 3 | 1 diverges; 1 removed by the owner (FIX-5); 2 unverifiable (7 sub-rules, files missing) | 0 | 3 | 8 |
| Finance | 23 | 12 | 7 (the period lock, plus six where the handler is unverifiable) | 1 missing (thresholds, not in the plan); 1 diverges (route `/reports/overdue-aging`); 2 unverifiable | 0 | 2 | 4 |
| Cross-cutting (BuildingBlocks, Api, analyzers, scripts) | arch. 6 | 4 | 2 | 0 | **1** | 4 | 8 |
| **Total** | | | | | **5** | **22** | **37** (36 distinct: HR-L9 = X-M4) |

## Snapshot limits (read before acting)

- **Local tooling couldn't read the whole of master.** 355 files came from older commits:
  - **144 from `1206103`** (the FIN-FIX-1 merge, recent): all of BuildingBlocks and BuildingBlocks.Web, all 61 Finance files, and one Kitchen file (`KitchenReportEndpoints.cs`);
  - **211 from `16a47ef`** (FIX-1): 84 of Kitchen's 304 files (all of Kitchen.Domain plus 16 others), all 110 Inventory.Infrastructure files, 2 Inventory.Application files and 15 Suppliers files;
  - the rest, including all of HR and Beneficiaries and most of Kitchen.Application, is from master.
- **Some files were missing entirely:**
  - Kitchen costing (`BatchMealCostCalculator`, `GetMealCost`, `SetBatchMoney`, `CostVisibility`, `ProductionReportMath`, `KitchenCsvLabels`);
  - the FIX-2/FIX-5 migrations;
  - the Finance Domain project;
  - the Finance transaction and sponsorship handlers, `MoneyLedgerEngine`, and its event handlers.
- **The `api-polish` branch isn't included.**
- **Every finding tagged *(stale — confirm)* must be re-checked on master first.** The fix prompt makes that step 0.
- **Rules that live only in missing files are listed as unverifiable, not as failing:**
  - meal cost;
  - cost visibility;
  - Finance no-negative-balance, reversal-of-reversal, transaction self-approval and the period lock on transactions;
  - the FIN-FIX-1 C1–C7 fixes.

---

## 1. Business logic vs implementation: what diverges

| # | Rule (source) | Status | Where | Note |
|---|---|---|---|---|
| B1 | Nobody acts outside their scope, even with a direct id (HR FR-SCP-003) | **Broken for leave cancel** | `Hr…/Leaves/CancelLeave.cs:72-74`, `ScopeExtensions.cs:54-57` | → HR-H3 |
| B2 | Can't grant beyond your own permissions (G6, CLAUDE.md H4/H5; enforced today only on role-permission edits and override grants) | **Not extended** to role assignment, password reset or re-grant: an escalation path, not a broken documented rule | `AssignRole.cs:34-78`, `ResetEmployeePassword.cs`, `GrantEmployeeAccess.cs` | → HR-H1, HR-H2 |
| B3 | Revoking a permission invalidates live tokens (HR plan §5) | Diverges (open question 1) | role and override handlers | → HR-M3 |
| B4 | `EmployeeHired` / `StatusChanged` / `AccessGranted` / `AccessRevoked` events (HR §5) | Missing, with no recorded decision | `Hr.Contracts/Events/` | → HR-L1 |
| B5 | Arabic-first: every error code in resx | Diverges | 53 fixed-text HR codes; 5 parameterized Inventory codes (by the LEAVE-2 convention); `MealBatch.NotFound` | → HR-M7, INV-F12, KIT-L5 |
| B6 | Cancelling a distribution or confirming a return never leaves stock more than physically exists (INV N7/N8) | **Broken** | `CancelDistribution.cs:47-65`, `ConfirmReturn.cs:65-96` | → INV-F1 |
| B7 | A product's unit can't change once stock exists (INV N3) | Missing (deferred from N3 to N4, never done) | `UpdateProduct.cs:51`, `UpdateUnitOfMeasure.cs:33` | → INV-F2 |
| B8 | The entitlement guard bounds every distribution to a need (INV N7) | Bypassable | `ConfirmDistribution.cs:139,161,234` | → INV-F4 |
| B9 | Fractions only for units that allow them (FR-UOM-002) | Partial: 3 of 8 write paths | transfers, returns, adjustments, PO lines | → INV-F5 |
| B10 | Kitchen permissions act on kitchen stores only (KS-A1 S8) | Diverges *(stale — confirm)* | `AdjustmentEndpoints.cs:43-64`, `WarehouseScopeGuard.cs:52-55` | → INV-F3 |
| B11 | A Ready order keeps its reserved materials (SE-A2 R1 / FIX-1 A4 free-stock rule) | Partial | `ProduceProductionOrder.cs:97-118`, `ConfirmMaterialWriteOff.cs:56-68`, `ConfirmMaterialReturn.cs:56-68` | → KIT-M1 |
| B12 | An inactive kitchen refuses writes; reactivation needs a season (SE-A1) | Diverges | `SetKitchenActive.cs:30-32` | → KIT-L1 |
| B13 | A reconciled period is locked (Finance plan) | Partial | `UpdateAccount.cs:56-119` *(stale — confirm)* | → FIN-F2 |
| B13b | A reconciliation adjustment closes its difference for good | **Broken for bank accounts** | `ReconciliationWorkflow.cs:156-175` *(stale — confirm)* | → FIN-F1 |
| B14 | Integration events are delivered at least once, without stopping other events | Partial *(stale — confirm)* | `OutboxProcessor.cs:131-133` | → X-H1 |

Everything else in the plans is implemented; see the per-module tables in `API-REVIEW-DETAILS.md`. The owner removed these in KITCHEN FIX-5, so they aren't gaps: the price list, standard cost, donation quotes and walk-in donors.

---

## 2. Code findings, by priority

The ID prefixes are HR, INV (Inventory, Suppliers and Beneficiaries), KIT, FIN, and X (cross-cutting).

### HIGH: fix first

| ID | Finding | Location | Fix |
|---|---|---|---|
| **HR-H1** | A holder of `HR.Employees.AssignRoles` (the whole seeded HR role) can make any account **Admin**: grant access with a known password, assign the Admin role, then sign in. There is no G6 or system-role guard. | `Hr.Application/Features/Roles/AssignRole.cs:34-78`; `RoleClaimSeeder.cs:37` | Reject assigning or removing a role whose permissions aren't a subset of the actor's, unless the actor holds `Identity.Roles.AssignPermissions`. Assigning or removing Admin requires `AssignPermissions`. |
| **HR-H2** | HR can **reset Admin's password**, or re-grant access over an existing login. Re-grant replaces the password without setting `MustChangePassword`; the generated-password variant even hands the new password to the actor. | `ResetEmployeePassword.cs:47-93`; `GrantEmployeeAccess.cs:44-95` (`:112-145` generated variant); `Employee.cs:350-361` | Refuse a reset or grant when the target holds any permission the actor lacks (the G6 rule). Grant on an account that already has access returns 409 `Employee.AlreadyHasAccess`. This changes `GrantAccess`'s documented idempotence (`Employee.cs:342`), so check that the web doesn't use re-grant to re-issue a password; if it does, route it through reset. |
| **HR-H3** | **Any holder of the Employee role (or of a Cancel override) can cancel any colleague's approved, not-yet-started leave.** The Employee role holds `HR.Leaves.Cancel`, and `IsScopeLimitedFor` is false unless the granting-role set is exactly `{Manager}`, so `ApplyScope` returns everyone. The caller needs the leave id (UUIDv7); managers already see ids. | `Leaves/CancelLeave.cs:72-74`; `ScopeExtensions.cs:54-57`; `EmployeeContext.cs:57-59` | Gate the cancel-other branch on `HR.Leaves.Approve` (both the permission and the scope key). Treat `{Manager, Employee}` as limited. |
| **INV-F1** | **Phantom stock.** Confirm a distribution of 10, return 10 against it, then cancel the distribution: the batch shows 20 with 10 on the shelf. Also, a Draft return created before the cancel can still be confirmed afterwards, because confirm never re-reads the source's status and the cap sums *all* of the beneficiary's Confirmed distributions. | `Distribution/CancelDistribution.cs:47-65`; `Returns/ConfirmReturn.cs:64-85` | Cancel takes `FOR UPDATE` on the distribution and rejects with 409 `Distribution.HasReturns` when a Confirmed return, or a Draft return with lines, points at it. Return confirm requires the source to be Confirmed and caps per product **of that distribution**. Ship with INV-F6 so a blocking Draft return can be discarded. |
| **X-H1** | **One poison outbox row stops every integration event** in every module. `Type.GetType` and the deserialize run outside the `try`, so the sweep aborts on the oldest row on every run and the failure is never recorded. | `BuildingBlocks/Outbox/OutboxProcessor.cs:131-133` (loop at `:109-112`) *(stale — confirm)* | Move resolve and deserialize inside the `try`, record the failure, and catch per message in the loop. |

### MEDIUM

| ID | Finding | Location |
|---|---|---|
| HR-M1 | Leave decisions race: no `xmin`, so approve and reject can both commit, and two concurrent approvals can overshoot the caps. | `LeaveRequestConfiguration.cs`, `ApproveLeave.cs`, `LeavePolicyValidation.cs` |
| HR-M2 | The G1 "last AssignPermissions holder" rail is bypassed by an **implied** deny: denying `Identity.Roles.View` on the only Admin also removes `Roles.Update/Delete/AssignPermissions`. G5 stops Admin from undoing it; another HR user can reset it. | `DenyOverride.cs:56-64`, `AccessRails.cs:99-114,155-159` |
| HR-M3 | Role and override changes don't bump the security stamp, so revoked rights live up to 15 min (B3). | Roles/*, Permissions/* handlers |
| HR-M4 | An undefined `LeaveKind` (e.g. `"99"`) skips the balance check, the overlap check and both EXCLUDE constraints. | `RequestLeave.cs:20,59`, `CreateLeaveForEmployee.cs:18,63` |
| HR-M5 | A duplicate email makes login-by-email return 500 (`SingleOrDefault`). Fix: a partial unique index on `NormalizedEmail` plus 409 `Employee.EmailTaken`. **Don't** set `RequireUniqueEmail=true`: it would make email mandatory on every user update and break stamp bumps for employees without one. | `HrModule.cs:49`, `Login.cs:66` |
| HR-M6 | A missing or inactive department, job title or contract type returns 500 (23503) or is accepted silently. | `CreateEmployee.cs`, `UpdateEmployee.cs` |
| HR-M7 | 53 fixed-text HR error codes have no resx entry. *(stale — confirm)* | `ErrorMessages*.resx` |
| INV-F2 | A product's unit and a unit's `AllowsFractions` can change after stock exists (B7). | `UpdateProduct.cs:51`, `UpdateUnitOfMeasure.cs:33` |
| INV-F3 | `Kitchen.Store.Operate` unlocks adjustments and receipts on **main** warehouses. *(stale — confirm)* | `AdjustmentEndpoints.cs:43-64`, `ReceivingEndpoints.cs:79,86`, `WarehouseScopeGuard.cs:52-55` |
| INV-F4 | Omitting `NeedId` skips the entitlement guard and the override permission (B8). | `ConfirmDistribution.cs:139,161,234` |
| INV-F5 | Fractions are accepted on transfers, transfer receive, returns, adjustment counts and PO lines (B9). | see details |
| INV-F6 | Draft distributions, returns and adjustments can never be discarded. One stray draft blocks changing the warehouse's kitchen link forever. | see details |
| INV-F7 / KIT-M3 | Unpaged lists: Inventory documents, beneficiaries and the batch trace; every Kitchen document list. (Finance's equivalent is FIN-F6, LOW.) | see details |
| KIT-M1 | Ready-order reservations aren't respected by produce, write-off or return, so a Ready order becomes unproducible (B11). Fix by rejecting (409), **not** demoting: S1 says readiness never demotes. Expired lots are never reserved, so they stay freely writable-off. | `ProduceProductionOrder.cs:97-118` *(stale)*, `ConfirmMaterialWriteOff.cs:56-68`, `ConfirmMaterialReturn.cs:56-68` |
| KIT-M2 | Editing a line quantity on a Ready or awaiting order doesn't re-check readiness and takes no readiness lock. Keep K2 (edits allowed in every open state). Take the readiness lock, refresh waiting orders, and reject (409) a raise on a Ready order that free stock can't cover. | `UpdateProductionOrderLineQuantity.cs:49-57` |
| FIN-F1 | A bank-reconciliation adjustment is never marked cleared, so until someone ticks it by hand it re-appears as outstanding every month, and approving it again drifts the books. *(stale — confirm)* | `ReconciliationWorkflow.cs:156-175`, `GetReconciliations.cs:103` |
| FIN-F2 | An opening-balance edit can post into an approved (locked) period. *(stale — confirm)* | `UpdateAccount.cs:56-57,97,109-119` |
| X-M1 | No backoff on outbox retries, so failing handlers delay healthy events. | `OutboxProcessor.cs:102-112` |
| X-M2 | A domain-event cascade over 10 rounds only warns and then commits half-done. | `DomainEventDispatcher.cs:28,96` |
| X-M3 | `ExecuteUpdate` and raw-SQL writes to audited entities leave no audit row: clearing another link's preferred flag, and the override cleanup. (`Stock` isn't auditable by design, so `StockEngine` isn't affected.) | `AuditSaveChangesInterceptor.cs:98`; `SetPreferredSupplier.cs:44`, `KitchenRoleSeeder.cs:110` |
| X-M4 / HR-L9 | One IP-keyed bucket of 10/min is shared by login, refresh, change-password and revoke, with no forwarded headers. Behind a proxy or NAT, users get 429 and lose their sessions. | `Api/DI.cs:121-131` |

### LOW (summary; details in the appendix)

- **HR:**
  - L1: the employee lifecycle events;
  - L2: explain and the map ignore deny expansion;
  - L3: `ManagerId` is unvalidated;
  - L4: unbounded leave dates return 500;
  - L5: the admin seeder isn't atomic;
  - L6: UTC used instead of the Cairo date;
  - L7: login timing for never-activated accounts;
  - L8: the search isn't LIKE-escaped and paging is unstable;
  - L10: date of birth isn't derived at create.
- **INV:**
  - F8: the cancel lock (defence in depth; the F1 checks already close it);
  - F9: a need-overlap race;
  - F10: the sources and available-stock reads count expired batches;
  - F11: preferred supplier accepts an unlinked link;
  - F12: 5 parameterized codes have no resx by the LEAVE-2 convention; now that `Error.Args` exists, convert them (and Kitchen's two) and update the CLAUDE.md rule;
  - F13: the PO-cancel check is scope-filtered;
  - F14: an undocumented hard delete in `RemoveWarehouseKeeper`, an empty national id gives 409, LIKE escaping, and a same-warehouse transfer gives 404.
- **KIT:**
  - L1: reactivation without a season;
  - L2: the season-close race;
  - L3: quantity scale and range (`0.0004` gives 500);
  - L4: issued quantity goes to the first duplicate line only;
  - L5: `MealBatch.NotFound` resx (in `api-polish`);
  - L6: an empty plan can be approved;
  - L7: legacy Draft plan orders are produced without the materials check (the KW plan kept `generate-orders` for compatibility, so record the fix as a KW correction);
  - L8: `RemoveKitchenStaff.cs:37` hard-deletes and isn't recorded as a BR-007 exception (the same gap as INV-F14's keepers).
- **FIN:**
  - F3: strict maker-checker checks only the submitter;
  - F4: the kitchen report doesn't net reversals;
  - F5: a race between the account-fund change and the first document;
  - F6: the sponsorships report, aging and dashboard are unpaged, and the bank candidates are silently capped at 2000.
- **X:**
  - L1: the distribution-proof upload skips the magic-byte check;
  - L2: a `RootPath` with a trailing slash breaks storage;
  - L3: `.tmp` uploads leak after a crash;
  - L4/L5: analyzer false negatives (group `AllowAnonymous`, `Set<T>()`, raw SQL);
  - L6: dev Postgres is published on `0.0.0.0` with the committed dev password;
  - L7: the kproof runner imports missing files *(confirm)*;
  - L8: `/health` is liveness only.

---

## 3. Fix plan

**Branch:** `api-review-fixes` from `master`. One commit per session, a draft PR, never merge.

| Session | Scope | Findings | Migration |
|---|---|---|---|
| **RV0** | Re-verify every finding on real master, and drop any already fixed (FIX-2…6, CSV-1, api-polish) | all *(stale)* items | — |
| **RV1** | HR privilege and scope | HR-H1, H2, H3, M2, M3, M4, M1 | `xmin` on leave requests; CHECKs on `Kind` and `Status` |
| **RV2** | Platform reliability | X-H1, M1, M2, M3, M4 (+HR-L9), L1, L2, L3, L8 | outbox `NextAttemptUtc` |
| **RV3** | Inventory integrity | INV-F1, F8, F2, F3, F4, F5, F6, F9, F10, F11, F13, F14 | none expected |
| **RV4** | Kitchen workflow | KIT-M1, M2, L1, L2, L3, L4, L6, L7, L8 | none expected |
| **RV5** | Finance reconciliation | FIN-F1, F2, F3, F4, F5 (paging F6 in RV6) | none expected |
| **RV6** | Hygiene | paging (INV-F7, KIT-M3, FIN-F6); resx (HR-M7, INV-F12, KIT-L5 if `api-polish` isn't merged); HR-M5, M6, L1–L8, L10; X-L4, L5, L6, L7 | unique `NormalizedEmail` (partial) |

**Default decisions** (the prompt applies these without asking; you can override them before the run):

1. **Admin assignment and Admin password reset need `Identity.Roles.AssignPermissions`.** The HR role can still assign Manager, Employee, Storekeeper and similar roles.
2. **Role and override changes bump the affected users' security stamps.** Those users must sign in again, the same as revoking access does today.
3. **HR-L1: publish the four lifecycle events through the outbox**, as the plan says. They have no consumers for now.
4. **Discarding a draft distribution, return or adjustment is a status change to `Cancelled`, never a delete** (BR-007).
5. **Paging must not break or truncate the web.** Where a list returns a bare array today:
   - keep the array;
   - add optional `page`/`pageSize` (maximum 500) and an `X-Total-Count` header;
   - with no `page` sent, keep returning the full list, as today.

   Lists that are already paged stay as they are. Making paging mandatory comes after the web adopts it, as a recorded web follow-up.
6. **Kitchen reservations (KIT-M1/M2) reject; they never demote.** This keeps the S1 rule.

## Owner actions carried from earlier

- Set `AMS_API_REPO` to `https://github.com/lotfi029/association_api` in the cloud environment.
- Commit and push `design/v2` and `docs/DESIGN-V2-PLAN.md` to web `master`.
