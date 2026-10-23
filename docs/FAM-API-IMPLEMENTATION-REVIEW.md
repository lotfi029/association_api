# Review: FAM-A0 … A4 implementation (API, PR #34, branch `claude/relaxed-gates-rnwsiy`)

**What I read:**
- Your exported `fam.diff`, `fam-log.txt`, `fam-stat.txt` and `fam-progress.md`. The commits are `25b84cf` A0, `0028d27` A1, `d00ddf6` A2, `54107c7` A3, `842af1e` A4 and `289f130` (the decision note).
- In full, the migration `FamiliesV1`, plus `FamilyMember`, `FamilyMembers.cs`, `Restructure.cs`, `CreateBeneficiary`, `SetBeneficiaryActive`, `DeleteBeneficiary`, `GetBeneficiaries`, `FamilySearch`, `BeneficiaryDirectory`, the three blocker probes, `FamilyHandlers` (Finance), the sponsorship command changes, the seeder and `99-grants.sql`.

**Not verified:**
- Nothing was built or run here. Proof results are as quoted in PROGRESS.
- The diff was taken against your **local** `master`, which is behind `origin/master`. Some lines in it (the `bs-diff.patch` removal, part of `deploy/checks.sh`) come from PR #32/#33, not from FAM. I reviewed only the FAM changes.

---

## Verdict

**Good work; approve after a short fix round (F1–F5).** Keep PR #34 as a **draft** until FAM-W is ready. The two must merge and deploy together.

**What is right, and better than the plan asked:**
- **`FamiliesV1` protects the data properly.**
  - It normalises with the exact `TryParse` rules, including the governorate list.
  - It applies the duplicate rule and keeps every typed value in a note.
  - It proves its own result before dropping anything: counts, one head each, and `EXCEPT` in both directions inside the migration's own transaction.
  - Its `Down` refuses whenever it would lose data.
- **The national-ID rule matches what you asked for.**
  - It is normalised, unique across every member of every family whatever their status, and serialised by an advisory lock, with the unique index as a backstop.
  - The 409 names the person, their relation, the family and the head.
  - It was proved with spaces, dashes, Arabic digits, an inactive family, and on family create.
- **Restructuring is careful.**
  - Family rows are locked in id order, then the link locks.
  - The "two saves" design means the database never holds two heads at once.
  - Relations must be confirmed for every affected member.
  - A merged family stays inactive and can't be reactivated, merged again or deleted.
- **The blockers live in each module** (Finance, Inventory, Kitchen) as count-only read probes. There is no cross-module write.
- **The Finance handler is idempotent twice over** (inbox dedupe plus `(SponsorshipId, SourceEventId)`). A Completed or Cancelled sponsorship never moves, and **every** decision is written to the insert-only `fin.SponsorshipEvents`.
- **Health data is really protected.** It is omitted from the DTO, ignored on write, missing from the delete snapshot, and the `hasDisabledMember` filter returns 403 without the permission.
- **The list reads are set-based**, using correlated subqueries. There is no N+1.

### The owner decision: following the merge chain (the R3 extension)

**I agree with keeping it.** Strict R3 would leave a sponsorship on a merged, inactive family that nobody can use.

What I checked:
- `ResolveSurvivingFamilyAsync` caps the chain at 16 hops.
- A merge can never target a merged family, so real chains have length 1.
- Proof A4.8 covers both the out-of-order direction and the late-move direction.

**One accepted limit:** if the surviving family was **deactivated by hand** (not merged), the sponsorship lands on that inactive family. That is the same as any sponsorship whose family is deactivated today. No change needed.

---

## Fixes

| # | Finding | Severity |
|---|---|---|
| **F1** | A member can be marked **Deceased or Left while a live sponsorship names them**, and the sponsorship keeps generating installments | **Medium** |
| **F2** | Members can still be **added to a merged (inactive) family** | Medium |
| **F3** | **Deleting a member** (a hard delete, the BR-007 exception) only needs `Beneficiaries.Update` | Medium |
| **F4** | `ben.FamilyEvents`: `99-grants.sql` doesn't revoke `UPDATE` from `ams_app` | Low |
| **F5** | Family create takes the national-ID advisory locks one at a time, in request order | Low |
| F6 | `FamilyMember` carries both `IsActive` (the entity convention, always true) and `Status` | Note |
| F7 | The production duplicate check was never run | Process |
| F8 | PR #34 status and CI | Process |

### F1 — a member dies or leaves while a sponsorship names them (Medium)

`ChangeFamilyMemberStatusHandler` lets a member become Deceased or Left without looking at Finance. An orphan's **Active** sponsorship that names them keeps generating installments and taking payments for someone who has died or left. The plan was silent on this case, and it is a money risk.

