# Review: INV3-UA execution plan (S1 → S3)

**Verdict: accepted. Run it with the six notes below.**

The plan follows `INV3-UNIT-ATTRIBUTE-LENDABLE-PLAN.md` faithfully. Things it got right:
- **Base branch.** `design-j` is contained in `origin/master`, so `inv3-unit-attr` from `origin/master` is correct.
- **`UpdateUnitOfMeasure.cs:46` catch.** That check reads each item's own `StockUomId`, so per-variant units are already covered. This wasn't in the spec, and verifying it in S1 is the right call.
- **Tests.** Using the kproof runners (`inv3`, `j` + the new `ua.mjs`) as "the suite" matches the repo: there is no test project.
- **Error text.** Showing the new codes through the server's Arabic `detail` (no `ar.json` entries) matches the repo convention. Keep it.

**Before S1:**
- Run `git fetch` in both repos so `origin/master` is current.
- The plan file is already at `accosiation_api/docs/INV3-UNIT-ATTRIBUTE-LENDABLE-PLAN.md` (untracked). Don't paste over it. Diff it against the user's copy, then commit it in `INV3-UA-1`.

---

## Notes

| # | Severity | Note | Change |
|---|---|---|---|
| **N1** | MEDIUM | **U11 has no web half.** S1 changes the shape of the summing reads (per-unit rows, no mixed total), but S2 never updates the screens that show them. The dashboard and the item page's stock levels would then render wrong or break. | S1 records, for each U11 read, the web consumer(s) that call it. S2 gets a bullet: every listed consumer renders the per-unit rows. Proof: the dashboard and the template's item page show «كيس» and «كرتونة» on separate lines, with no total across them. |
| **N2** | MEDIUM | **No proof that a variant's unit works on a document.** Proofs 1–9 stop at creating the items. The point of the feature is that the carton variant is received and counted in cartons. | Add proof 3b to `ua.mjs`: a purchase receipt with one line per variant, using each variant's own unit, then submit. The ledger rows carry each variant's `StockUomId`; stock balance shows two lines; a line for the carton variant entered in «كيس» returns `Uom.NoConversion` (no `ItemUoms` row, U12). |
| **N3** | MEDIUM | **U7 skips too much.** "Skip variant lock/open-work/cascade for unit-attribute templates" is right for the variants, but the **template's own** whole-unit check must stay (L3): a lendable unit-attribute template must not get a fractional default unit. | In `UpdateItemHandler`, for a unit-attribute template: skip the variant lock, the open-work check and the cascade. Keep `LendableNeedsWholeUnit` on the template's new unit. Add it to proof 4 (expect a rejection). |
| N4 | LOW | **An inactive unit at variant creation.** U2 checks that the unit is active when a value is saved. A unit deactivated later could still be copied onto a new variant. | In preview and create-variants, a unit value whose `UomId` is inactive → `ItemErrors.UomNotFound`. Proof: one curl. |
| N5 | LOW | **Race between U8 and variant creation.** `UpdateAttributeValue` checks "no variant uses this value" while a concurrent `CreateVariants` inserts one, and neither sees the other. | Follow the repo's existing pattern (`KV2-RV`): `UpdateAttributeValue` takes the value row `FOR UPDATE` when `UomId` or `Code` changes; `CreateVariants` reads the picked value rows `FOR SHARE`. No proof needed; mention it in «Decisions taken». |
| N6 | LOW | **Web gate.** S2 lists `item-rules.ts` + spec but not the repo's existing proof runners. | Run the existing web e2e runners touched by items or dialogs (the J and inv3 ones) alongside the new `e2e/cloud/ua.mjs`. Report any you skipped and why. |

---

## Order (unchanged)

1. `git fetch`; create the branch in both repos; commit the plan doc.
2. S1, with N2, N3, N4 and N5 folded in, and the U11 list including its web consumers (N1).
3. S2, with the N1 consumers and N6.
4. S3.

**Go prompt (paste after this review):**

> The execution plan is accepted with notes N1–N6 from `INV3-UA-EXEC-PLAN-REVIEW.md`. Fold them in, in the order above. Everything else stands as you wrote it: base `origin/master`, kproof as the suite, server `detail` for errors, no push, no merge. Start with `git fetch` and the branch in both repos.
