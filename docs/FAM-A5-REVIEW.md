# Review: FAM-A5 (the API fix round), commit `48d1c31`

**What I read:**
- the re-exported `fam.diff`, `fam-log.txt` and `fam-progress.md`;
- the A5 changes in `FamilyMembers.cs`, `Restructure.cs`, `CreateBeneficiary.cs`, `BeneficiaryLinks.cs`, `FinanceFamilyMemberUsageProbe.cs`, `FamilyMemberEndpoints.cs`, `99-grants.sql`, `check-ledgers.sh`, both resx files, and PROGRESS `## FAM-A5`.

**Not verified:** nothing was built or run here. The proof results are as quoted in PROGRESS.

## Verdict: approved. The API side of families is complete.

| # | Fix | Result |
|---|---|---|
| F1 | A member named by a live sponsorship can't be recorded Deceased or Left | ✅ |
| F2 | A merged family is history | ✅ |
| F3 | Deleting a member needs `Inventory.Beneficiaries.Delete` | ✅ |
| F4 | Revoke UPDATE on `FamilyEvents` from `ams_app` | ✅ |
| F5 | Lock order on family create | ✅ |
| F6 | `Status`, not `IsActive` | ✅ |

**How each was done:**
- **F1:**
  - There is one check, `CheckNoLiveUsageAsync`. It takes the member's link lock **exclusively** before reading, so a sponsorship being linked at the same moment can't slip past it.
  - It is used both on the member's status change and on the old head during a head change.
  - Draft sponsorships are included, and the message offers «احذف الفرد منها إن كانت مسودة».
  - The 409 carries `liveUsages` with the `SPN_` numbers.
- **F2:**
  - Adding a member to a merged family returns 409.
  - Setting one of its remaining members back to Active returns 409.
  - Editing those members is still allowed.
- **F3:** the 403 and 204 cases are both proved, and the catalog stays at 203.
- **F4:**
  - The revoke was added.
  - `check-ledgers.sh` gained an "UPDATE-only" list, with a positive control: removing the line makes it exit 1.
- **F5:** every national-ID lock is taken in one sorted call, before the checks. A re-take is a no-op.
- **F6:** a doc comment, plus an assertion that no member has `IsActive = false`.

**Proofs:**
- `fam 27/27`, `bs 46/46`, `fin5 12/12`, `rv3 9/9` and `fin1 7/7`.
- Every gate is green.
- `ChangeFamilyHeadHandler`'s `outcome is OldHeadOutcome.Deceased or OldHeadOutcome.Left` is a single pattern inside `&&`, so it is correct.

## Before release

- **F7:** run `scripts/fam/a0-duplicate-nid.sql` **read-only on production** (FAM-A0 §7). This tells you how many duplicate-ID and as-typed notes the migration will write.
- **F8:** PR #34 stays a **draft**. It merges with the web PR, after a production `pg_dump`.

The CI `release` result isn't in PROGRESS. Check it's green on `48d1c31` before merging.

**Next: FAM-W (web).** Use `FAM-WEB-PROMPT.md`.