**The fix:**
- Extend `IFamilyMemberUsageProbe` with a **live** count: Draft, Active and Suspended sponsorships naming the member. Finance already implements this probe.
- A status change to Deceased or Left returns **409 `FamilyMember.HasLiveSponsorship`** with the list, for example «كفالات نشطة: 1 (SPN_000041)».
- The user suspends, completes or cancels the sponsorship first, then records the status.
- The resx message (ar + en) must say exactly that.
- The same rule applies to the old head in `ChangeFamilyHead` when `oldHeadStatus` is Deceased or Left.

**Proof:**
- an Active sponsorship naming the son → status Deceased → 409, with the list;
- after the sponsorship is cancelled → 200.

### F2 — merged families still accept new members (Medium)

`AddFamilyMemberHandler` only checks that the family exists. A **merged** family is inactive and can never be reactivated, so a member added to it is stranded for good.

**The fix:**
- `AddFamilyMember` returns **409 `Family.AlreadyMerged`** when `MergedIntoId` is set.
- Status changes **back to Active** on a merged family's members (the deceased or departed ones left on it) return the same 409.
- Edits to those historical members' details stay allowed (data correction).

**Proof:** add a member to merged B → 409, and add one to A → 201.

### F3 — deleting a member needs the delete permission (Medium)

The family delete (BS-A4, the other BR-007 exception) is **Admin-only** through `Inventory.Beneficiaries.Delete`. Hard-deleting a member removes a person's record and national ID, yet it currently only needs `Update`.

**The fix:**
- Gate `DELETE /members/{id}` on `Inventory.Beneficiaries.Delete`.
- Keep `Update` for add, edit and status.
- The catalog stays at 203, because no new permission is added.

**Proof:** InventoryManager → 403; Admin → 204.

### F4 — revoke `UPDATE` on `FamilyEvents` from `ams_app` (Low)

`FamiliesV1` runs `REVOKE UPDATE … FROM PUBLIC`, but production grants `ams_app` its rights explicitly, and `99-grants.sql` only adds the `fin."SponsorshipEvents"` revoke.

- Add `REVOKE UPDATE ON ben."FamilyEvents" FROM ams_app;` (not DELETE: the family delete needs it).
- Also add `FamilyEvents` to `check-ledgers` as "UPDATE only", if its format allows.

The trigger already blocks updates, so this is defence in depth only.

### F5 — lock order on family create (Low)

`CreateBeneficiaryHandler` takes one `NationalIdLock` per member inside a loop, in request order. Two concurrent creates that share two IDs in opposite orders could deadlock. The chance is small, but the fix is one line:

- normalise every ID first;
- take **all** the locks in one `AcquireXactAsync` call, sorted by key;
- then run the checks.

### F6 — `IsActive` versus `Status` (note)

`ConfigureEntityConventions` gives `FamilyMember` an `IsActive` column that the migration sets to `true` and nothing updates. Everything correctly reads `Status`, but a future developer or report could read `IsActive` by mistake.

- Add a doc comment on the configuration saying that **`Status` is the member's state and `IsActive` is unused**.
- Assert in `fam` A1.1 that no member has `IsActive = false`.

Don't drop the column; it comes from the shared convention.

### F7 — production duplicates (process)

PROGRESS records that the owner **approved the §5 default rule**, so A1 proceeded correctly. The local and production duplicate results were never quoted, though.

**Before deploying,** run `scripts/fam/a0-duplicate-nid.sql` read-only on production. The command is in PROGRESS §7, and running it read-only can do no harm. That tells you:
- how many «رقم قومي مكرر» and «كما سُجِّل» notes the migration will write;
- which families lose an ID to a duplicate, so they can be checked by hand afterwards.

The migration handles every case either way; this is about knowing what to expect.

### F8 — PR #34 (process)

The report says the draft PR was opened and also says "no PR was opened". The PR does exist and is a draft.

- Keep it a **draft**.
- Check that the CI `release` job is green after the fix round.
- Merge only together with the web PR (FAM-W1…W3).
- Deploy with a production `pg_dump` first (it's in the PR body).

---

## Next steps

1. Paste `FAM-API-FIX-PROMPT.md` into the same Claude Code session (F1–F6). This is one commit, `FAM-A5`, on the same branch, pushed.
2. Start **FAM-W1** with the web prompt (`FAMILIES-PROMPT.md`, Prompt B). The API hand-off is in PROGRESS `## FAM-A2` and `## FAM-A4`. Add to it the F1 code `FamilyMember.HasLiveSponsorship` and the F3 permission change.
3. Before the release, run F7 on production.
