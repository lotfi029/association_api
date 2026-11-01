# FAM-A6 plan: the Finance members lookup, the family number on sponsorships, and the catalog label

**Repo:** `association_api` · **Branch:** `claude/relaxed-gates-rnwsiy` · **PR:** #34 (stays a draft)
**Base:** `48d1c31` (FAM-A5) · **One session, one commit**
**Unblocks:** web FAM-W4 (D1–D3). Then the coupled release of API #34 + web #21.

> Copied in at FAM-A6 from the owner's plan. Two corrections from the Step 0 reconnaissance (PROGRESS `## FAM-A6`):
> the AMS0002 pragma and allow-list entry the plan names don't exist for `GetMembersAsync` (`FamilyMember` is not a
> watched type), so the new read carries none either; and the catalog has no Arabic **entity** label - D3 was applied
> as per-permission `labelAr` renames only (owner's answer).

## 1. Why

| Gap | Today | Effect on the web |
|---|---|---|
| **D1** | A family's members are only readable through `GET /api/beneficiaries/{id}/members` (`Inventory.Beneficiaries.View`) | The Accountant and the FinanceManager create sponsorships but can't choose «الفرد المكفول». W3 shipped a degraded read-only mode |
| **D2** | `SponsorshipSummary` / `SponsorshipDetail` carry `BeneficiaryNameAr` but no `BEN_` number | The sponsorship rows can't show «أسرة BEN_x — …» |
| **D3** | The catalog shows «مستفيد» for the two family permissions (`Restructure`, `Members.Health`) | The web overrides the label locally. The source is wrong |

## 2. What the code has now (read from `48d1c31`)

- **The pickers:** `FinanceLookupAndSettingEndpoints.cs` maps `/api/finance/lookups/*`. `/beneficiaries` is gated `RequireAnyPermission(Finance.Transactions.View, Finance.Sponsorships.View)`, and its handler is `GetFinanceBeneficiaryLookupQuery` (in `Finance.Application/Features/Lookups/`).
- **The sponsorship gates:** `POST /api/finance/sponsorships` and `PUT /{id}` use `Finance.Sponsorships.Manage`. The reads use `Finance.Sponsorships.View`.
- **`IBeneficiaryDirectory`** has:
  - `GetAsync(ids)` → `BeneficiaryRef(Id, Number, FullNameAr, IsActive, CaseTypeIds)`;
  - `SearchAsync`;
  - `GetMembersAsync(memberIds)` → `FamilyMemberRef(Id, Number, FullNameAr, FamilyId, RelationAr, IsActive, IsOrphan)`, any status, no health data;
  - `ResolveSurvivingFamilyAsync`.

  **No method lists a family's members.**
- **`SponsorshipReadModel`** already calls `beneficiaries.GetAsync(...)` for the names. `BeneficiaryRef.Number` is right there. It's just not projected.
- **`SponsorshipDetail`** ends with `IReadOnlyList<SponsorshipHistoryItem>? History = null`.

## 3. Decisions

| # | Decision | Why |
|---|---|---|
| **A6-1** | **Gate the members lookup on `Finance.Sponsorships.Manage` only.** | It's the gate of the only form that uses it (create and update). Member names, especially orphans', are more personal than the family picker, so it isn't opened to `Transactions.View` or `Sponsorships.View`. |
| **A6-2** | **Add `IBeneficiaryDirectory.GetFamilyMembersAsync(Guid familyId, bool activeOnly, CancellationToken)`** returning `IReadOnlyList<FamilyMemberRef>`. | `GetMembersAsync` takes member ids, and Finance doesn't know them. This is a new org-wide read like the others: a per-method AMS0002 pragma, named in the analyzer's allow-list and doc comment. |
| **A6-3** | **The response:** `FinanceFamilyMemberLookupItem(Guid Id, string Number, string FullNameAr, string RelationAr, bool IsOrphan)`, ordered orphans first, then by `Number`. **No** national ID, gender, age or health. | It's the minimum the select needs (D1 in `FAM-W-IMPLEMENTATION-REVIEW.md`). `FamilyMemberRef` already carries no health data. |
| **A6-4** | **Unknown family → 404** (the existing Finance "beneficiary not found" error the sponsorship create uses; reuse it, never add a new code). **Inactive or merged family → `[]`.** | The form's family picker only offers active families. A stale id mustn't break the form. |
| **A6-5** | **Append `string BeneficiaryNumber` to `SponsorshipSummary`**, after `Member`. **Append `string? BeneficiaryNumber = null` to `SponsorshipDetail`**, after `History`. | It's additive and never reorders, which is the repo's DTO rule. It comes from the same `GetAsync` batch, so there's no extra query. |
| **A6-6** | **Leave the dashboard and report rows that name a family alone** unless they already build from `SponsorshipSummary`. | Keeps the scope to D2. List the places you skipped in PROGRESS. |
| **A6-7** | **The catalog label:** find where the permission catalog gets `labelAr` for the entity that groups `Inventory.Beneficiaries.Restructure` / `.Members.Health`, and set it to «أفراد الأسرة». Change every other «مستفيد» label in the catalog that now means the family to «الأسرة/الأسر». | The source should be right, and the web override goes away in W4. The catalog **count stays 203**: only labels change, never permission strings. |

## 4. Changes

### 4.1 Beneficiaries.Contracts and Beneficiaries.Infrastructure
1. In `IBeneficiaryDirectory.cs`, add the `GetFamilyMembersAsync(Guid familyId, bool activeOnly, CancellationToken ct = default)` signature. Its doc comment says: "FAM-A6: one family's members for Finance's sponsorship form. `activeOnly` = `Status == Active`. No health data. Org-wide."
2. In `BeneficiaryDirectory.cs`, implement it:
   - `db.FamilyMembers.AsNoTracking().Where(m => m.FamilyId == familyId && (!activeOnly || m.Status == MemberStatus.Active))`;
   - select only the `FamilyMemberRef` columns (the same projection as `GetMembersAsync`; extract a shared private projection rather than copying it);
   - `RelationAr` through `FamilyLabels.RelationAr`.
3. Add the AMS0002 pragma and allow-list entry, exactly as `GetMembersAsync` has them.

### 4.2 Finance
4. In `Finance.Contracts/Lookups/…`, add `GetFinanceFamilyMembersLookupQuery(Guid FamilyId) : IQuery<IReadOnlyList<FinanceFamilyMemberLookupItem>>` and the item record (A6-3).
5. Add the handler to `Finance.Application/Features/Lookups/` (next to the beneficiary lookup):
   - `beneficiaries.GetAsync([familyId])`: empty → 404 (A6-4), and `!IsActive` → `[]`;
   - otherwise `GetFamilyMembersAsync(familyId, activeOnly: true)`;
   - map the items and order them `IsOrphan desc, Number`.
6. In `FinanceLookupAndSettingEndpoints.cs`, map:
   - `lookups.MapGet("/beneficiaries/{familyId:guid}/members", …)`;
   - `.RequirePermission(FinancePermissions.Sponsorships.Manage)`;
   - a comment citing FAM-A6 and A6-1.
7. In `SponsorshipContracts.cs`, append `BeneficiaryNumber` as A6-5 describes.
8. In `GetSponsorships.cs`, update `SponsorshipReadModel`:
   - turn the `beneficiaryNames` dictionary into `beneficiaryRefs` (`Id → BeneficiaryRef`);
   - project `FullNameAr` and `Number`;
   - make `GetSponsorshipHandler` pass the number through `summary`.
9. Fix every other constructor of `SponsorshipSummary` / `SponsorshipDetail` (tests, reports, the dashboard) so the build stays `-warnaserror` clean.

### 4.3 Catalog label
10. Grep the catalog's label source (`PermissionCatalog`, `*Labels*`, `labelAr`, resx) for «مستفيد» and «المستفيدين»:
    - set the entity of the two family permissions to «أفراد الأسرة»;
    - classify the rest using web W0's rename list: if it means the family → «الأسرة/الأسر»; if it's a person in another sense, keep it.
    - Record each change as old → new in PROGRESS.
11. If the label lives in resx, update both ar and en (en: "Family members"). `check-resx` must report 0 missing.

## 5. Proofs (add to `fam` as A6.x)

| # | Proof | Expected |
|---|---|---|
| A6.1 | The Accountant GETs `/api/finance/lookups/beneficiaries/{familyId}/members` on a family with an orphan daughter, a son and a deceased member | 200; active members only (the deceased one is absent); the orphan first; the keys are exactly `id, number, fullNameAr, relationAr, isOrphan` |
| A6.2 | The FinanceManager does the same | 200, the same rows |
| A6.3 | The same Accountant GETs `/api/beneficiaries/{id}/members` | **403 still** (no widening) |
| A6.4 | A role without `Finance.Sponsorships.Manage` (the Storekeeper; and a `Sponsorships.View`-only role if the seed has one) calls the lookup | 403 |
| A6.5 | A merged family and an inactive family | `[]` |
| A6.6 | An unknown guid | 404, using the existing code (quote it) |
| A6.7 | `GET /api/finance/sponsorships` row and `GET /api/finance/sponsorships/{id}` | both carry `beneficiaryNumber` = the family's `BEN_` number |
| A6.8 | `GET /api/permissions/catalog` | count 203; the two family permissions' entity label is «أفراد الأسرة»; quote every renamed label |
| A6.9 | The Accountant creates a sponsorship with `memberId` from A6.1 | 201, and the detail shows `member` + `beneficiaryNumber` |

Also re-run `fam` (all), `bs`, `fin5`, `fin1` and `rv3`, and quote them.

## 6. Gates
`dotnet build -warnaserror`, format-check, `check-resx` (0 missing), `check-ledgers`, `check-readiness-lock`, no pending model changes (**this session needs no migration**: if `dotnet ef migrations has-pending-model-changes` reports a change, stop), then CI on the pushed commit.

## 7. Out of scope
- **Web changes:** those are FAM-W4.
- **Widening `/api/beneficiaries/*` for Finance roles.**
- **A members filter on the sponsorship list:** `?memberId=` already exists.
- **Dashboards and reports** that don't build from `SponsorshipSummary` (A6-6).

## 8. Risks

| Risk | Mitigation |
|---|---|
| AMS0002 rejects a new cross-module read | Same pragma and allow-list pattern as `GetMembersAsync`; the build proves it |
| A positional record change breaks callers | Append only; fix every constructor; `-warnaserror` |
| A label rename touches a permission *string* | Only `labelAr` changes; A6.8 checks the count and strings stay 203 |
| The Accountant/FinanceManager don't actually hold `Sponsorships.Manage` in the seed | Step 0 checks the role claims. If not, stop and report (no seed changes in this session) |

---

## Claude Code prompt: FAM-A6

```
FAM-A6 — read docs/FAM-A6-PLAN.md (copy it in from the project if it's missing) and implement it as ONE session and
ONE commit on claude/relaxed-gates-rnwsiy. PR #34 stays a draft. Never merge, never push master, never mark the PR
ready, never widen a permission, never change ../association_web, never save credentials to a file (the proof
password comes from the environment only). Stop and report on a red gate you can't fix within this scope, or if the
plan doesn't match the code.

Step 0 — reconnaissance (write it in PROGRESS ## FAM-A6 before any code):
- Quote the gates of POST/PUT /api/finance/sponsorships and of /api/finance/lookups/beneficiaries.
- From the seeded role claims, list which roles hold Finance.Sponsorships.Manage. The Accountant and the FinanceManager
  must hold it; if not, STOP and report.
- Quote IBeneficiaryDirectory's members methods and the AMS0002 allow-list entry for GetMembersAsync.
- Find the "beneficiary not found" error the sponsorship create returns for an unknown family, and quote its code.
- Find the permission catalog's labelAr source; list every «مستفيد/المستفيدين» label with your classification
  (family → rename, other → keep).

Implement plan §4 exactly:
- IBeneficiaryDirectory.GetFamilyMembersAsync(familyId, activeOnly) with a shared projection, the AMS0002 pragma and
  the allow-list entry.
- GET /api/finance/lookups/beneficiaries/{familyId}/members, gated Finance.Sponsorships.Manage:
  - returns active members only, as {id, number, fullNameAr, relationAr, isOrphan}, orphans first, then by number;
  - an unknown family → 404 with the existing code; an inactive or merged family → [].
- BeneficiaryNumber appended to SponsorshipSummary (after Member) and to SponsorshipDetail (after History, default
  null), filled from the same GetAsync batch. Fix every constructor; never reorder.
- The catalog labels: the family permissions' entity becomes «أفراد الأسرة»; every family-meaning «مستفيد» becomes
  «الأسرة/الأسر»; resx ar + en if it lives there. Permission strings and the count (203) are unchanged.

Proofs A6.1–A6.9 from plan §5 (add them to the fam runner as A6.x), then re-run fam, bs, fin5, fin1 and rv3, and quote
every count.

Gates: build -warnaserror, format-check, check-resx (0 missing), check-ledgers, check-readiness-lock, and no pending
model changes (no migration in this session).

PROGRESS ## FAM-A6 with the web hand-off for FAM-W4:
- the route, its gate and the exact JSON shape (with a sample);
- the beneficiaryNumber field names in the list and the detail;
- every label change, old → new.

Commit "FAM-A6: finance members lookup, beneficiaryNumber on sponsorships, family catalog labels", push the branch,
and report the CI result for the commit.
```
