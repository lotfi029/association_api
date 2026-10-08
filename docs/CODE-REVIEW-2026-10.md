# Code review: association_api + association_web (whole codebase)

**Snapshot:**

| Repo | Ref | Size |
|---|---|---|
| association_api | `master` @ `f8110ac` (includes Finance R2, R2-FIX-1, R2-FIX-2, api-polish) | about 75k lines of C#, without migrations |
| association_web | `master` @ `bbc1ef4` (includes Finance R2W0–R2W9; R2W-FU is not in this snapshot) | about 49k lines of TS |

**Method:** six review passes run in parallel, one per area: API cross-cutting and auth, HR / Inventory / Suppliers / Beneficiaries, Kitchen, Finance, web core and data, web features. Every finding was traced in the code and given a concrete failure scenario. I re-read the top ones myself: INV-1, KIT-1, WEB-1 and WEB-2 are confirmed. Nothing was run.

**Not flagged on purpose:**
- the absence of unit-test projects (the proofs live in `scripts/kproof` and `e2e/cloud`);
- style;
- items already logged as open in earlier reviews (KIT-M3 unpaged lists, KIT-L8 except as noted).

## Verdict

**Both codebases are of high quality.** On the API side:
- every endpoint has a permission gate, enforced by an analyzer;
- fund, warehouse and kitchen scope are applied almost everywhere;
- stock and money changes are atomic conditional SQL, with locks in a fixed order and xmin tokens;
- the ledger is append-only and corrections go through reversal only;
- uploads, CORS and errors are hardened, and CSV exports guard against formula injection.

On the web side:
- routes are guarded with `canMatch`, and refresh runs single-flight;
- screens are lazy-loaded;
- dates are handled carefully (Cairo-local, no shifts).

**There is nothing Critical in money or stock.** The defects that matter sit at the edges:
- **session handling across browser tabs**, which is the only Critical (it logs users out of every session);
- **re-checks at approval or confirm time** that drifted from the create-time rules;
- **maker-checker identity**: who counts as the "maker";
- **a lock placed in the wrong handler**;
- **single-page reads where every row was needed.**

**Totals:** 1 Critical, 8 High, 20 Medium, 28 Low.

---

## 1. Fix first: Critical and High

| ID | Sev. | Where | Defect | Scenario | Fix |
|---|---|---|---|---|---|
| **WEB-1** | Critical | web `core/auth/token-store.ts:13` + API `Hr…/Auths/RefreshToken.cs:88` | Each tab reads the tokens once and never hears about another tab's refresh. The API then treats the old refresh token as stolen and revokes **every** session. | Two tabs whose access tokens expire together: tab A rotates the token, tab B sends the old one, and the user is logged out everywhere. | **Web:** listen to the `storage` event on `ams.auth.tokens`, re-read storage just before `/refresh`, and optionally use a Web Lock. **API:** see AUTH-3 (a grace window). |
| **WEB-2** | High | web `core/http/auth.interceptor.ts:87-96` | The `catchError` after `refresh() → switchMap(next(retried))` also catches errors from the **retried** request. | The token expires, the user saves a form, the refresh works, the retry returns 400/409 → the user is thrown out to `/login` and the form is lost. | Catch only the refresh's own failure; let the retried request's errors pass through. |
| **INV-1** | High | `Inventory…/Distribution/ConfirmDistribution.cs:208, :229` | The FEFO re-run and the expiry check use **the distribution's date**, not today. This contradicts CLAUDE.md, and add/update already use today. | A back-dated distribution (dated 09-28, confirmed 10-07) picks a batch that expired on 10-01 → expired goods go to beneficiaries. | Pass `OrganizationCalendar.Today(timeProvider)` to both. |
| **INV-2** | High | `Inventory…/Adjustments/ConfirmAdjustment.cs:82` | The maker-checker compares the confirmer only with the header's creator; nothing records who wrote each line. | B creates an empty draft, A adds a 500-unit write-off line and confirms it alone. | Record each line's author; refuse a confirmer who wrote any line (or who last edited the draft). |
| **KIT-1** | High | `Kitchen…/Seasons/CloseSeason.cs:39` vs `:77` | The RV4 row lock sits in the **GET** check handler, which has no transaction, so it does nothing. `CloseSeasonHandler` takes no lock. | A production order or distribution being created at the same moment slips past the close check → the season closes with an open document that can't be cancelled. | Call `KitchenRowLock.LockForUpdateAsync` in `CloseSeasonHandler` before `SeasonCloseCheckBuilder.BuildAsync`; remove it from the query. |
| **FIN-1** | High | `Finance…/Transactions/TransactionApproval.cs:102-119`, `Sponsorships/SponsorshipLedger.cs:112`, `SponsorshipPayments.cs:47` | Approving a sponsorship payment never re-checks the sponsorship's status, and auto-complete ignores other pending payments. | Two pending payments (1,000 + 500) against 1,000 remaining: approving A completes the sponsorship, approving B strands 500 as credit on a Completed sponsorship (breaks R7). In a race with Cancel, a payment lands on a Cancelled one. | Refuse the approval unless the status is Active/Suspended (409, under the sponsorship lock); skip auto-complete while other payments are pending. |
| **WEBF-1** | High | web `features/finance/loans/wizard/loan-wizard.ts:216` | `savedId` is set only after the GET that follows the POST. If the GET fails, «حفظ» is enabled again. | The POST works, the GET fails (network, or a role with Manage but not View) → a second click registers a **second loan**. | Set `savedId` straight after the POST; read the detail in its own try/catch (as `entry-form-drawer.ts:454` does). |
| **A11Y-1** | High | web `ui/table/table.html:134` | Desktop rows have only `(click)`: no tabindex, no Enter. | Keyboard and screen-reader users can't open any record from a list on screens wider than 900px. | `tabindex="0"` + `(keydown.enter)`, as the card layout already has. |
| **A11Y-2** | High | web `ui/drawer/drawer.ts:79`, `reason-dialog.ts:18`, `search-dialog.ts:31` | The drawer and dialogs have no `role="dialog"`, `aria-modal`, focus trap or focus return; the reason dialog has no Escape. | Focus stays behind the scrim; screen readers never announce the dialog. | CDK `cdkTrapFocus` (or `<dialog>`), `role` / `aria-modal` / `aria-labelledby`, and focus returned on close. |

