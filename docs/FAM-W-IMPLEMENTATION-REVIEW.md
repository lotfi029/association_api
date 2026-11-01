# Review: FAM-W1 … W3 (web «الأسر»), web PR #21 + API PR #34

**What I reviewed:** Claude Code's run report for W1–W3.

**What I could not review:** the code itself. This session has no GitHub access to `lotfi029/association_web`, and your local clone doesn't have branch `claude/relaxed-carson-6dc2pf` yet. The code review needs the diff exported (see "Code review" at the end). What follows is a review of the **report**: what was built, what was decided, and what is still missing before release.

---

## Verdict

**The work is good, but the release is not complete yet.**

W1 and W2 are done well. W3 shipped with **a degraded mode for the Accountant and FinanceManager**. The roles that actually create sponsorships can't choose «الفرد المكفول». Closing this gap needs **FAM-A6 (API) + FAM-W4 (web)**, plus two related items the report surfaced. Both prompts are below.

### What was done well
- **The V1 check came first.** The blocker was detected before W3, not discovered at the end.
- **No permission was widened and the API wasn't touched.** The Accountant's screen never makes the members call, so there are zero 403s.
- **V3:** links into other modules appear only when the user can open the target page (`canOpen`).
- **Real bugs found and fixed along the way:**
  - The family form rendered before its lookups loaded, briefly showing «بدون» for a held inactive priority. The form now waits for the lookups.
  - The settings rows overflowed at 390px. This was pre-existing, and the fix also covers the new lookup cards.
- **Pure, spec'd logic:** the relation prefill and the event summary. The payload is read as camelCase or PascalCase and never rendered raw.
- **Proofs:**
  - famw1 65/65, famw2 50/50, famw3 30/30;
  - w12 698/698 across every role, with 0 × 403 and no GUIDs on screen;
  - the old BS and sponsorship suites green;
  - CI `release` green;
  - the PR is mergeable and still a draft.
- **Honest records:** the bundle-budget warning and the `bsw0` calendar step are pre-existing and shown on master. The three e2e changes are justified.

### What deviates from the plan

| # | Item | Assessment |
|---|---|---|
| **D1** | W3 went ahead in a **degraded mode**, although V1/V5 said **STOP** on a missing API piece | **Acceptable as a temporary step:** nothing was worked around and no permission was widened. But the feature isn't complete for its main users, so **the release must wait for FAM-A6 + W4.** |
| **D2** | Sponsorship rows show «الأسرة — الفرد» **without the `BEN_` number**, because the Finance list doesn't return it | Add `beneficiaryNumber` to the sponsorship list and detail in FAM-A6 |
| **D3** | The catalog entity `Inventory.FamilyMembers` (the two new permissions) has the API `labelAr` «مستفيد». The web overrides the label, but the API source is still wrong | Fix the API label in FAM-A6 and drop the web override in W4 |
| **D4** | A **split** asks only for the new family's name and head. Address, phone, social status, case types, priority and income are copied silently | Plan §4.4 said the fields are «prefilled … and **editable in the wizard**». A son who marries and moves out usually has a **different address and phone**. W4 adds an optional «بيانات الأسرة الجديدة» step, prefilled and collapsible. |
| D5 | Merge-blocker links open the page and tab that resolves the blocker, not a list filtered to this family | Acceptable: no list takes a family filter in its URL today. Note it as a follow-up. |
| D6 | «أسر مدمجة» sits in the history tab | Fine |

---

## FAM-A6 — API prompt (`accosiation_api`, same branch `claude/relaxed-gates-rnwsiy`, PR #34)

```
FAM-A6 — two small API additions the web needs before the coupled release (docs/FAM-W-IMPLEMENTATION-REVIEW.md).
One commit on claude/relaxed-gates-rnwsiy; push; PR #34 stays draft; never merge.

1. Finance members lookup (closes web V1/D1):
   GET /api/finance/lookups/beneficiaries/{familyId}/members
   - Gate: the same permission(s) that create or update a sponsorship (quote them from SponsorshipEndpoints).
     Not Inventory.Beneficiaries.View.
   - Returns ACTIVE members only: [{id, number, fullNameAr, relationAr, isOrphan}], orphans first, then the number.
   - No health data and no national ID (the sponsorship form doesn't need them).
   - Read through IBeneficiaryDirectory. Add a "members of a family" method to the directory only if GetMembersAsync
     can't serve it, and keep it org-wide like the existing reads (per-method AMS0002 pragma + named in the list).
   - Missing family → 404 (the existing beneficiary NotFound code). A merged or inactive family → [] (the form's
     family picker already only offers active families).
2. Family number on sponsorships (D2): the sponsorship list rows and the detail gain beneficiaryNumber (the family's
   BEN_ number), resolved in the same directory batch as the name. Append it to the DTOs; never reorder.
3. Catalog label (D3): the permission-catalog entity for the two family permissions shows «أفراد الأسرة» (or the
   family wording the catalog uses), not «مستفيد». Grep the catalog's labelAr source for every «مستفيد» that now
   means the family, and rename it to «أسرة/الأسر» where the web's W0 classification said "rename". List each change.

Proofs (add to fam as A6.x):
- the Accountant (or FinanceManager) GETs the lookup → 200, active members only, an orphan first, no health or
  national-ID keys;
- the same Accountant GET /api/beneficiaries/{id}/members → still 403 (no widening);
- a Storekeeper without the sponsorship permission → 403 on the lookup;
- a sponsorship list row and the detail carry beneficiaryNumber;
- the catalog labels quoted.
Gates as before. Add PROGRESS ## FAM-A6 with the hand-off: the route, the shape, beneficiaryNumber, and the label
changes.
```

