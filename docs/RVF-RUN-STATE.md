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