## 2. Medium

### API

| ID | Where | Defect → Fix |
|---|---|---|
| AUTH-1 | `Hr…/Auths/Login.cs:109, :115` | Concurrent failed logins lose lockout increments: the `ConcurrencyStamp` conflict is returned as a failure and ignored. A burst of 10 parallel guesses counts as about 1. → Do the increment atomically in SQL (`UPDATE … +1 RETURNING`) or retry on `ConcurrencyFailure`; check the reset result. |
| AUTH-2 | `Hr…/Seeding/RoleClaimSeeder.cs:37, :106` | Every restart puts back role permissions an admin removed, with no audit entry. → Seed once behind a marker row, like `InventoryRoleSeeder`. |
| AUTH-3 | `Hr…/Auths/RefreshToken.cs:88` | Reuse detection fires for any revoked token, including logout and password-change revokes, with no grace window, and doesn't bump the stamp. An old token replayed after a password change keeps logging the user out; two tabs → global logout (WEB-1). → Revoke the family only when `ReplacedBy` is set; add a grace window of about 10 s that returns the successor; bump the stamp on real reuse. |
| INV-3 | `Inventory…/Receiving/VendorReceiptEvents.cs:51` + `Suppliers…/UpdateSupplier.cs:50` | Cancel re-reads the supplier's **current** type. Changing Vendor → Donor orphans the Finance expense. → Store `IsVendor` on the receipt at confirm, or block type changes once receipts exist. |
| INV-4 | all quantity validators (`AddDistributionItem.cs:25`, `StockReceiptItems.cs:23`, `TransferItems.cs:24`, `CreateNeed.cs:22`, …) | No limit to the 3 decimal places of `numeric(18,3)`, so stock and the ledger round apart (1.0005). → `PrecisionScale(18,3)` on every quantity input. |
| HR-1 | `RevokeEmployeeAccess.cs:64`, `ChangeEmployeeStatus.cs:83`, `DenyOverride.cs:64`, `ResetOverride.cs:73`, `ApplyOverrideBatch.cs:104` | The "last holder of AssignPermissions" check has no lock: two admins revoking each other at once → nobody can grant permissions any more. → An advisory lock on one fixed key before the check. |
| HR-2 | `RevokeEmployeeAccess.cs:72`, `ChangeEmployeeStatus.cs:92`, `DenyOverride.cs` | No `PrivilegeGuard.EnsureTargetWithinActorAsync`: an HR user can terminate or lock out an Admin (yet can't reset their password). → Apply the same target guard. *DenyOverride's comment calls this deliberate: owner to confirm.* |
| KIT-2 | `ConfirmMaterialReturn.cs:116` + `SeasonCloseCheckBuilder.cs:70` | Season close can pass while a confirmed return is still in the outbox (no Inventory receipt yet). → Block on confirmed returns that have no receipt yet, looked up by `SourceReturnId`. |
| KIT-3 | `ProduceProductionOrder.cs:208-210` + `UpdateMeal.cs:42` | Produce uses the meal's **current** yield and shelf life. Editing the yield 50 → 200 creates phantom servings and halves the cost. → Store yield and shelf life on the order at creation, or refuse edits while orders are open. |
| KIT-4 | `ConfirmMealDistribution.cs:98-106` (+ `ProduceProductionOrder.cs:107`) | The `FOR UPDATE` locks every batch ever made, including empty ones, so it grows without bound. → Add `AND "RemainingQty" > 0`. |
| FIN-2 | `TransactionApproval.cs:78-79`, `UpdateTransaction.cs:59` | Maker-checker on system drafts (`CreatedBy` null): B edits a vendor draft 1,000 → 10,000, C submits it, B approves it. → Store `LastEditedBy` and block creator, submitter and last editor alike (the FIN-F3 rule). |

### Web

| ID | Where | Defect → Fix |
|---|---|---|
| WEB-3 | `core/http/auth.interceptor.ts:52` | The 503 retry also resends POST/PUT/DELETE, so a proxy 503 after a commit creates a **duplicate document** (which BR-007 makes permanent). → Retry only GET/HEAD, or only the API's own stamp-read ProblemDetails. |
| WEB-4 | `data/finance/r2-params.ts:5` + every `params:{}` | A `+` in a query reaches the API as a space (`+2010…` search misses). → A custom `HttpParameterCodec` using `encodeURIComponent`. |
| WEB-5 | `data/finance/loan-setup.store.ts:14`, `category-kind.store.ts:14`; `MealBatchCache.clear()` | Root stores survive sign-out (the next user sees the previous user's lists); `inFlight` isn't cleared. → `reset()` called from `invalidateAll()`; clear `inFlight` or use a session generation number. |
| WEB-6 | `core/auth/refresh-coordinator.ts:49` | A refresh that finishes after sign-out saves the tokens again, so the session comes back. → Save only if the store still holds the token that was sent. |
| WEB-7 | `ui/drawer/drawer.ts:116` + `ui/entity-picker/entity-picker.ts:167` | Escape in a picker or dialog also closes the drawer, and unsaved edits are lost. → `stopPropagation()` in inner handlers; the drawer ignores `defaultPrevented`. |
| WEBF-2 | `kitchen-store/drawers/store-adjustment-drawer.ts:68`, `store-issue-drawer.ts:61` | Only the first 200 stock rows are read, so the count misses products and an issue drops lines. → Page until `totalCount`, through a shared `stockApi.listAll()`. |
| WEBF-3 | `kitchen/production/release/release-drawer.ts:231`, `kitchen-store/store-section.ts:97` | The same 200-row cut-off makes the release suggest buying stock the store already has; the store page leaves rows out. → The same helper. |
| WEBF-4 | `kitchen/seasons/season-drawer.ts:165`, `kitchen/production/drawer/meal-cost-panel.ts:102` | `Math.round(x*100) !== x*100` rejects 19.99, 4.35 and 1.15. → Use `isMoney()`. |
| WEBF-5 | `leaves/page/leaves-page.ts:80` | The leave list has no pager, so everything after the 50th request is invisible. → `ServerPaging` + `totalCount`; reset to page 0 on a filter change. |

## 3. Low (batch them)

**API**

- **AUTH-4** `ChangePassword.cs:51`: wrong current passwords don't count toward lockout.
- **AUTH-5** `JwtProvider.cs:48`: about 220 permission claims → about 9 KB tokens, at risk of nginx's 8 KB header limit. Server-side lookup, or a version claim.
- **AUTH-6** `TokenSessionRevalidation.cs:136`: a must-change-password user can't call `/auth/revoke` (logout).
- **BB-1** `PagedList.cs:46`: no `page` → the whole table is loaded (24 endpoints). Add a hard cap + `X-Total-Count`.
- **FILE-1** `EntryEndpoints.cs:98`, `TransactionEndpoints.cs:107`: a missing attachment → 500. Check it exists → 404.
- **FILE-2** `EntryFeatures.cs:684`: the loan write-off commits the file **before** the DB save, so a failed save leaves an orphan.
- **INV-5** `ConfirmStockReceipt`, `DispatchTransfer`, `ReceiveTransfer`, `ConfirmReturn`, `ConfirmAdjustment`: inactive warehouses and products still accept movements; deactivation doesn't check in-transit transfers.
- **INV-6** `SetMinimumStockLevel.cs` / `GetMinimumStockLevels.cs:20`: no warehouse scope.
- **INV-7** `LowStockJob.cs:89`: one query per row; one conflict drops the whole cycle.
- **INV-8** `ReceiveKitchenReturnReceipt.cs:66`: duplicate or null items aren't rejected (a null → 500).
- **INV-9** `StockReports.cs:185`: a trace by batch number returns an arbitrary batch (`"(none)"`, inactive duplicates).
- **KIT-5** `CreateProductionOrder.cs:22`, `CreateMeal/UpdateMeal`: no upper bounds → overflow 500s.
- **KIT-6** `PurchaseOrderCancelledHandler.cs:33-41`: reads before taking the readiness lock.
- **KIT-7** `MaterialsIssuedToKitchenHandler.cs:56-77`: no check that the issue's kitchen equals the request's kitchen.
- **KIT-8** `AssignKitchenStaff.cs:41-55`: the employee isn't checked to exist and be active.
- **KIT-9** `RemoveKitchenStaff.cs:37`: a hard delete (KIT-L8 is still open). Make it a soft remove, or record the BR-007 exception.
- **FIN-3** `AssetFeatures.cs:252-268` + `ReversalRules.cs:27`: asset create vs. purchase reversal race (R5). Lock the purchase document; re-check R5 at reversal approval.
- **FIN-4** `PayrollFeatures.cs:146-149, 299, 363, 389`: per-fund totals aren't checked against MaxAmount → 500.
- **FIN-5** `FinancialTransaction.cs:471`: `FlagNeedsReview` keeps the oldest text instead of the newest.
- **FIN-6** `GetTransactions.cs:80-87`: the approval queue loads every pending document into memory. Filter and page in SQL.
- **FIN-7** `LedgerReports.cs:178`, `OperationalReports.cs:259`: counterpart account names from other funds leak into the statement and register.

**Web**

- **WEB-8** `permission.guard.ts:9`: `authGuard` ignores an expired refresh token, causing a burst of 401s.
- **WEB-9** `util/csv.ts:25`: a duplicate CSV helper with no formula guard. Delete it and use `core/csv`.
- **WEBF-6** `leave-request-form.ts:74, 81`: 403s for ordinary employees (policy, summary).
- **WEBF-7** `home-page.ts:139, 149`: totals and "most recent" are taken from page 1 of 200.
- **WEBF-8** `entries-tab.html:83` / `.ts:220`: the inline reject can be clicked twice, and the reason is lost on failure.
- **WEBF-9** `collect-dialog.ts:139`: «حفظ» during the 300 ms debounce uses the old preview (display only).
- **WEBF-10** `collect-dialog.ts:103`: `pickBorrower()` has no error handling.

## 4. Owner decisions needed

1. **HR-2:** may an HR user without `AssignPermissions` terminate, lock or deny an **Admin**? I recommend no, with the same guard as reset-password.
2. **AUTH-3:** the grace window for a token reused right after rotation. I recommend 10 s, returning the successor token.
3. **KIT-3:** store the yield and shelf life on the order (recommended), or refuse meal edits while orders are open.
4. **KIT-9:** a soft remove for kitchen staff (recommended), or record the hard delete as a BR-007 exception.
5. **FIN-7:** scope the counterpart names (recommended), or record the leak as intended.

## 5. Next sessions

| Session | Repo | Scope | Prompt |
|---|---|---|---|
| **CR-API** | api | every API ID above, in 5 steps | `CODE-REVIEW-FIX-API-PROMPT.md` |
| **CR-WEB** | web | every web ID above, in 4 steps | `CODE-REVIEW-FIX-WEB-PROMPT.md` |

**Order:**
- Run CR-API's AUTH step and CR-WEB's session step together, because WEB-1 needs both sides. Otherwise the two sessions are independent.
- If R2W-FU hasn't run yet, run it **before** CR-WEB, because both touch finance screens.
