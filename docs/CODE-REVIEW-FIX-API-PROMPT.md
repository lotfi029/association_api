# Claude Code prompt: CR-API, the code-review fixes (association_api, one session)

Paste everything below the line into a cloud session on **association_api**. Use a fresh DB if the admin login fails, as R2-FIX-2 did. Start in **plan mode**.

---

You are fixing the API findings of `docs/CODE-REVIEW-2026-10.md`, sections 1–3, for every ID that lives in the API.

**Branch:** `cr-api` from `origin/master` @ `f8110ac` or later.

**Read first:**
- the review;
- CLAUDE.md, for each module you touch;
- the PROGRESS sections the findings cite.

**Every finding was traced in the code, not run.** First reproduce it, or confirm it by reading the code, and quote file:line. If a finding turns out wrong, say so with evidence and skip it. **Never "fix" a correct behaviour.**

## Owner decisions (defaults; the owner may change them before the run)

- **HR-2:** yes. Revoke, terminate and deny call `PrivilegeGuard.EnsureTargetWithinActorAsync`.
- **AUTH-3:** a grace window of 10 s. Reusing a token revoked **by rotation** within 10 s returns its successor's pair. Reuse after that, of a rotation-revoked token, revokes the family **and** bumps the security stamp. Replaying a token revoked by logout or password change is just a 401, with no family revoke.
- **KIT-3:** store `YieldServings` and `ShelfLifeHours` on the production order at creation, and use them at produce. This needs a migration (see «Migrations» below).
- **KIT-9:** a soft remove. `KitchenStaff.RemovedOn` (+ `IsActive`), filtered in `KitchenContext.LoadStaffedKitchenIds`; no hard delete. It goes in the Kitchen `CrApi1` migration.
- **FIN-7:** scope the counterpart account names with `ApplyFundScope`. An out-of-scope name shows «حساب في صندوق آخر».

## Steps (one commit each `CR-API-n: …`, pushed)

| Step | IDs | Notes |
|---|---|---|
| **1: Auth** | AUTH-1…6 | **AUTH-1:** an atomic SQL increment + lockout, or a retry on `ConcurrencyFailure`; a correct password never returns 409. **AUTH-2:** a marker row, the `InventoryRoleSeeder` pattern; existing roles keep their current claims. **AUTH-5:** keep the claims format the web reads. If the token change would break the web, keep the claims and record the header size as a known gap, without changing the format. **AUTH-6:** allow `POST /api/auth/revoke`. |
| **2: Inventory / Suppliers / HR** | INV-1…9, HR-1, HR-2 | **INV-1** confirm uses today, as CLAUDE.md says. **INV-2:** record line authors (`CreatedByEmployeeId` on the line, or a header `LastEditedBy`) and refuse a confirmer who wrote any line. **INV-3:** `IsVendor` captured at confirm (a column in the Inventory `CrApi1` migration), or block type changes once a receipt exists. Pick the column, and record it. **INV-4:** `PrecisionScale(18,3)` on every quantity input. **HR-1:** one advisory lock key for "last AssignPermissions holder", in all 5 handlers. |
| **3: Kitchen** | KIT-1…9 | **KIT-1** first: the lock goes in `CloseSeasonHandler` before the blockers, and is removed from the query. **KIT-2:** block on confirmed returns that have no Inventory receipt yet. **KIT-4:** `AND "RemainingQty" > 0` on both locks. **KIT-5:** upper bounds, with Arabic messages. |
| **4: Finance** | FIN-1…7, FILE-1, FILE-2 | **FIN-1:** the status re-check under the sponsorship lock at approval; no auto-complete while another payment is pending; the `RecordSponsorshipPayment` status check moves under the lock. **FIN-2:** `LastEditedBy` on draft edits; the self-approval rule blocks the creator, the submitter **and** the last editor; `/approvals` and `/loans/pending` `canApprove` follow the same rule. **FIN-3:** lock the purchase document in `CreateAsset`, and re-check R5 at reversal approval. **FIN-6:** filter and page in SQL; the response shape is unchanged. |
| **5: Building blocks** | BB-1 | When `page` is null, apply a hard cap (`MaxExportPageSize`) and set `X-Total-Count`. List the 24 endpoints and confirm none of the web's "load all" calls relies on more rows than the cap. |

## Migrations

- At most one migration per context, each named `CrApi1`: Kitchen (KIT-3, KIT-9), Inventory (INV-2 if it needs a column, INV-3) and Finance (FIN-2 `LastEditedBy`).
- Run `pg_dump` before applying them.
- List each migration's contents in PROGRESS.

## Proofs (attempt the forbidden thing; quote the status, the code and psql)

- **Every ID gets one proof** in a new `scripts/kproof/proofs/cr1.mjs`, or as an extension of the module's existing proof file.
- **Concurrency IDs** (AUTH-1, HR-1, KIT-1, FIN-1 race, FIN-3) get a parallel proof (`Promise.all`). Quote the invariant afterwards: the lockout count, a permission holder still present, no open document in a closed season, no payment on a cancelled sponsorship.
- **Behaviour changes that older proofs assert:** update those proofs, and list each one with the reason. AUTH-3 and FIN-2 are likely to touch the `fin*` and auth proofs.

## Rules

- **Gates:**
  - build `-warnaserror`;
  - `scripts/format-check.sh`;
  - `has-pending-model-changes` ×7;
  - the balance, loan and sponsorship checks = 0 rows;
  - resx parity (every new code in ar + en);
  - the lock-order check;
  - the secret grep = 0;
  - no test projects.
- **The full suite** on dev (or fresh, if the dev admin is unknown) **and** on fresh, with every exit quoted.
- BR-007: no deletes of user data. Run `pg_dump` before the migration.
- **Never invent a business rule** beyond the owner decisions above; list every choice under «Decisions taken».
- **Git:** a draft PR into `master`. Never push or merge `master`.

## Final summary

- the commits and the PR;
- per ID: «fixed / skipped (why) / disputed (evidence)»;
- the proof table;
- the gates and counts;
- the migrations;
- the **web contract notes**: AUTH-3 refresh behaviour, AUTH-6, FIN-2 `canApprove`, BB-1 `X-Total-Count`, FIN-7 text.
