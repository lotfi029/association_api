# RVF run state — fixing the Beneficiaries / Sponsorships / Inventory review

Source: the review «مراجعة: المستفيدون والكفالات والمخزون» (2026-11-12) and the approved plan (RVF, phases 0-6). Owner
answers: FEFO as of today; a reversal cancels the balance credits it would leave unfunded; all four business-rule gaps;
verify every unchecked item before fixing it.

## Deviations from the plan

| # | Plan said | Done | Why |
|---|---|---|---|
| D-1 | Restart `claude/festive-mayer-tn3amq` from `origin/master` | Stacked on the branch as it is | It still holds the open follow-up PRs (API #44, web #31); a restart would discard them. |
| D-2 | Phase 0 verifies every unchecked item first, then fixes | Each item is verified when its phase reaches it, and recorded here | The code is read once, at the point of fixing; the verdict is written before the fix. |
| D-3 | Arrears turn the status pill «متأخر» | `Status` keeps its current-month meaning; a new `Arrears` field (row, dashboard) and the sponsors list's `LateEarlierMonths` / `TotalDue` / `IsLate` carry them | Changing `Status` would change the meaning of an existing contract field the web already maps. |
| D-4 | The H4 proof uses a scratch copy | It inserts one Open installment on a KPROOF monthly sponsorship in the dev database | Smaller; KPROOF data, kept (BR-007). The `bs` SQL twins were updated to count legacy rows only, matching the fix. |

## Verdicts — Phase 1 (sponsorships)

| Item | Verdict | Fix |
|---|---|---|
| H1 sponsors list counts monthly twice | CONFIRMED (live: 2 / 2,400 for one 1,200 sponsorship) | `SponsorsList`: legacy commitments `Model == Legacy` |
| H2 reversal after «خصم من الرصيد» leaves a negative balance | CONFIRMED (code) | Approval of the reversal cancels the newest Balance credits until the org-wide balance is ≥ 0, note «أُلغي بعكس الدفعة …» (`SponsorPaymentReversal`); preview `GET /transactions/{id}/sponsor-reversal-impact`; column `SponsorMonthCredits.CancelReason` |
| H3 payment / balance race | CONFIRMED (code) | `SponsorLock` (tag 0x5350) taken first by record-payment, apply-balance, cancel-credit, the reversal approval and the trim |
| H4 converted rows still late | CONFIRMED in code; dev has no converted row with an Open installment | `SponsorshipOwed.Query` legacy only (covers R-S2, R-S4, aging, dues, overdue badge); `GetSponsorships` loads installments for legacy rows only |
| Supplier → Vendor with sponsorships | CONFIRMED (code) | `ISupplierUsageProbe` (Suppliers.Contracts), Finance implementation; 409 `Supplier.HasSponsorships`; validator messages Arabic |
| Balance scoped by fund, credits in any fund | CONFIRMED (code: credits filtered by the caller's funds) | «خصم من الرصيد» checks the org-wide balance too |
| Back-dated pause / cancel / end / amend strand credits | CONFIRMED (code) | `SponsorCreditTrim` after amend, pause, end, cancel: excess credits cancelled newest first, note names the sponsorship |
| `CancelMonthly` with 0001-01 → 500 | NOT REPRODUCED as a 500 (the domain refuses a month before the start); a month outside 2000-2100 is now a 400 anyway | validators on cancel / complete |
| Monthly Draft activation skips party checks | CONFIRMED (code) | party check moved before the monthly branch |
| Unbounded `SponsorMonthData` / O(n²) `SponsorsList` | PARTLY: the O(n²) is `SponsorIds` recomputed per row - CONFIRMED and fixed (cached set). The loads are one fixed set of queries (S7 proof) - NOT-A-BUG for this release's scale |
| `model: 2.5` → 500, lock before scope check, dashboard out-of-scope fundId | LOW - checked in Phase 6 with the other lows |
| Gap: arrears carry-forward | DONE | `SponsorMonthRules.Arrears`, `SponsorMonthData.Arrears`; month row, dashboard (`Arrears`, `SponsorsWithArrears`), sponsors list |

Proofs: `scripts/kproof/proofs/rvf.mjs` 1.1-1.8 (8/8). Regression: `spm` 17/17, `fin5` 12/12, `fin9` 9/9, `bs` 46/46
after its twins were aligned (A9.5/A9.6 counted monthly rows' installments; A4.3 expected six probes - LR added a seventh).
`rd2` 1 (lending facet) and 10 (needs ≥ 2,000 families; dev has 884) fail - checked against the base build in Phase 6.

## Verdicts — Phase 2 (beneficiaries)

| Item | Verdict | Fix |
|---|---|---|
| H5 a linked need line can be hard-deleted | CONFIRMED (dev: 3 lendings already point at deleted lines - `tools/proofs/need-line-orphans.sql` lists them; no repair, BR-007) | `INeedLineUsageProbe` (Beneficiaries.Contracts), Finance (sponsorships) + Inventory (lendings); delete → 409 `NeedLine.Linked` naming the documents |
| H6 need-links leaks medical lines | CONFIRMED (live as `kproof.benviewer`) | `/lendings/need-links` filters `SensitiveNeeds.LineIds` without Members.Health; `SensitiveNeeds` moved to Infrastructure (one rule) |
| UpdateFamily lock order | CONFIRMED (code) | family key first in UpdateFamily, SetFamilyActive, ChangeFamilyStatus, AddBeneficiary, UpdateBeneficiary (family → national-id order) |
| AddBeneficiary to a family being merged | CONFIRMED (code) | the family key is taken before `MergedIntoId` is read |
| Need document upload → 500 | CONFIRMED (code) | validator (note 300, title 150, file name 260); an unparsable date is 400 `NeedDocument.DateInvalid`; `NeedDocument.Create` returns `Result` |
| Documents left on the old need when a reopened line moves | CONFIRMED (code) | the line's own documents move with it |
| Attachment delete cascades a need document unaudited | CONFIRMED (code: FK cascade) | removed as a tracked delete first |
| Last-line delete leaves files on disk | CONFIRMED (code) | the command returns the paths; the endpoint deletes the files after commit |
| Waiting list has no default page | NOT-A-BUG - RV6's optional paging: no `page` = the whole list, by design |
| Restructure probe N+1 | LOW, NOT FIXED - one probe call per moved person; a move is a handful of people |
| Split skips the governorate rule | LOW, NOT FIXED - the new family keeps the source's address; recorded |
| Net-income filters use stored totals with medical lines | NOT-A-BUG under D-9 (counts and costs may include hidden lines; text never) |
| Inventory person probe skipped inactive entries | CONFIRMED (code) | counts every entry; discarded drafts reported with the cancelled share |
| Gap: need-line status vs other modules | DONE | Fulfilled / Cancelled refused while a running sponsorship or lending names the line (409 `NeedLine.HasLiveUsage`); «مكفول» takes back the waiting mark the line set (only when the person's / family's reason is that line's) |
| `IsSponsorable` switched off on a used root | CONFIRMED | joins the used-root rule lock (409 `NeedCategory.RulesLocked`) |
| Merge leaves the family's own open needs on the source | CONFIRMED | `CaseDataLifecycle.MergeFamilyNeedsAsync`: they move to the target (into its open need of the same root when one exists) |
| Housing / research first-save race | CONFIRMED (code) | family key first |

Proofs: `rvf` 2.1-2.7. Regression: `fam` 36/36, `fc2` 8/8, `fc3` 9/9, `fcfix1` 8/8, `fcfix2` 9/9, `ex1` 7/7, `bs` 46/46, `spm`
17/17 (proof 11 now ends its two sponsorships before cancelling the line - the new gap rule). `fc1` 1.5/1.9 fail as recorded
in CLAUDE.md (they need rows created before FamilyRenameV1).

## Verdicts — Phases 3-4 (inventory)

Deviation D-5: Phases 3 and 4 are one commit - they share the error classes, the warehouse rule and the proofs.

| Item | Verdict | Fix |
|---|---|---|
| Family issue FEFO by posting date | CONFIRMED; owner answer: today | `StockEntryAllocation.AsOf` - today for every issue and transfer, MinValue for a Loss |
| Stray party ids | CONFIRMED (code; existing data clean) | `ValidateHeader` refuses a party the purpose does not use (400 `StockEntry.PartyNotAllowed`) |
| Writes into an inactive warehouse | CONFIRMED (code) | `WarehouseActiveRule` (409 `Warehouse.Inactive`): stock entry submit (both sides), receive, count submit, lending create / add item / hand over / return / found / register / opening loan, retirement create, PO create and header change |
| Submit / update / delete without the entry lock | CONFIRMED (code) | `StockEntryMovements.LockAsync` first in all three |
| Count second confirmer: creator only, one sum across units | CONFIRMED (code) | `StockCountItems.EnteredByEmployeeId` (migration `RVFCountEnteredBy`); the creator AND whoever entered quantities are blocked; any line over the threshold counts |
| Opening count never sets the default unit | CONFIRMED (code) | `SetDefaultUnitIfMissing` on a counted opening row |
| Per-line N+1 in the line rules | LOW, NOT FIXED - ≤ 500 lines, two small queries each; measured not needed at this scale |
| Generated batch number can match a migrated receipt's | CONFIRMED (code) | the number's letters kept (`IN…` vs `RCV…`) |
| Opening batch number from the id's first 4 characters | CONFIRMED (v7 timestamp) | the id's random tail (8 characters) |
| Kitchen-return receive skipped the fraction check | CONFIRMED | the check runs for every receive |
| Serials on a non-lendable line unbounded | CONFIRMED | refused on a plain line (`StockEntry.SerialCountMismatch`) |
| Allocation preview mixed units | CONFIRMED | no unit = the item's default unit, as submit does |
| PO-linked line for an item not on the PO | CONFIRMED (silently ignored) | 400 `StockEntry.ProductNotOnPurchaseOrder`; over-receipt stays allowed (a donor can give more) |
| Kitchen return inbox handler throws | NOT-A-BUG after RV2 - a throwing row is recorded per row with backoff and never blocks the sweep |
| Gap: kitchen-return shortfall | DONE | the automatic Loss (no movement) of a short transfer now also records a short kitchen return |
| Gap: season on a transfer into a kitchen store | DONE | `StockEntryDraft.SeasonAsync` stamps the store's active season |
| Gap: unlinked family return cap | DONE | per (family, product, unit): issued − returned; the family's issues locked in id order first |
| Warehouse deactivation unguarded | CONFIRMED | 409 `Warehouse.HasOpenItems` (`WarehouseKitchenLink.HasOpenItemsAsync`: stock, open entries / counts / POs, units, open lendings, pending retirements) |
| Contribution kind rename dropped; last routing kind | CONFIRMED (closes the N3 OPEN row) | `ContributionKind.Rename`; 409 `ContributionKind.LastRouting` |
| ExpiryAlertJob unbounded + N+1 | CONFIRMED | one query: in the window, not notified, with stock |
| LowStockJob one query per level | CONFIRMED | one grouped sum |
| Lendable toggle creates units in kitchen stores, no cap | CONFIRMED | 409 `Product.LendableKitchenStoreStock`; 409 `Product.LendableTooManyUnits` over 500 |
| Lending update / register lengths → 500 | CONFIRMED | receiver national id 20, phone 30; each serial 1-100 |
| English messages | CONFIRMED | `GetEmployeeNames`, warehouse type, 413 «حجم الملف أكبر من المسموح» (title `File.TooLarge`) |
| `PledgeAttachmentId` shown when the pledge is hidden | CONFIRMED | null with the pledge |
| New item into an inactive category / unit | CONFIRMED | create needs active ones; an edit may keep the item's current inactive one |
| PO send doesn't re-check the supplier | CONFIRMED | `Send` re-checks |
| Warehouse lists don't validate `kind` | CONFIRMED | validators on both |
| Keeper existence | CONFIRMED | 404 `Warehouse.KeeperEmployeeNotFound` (active employee via `IEmployeeDirectory`) |
| Unused settings, dead retirement branch, batch trace by an untracked number | LOW, NOT FIXED - recorded; no behaviour depends on them |

Proofs: `rvf` 3.1-3.6, 4.1-4.7. Regression (Phase 3 build): `inv2` 3/3, `uom` 8/8, `cat` 6/6, `rv3` 9/9, `ks1` 8/8, `ks2` 6/6,
`se1` 5/5, `se2` 5/5.

## Verdicts — Phase 5 (web; the API parts are in the API commits)

| Item | Verdict | Fix |
|---|---|---|
| H7 sponsor page needs `Suppliers.View` | CONFIRMED | route, IA tab and the in-page link accept `Suppliers.View` OR `Finance.Sponsorships.View` |
| H8 `resource.value()` throws in the error state | CONFIRMED (app-wide, 146 files) | `util/safe-resource.ts` wrappers; `scripts/resource-gate.sh` in CI |
| Ledger shows Latin transaction types | CONFIRMED | one `stockTransactionType` table (11 values) in `util/enum-labels.ts` |
| Suppliers list N+1 | CONFIRMED | API `SupplierSummary.CatalogueCount` (null without SupplierProducts.View); one list read |
| Report names fall back to ids | CONFIRMED | helpers return «—»; reports resolve products / warehouses / suppliers / families |
| Unit / product dialogs call `invalidateAll()` | CONFIRMED | narrow `invalidateUnits` / `invalidateCategories` / `invalidateProducts` |
| Sponsorships list ignores the header fund | CONFIRMED | API `fundId` filter (`GetSponsorshipsQuery.FundId`); the page passes `fundIdParam()` |
| Hand-added PO / kitchen line in another unit | CONFIRMED | `setProduct` locks the line to the default unit on a PO-linked or Kitchen / KitchenReturn entry |
| Receive dialog fractions by the item, totals mixing units | CONFIRMED | per line's unit; totals per unit |
| Kitchen store offered for a family return | CONFIRMED | left out of the form and the quick-start window |
| Form buttons ignore `allowedActions` | CONFIRMED | delete / submit gated on the loaded entry's actions |
| Kitchen requests show product ids | CONFIRMED | `resolveProducts` for the rows |
| Kitchen-store stock has no unit column | CONFIRMED | added |
| List filters lost on return (families, sponsors, waiting) | CONFIRMED | `util/list-state.ts` (sessionStorage) |
| Family tabs with no error state (members, needs, lendings) | CONFIRMED | error line + «إعادة المحاولة» |
| Hidden medical count | NOT-A-BUG | `TotalNeedsCount` excludes cancelled needs, as the tab does; a Deceased / Left person's need shown but not counted only lowers the figure (`Math.max(0)`) |
| Transfer targets differ by role | NOT-A-BUG | the target list is every active warehouse the caller can see; the API refuses one it can't operate (S7) |
| Lows: view `loadNo` guard, count duplicate message unit, retirement / units paging, grace reset, sponsor page id reset, dashboard paging URL, presets, payment dialog text, chips roving tabindex | LOW, NOT FIXED - recorded; none loses data or blocks a task |
| Arrears and the reversal warning on screen | DONE | dashboard / sponsor KPIs; the reversal form lists the credits it will cancel |

## Phase 6 — proofs

- `rvf` against the UNFIXED API (`4cf53fe`, worktree on :5281, same database): **27 of 28 fail**, as required. 4.7 (an
  unknown warehouse `kind` → 400) already passed there - the old code rejected the value through the enum binder; the
  validator is kept as the explicit rule, and 4.7 stays as a guard.
- `rvf` on the fix: 28/28; `spm` 17/17.
- `rd2` 1 (lending facet) and 10 (fewer than 2,000 families) fail on the base build too - pre-existing, data-dependent.
- Live: `/api/finance/sponsorships` 567 rows, `?fundId=<one fund>` 8 (all that fund), an unknown fund 0.