## FAM-W4 — web prompt (`association_web`, same branch `claude/relaxed-carson-6dc2pf`, PR #21)

```
FAM-W4 — close the W3 gaps once API FAM-A6 is pushed (docs/FAM-W-IMPLEMENTATION-REVIEW.md). One commit on
claude/relaxed-carson-6dc2pf; push; PR #21 stays draft; never merge. Read ../accosiation_api PROGRESS ## FAM-A6 and
the source for the exact shapes.

1. Sponsorship member picker (D1): read the members from GET /api/finance/lookups/beneficiaries/{familyId}/members
   for EVERY role that can open the form. Remove the Inventory.Beneficiaries.View branch and the «… يتطلب صلاحية عرض
   الأسر» note. Orphans first with «يتيم»; «الأسرة كلها»; it clears when the family changes; inline
   Sponsorship.Member* errors as before.
2. Family number (D2): sponsorship list rows and the detail show «أسرة BEN_x — {member} ({relationAr})» from
   beneficiaryNumber (dir="ltr" around BEN_x where the Latin sweep requires it).
3. Labels (D3): drop the web-side override for the family-members catalog entity now that the API label is right;
   the permissions screen shows the API's label.
4. Split wizard (D4): add a step «بيانات الأسرة الجديدة» after choosing «أسرة جديدة», with the shared family-info form
   prefilled from the source: phone, address, social status, case types, priority, declared size, income. Collapsed
   by default with «تعديل البيانات», but every field is editable and sent in target.newFamily. The summary shows what
   differs from the source.
5. Proofs (famw3 + famw2; add steps):
   - the Accountant creates a sponsorship naming the orphan daughter through the new lookup, with 0 × 403 in the
     network log, and sees «أسرة BEN_x — … (ابنة) يتيم» in the list and the detail;
   - the FinanceManager does the same;
   - a split with a changed address and phone: the new family shows them, and the source is unchanged;
   - the permissions screen shows the API's family label.
6. Re-run famw1/2/3, w12 (all roles) and bsw1/bsw2, plus lint, the production build, the specs and the repo gates.
   PROGRESS ## FAM-W4.
   Update the PR body: the coupled release is API #34 (including FAM-A6) + web #21.
```

## Release checklist (unchanged, now complete)

1. FAM-A6 and FAM-W4 are pushed, and both CIs are green.
2. Production `pg_dump`.
3. Run `scripts/fam/a0-duplicate-nid.sql` **read-only** on production, and note how many families get notes.
4. Merge API #34, then web #21.
5. Deploy the API, then the web.
6. Smoke test as each role: the InventoryManager creates a family; the Accountant creates a sponsorship naming a member; the Storekeeper's distribution picker says «أسرة».

---

## Code review — export the web diff (as you did for the API)

```powershell
cd D:\Freelance\Association\repos\association_web
git fetch origin claude/relaxed-carson-6dc2pf
git log --oneline origin/master..origin/claude/relaxed-carson-6dc2pf > docs\famw-log.txt
git diff --stat origin/master...origin/claude/relaxed-carson-6dc2pf > docs\famw-stat.txt
git diff origin/master...origin/claude/relaxed-carson-6dc2pf -- src e2e > docs\famw.diff
git show origin/claude/relaxed-carson-6dc2pf:PROGRESS.md > docs\famw-progress.md
```

This diffs against **`origin/master`**, not local `master` (which is stale), so the diff contains only this branch's work. Tell me when it's done and I'll review the code itself: models, the member form, the stepper error mapping, the members tab, the three restructure dialogs, `canOpen`, the sponsorship form, and the e2e scripts.
