# Claude Code prompts: Families (FAM)

There are two prompts: one for the API (`accosiation_api`) and one for the web (`association_web`).

- Run the API prompt first.
- Run the web prompt **after FAM-A2**, once the contracts are stable.
- Before you start, copy `FAMILIES-PLAN.md` and `BENEFICIARY-TO-FAMILY-OPTIONS.md` into each repo's `docs/`.

---

## Prompt A: API (`accosiation_api`), sessions FAM-A0 … A4

> **Revised (FAM-A0 review):** A3 is now `Sponsorships.MemberId` and A4 is restructuring. The `FAM-A3:` and `FAM-A4:` blocks below keep their old content; follow `docs/FAMILIES-PLAN.md` §8 for the order and `docs/FAM-A0-PLAN-REVIEW.md` for R1–R8.

```
You are in accosiation_api on master. Read docs/FAMILIES-PLAN.md fully (it is the source of truth) and
docs/BENEFICIARY-TO-FAMILY-OPTIONS.md, then CLAUDE.md and the last 3 PROGRESS sections.

Goal: beneficiaries become FAMILIES (option C). ben.Beneficiaries stays the same table and Id and now means
the family. A new ben.FamilyMembers table holds the named members. Sponsorships gain an optional MemberId.
Inventory, Kitchen, loans and the payee are NOT changed.

Owner decisions (plan §0):
- members: education, work and health (with disability); family: income;
- national ID unique across ALL members of ALL families, whatever their status. The refusal names the person,
  their relation and their family;
- the head change is easy and needs a reason;
- split, merge and move are in v1;
- existing beneficiaries are converted, never removed;
- families keep BEN_; members are BEN_FAM_000001 (a new global sequence ben.ben_fam_number_seq, width 6;
  the number stays with the person across moves);
- general data stays on the family; personal data goes on the member.

Owner rule: beneficiary data must be protected. No migration deletes beneficiary rows, and everything moved is
proved by checksum.

Read before writing code:
- Beneficiaries: Domain/Beneficiary.cs (the DateOfBirth-from-national-ID rule moves to the member unchanged),
  Configurations/*, Contracts/*, BeneficiaryLinks.cs (LinkGuard and UsageProbe), DocumentNumbering.cs,
  Features/*, Endpoints/*, Discovery/BeneficiarySearchSource.cs, the BS migrations;
- Finance: Sponsorships/Sponsorship.cs and its handlers, validators and endpoints, plus the outbox and
  inbox handler pattern already in use;
- the permission seeders and catalog assertions.

Sessions. Each one ends with a commit, a PROGRESS "## FAM-Ax" entry, the proofs, and then STOP and report.
Wait for "go".

FAM-A0 (recon only, no code):
 1. List every reader and writer of Beneficiary.NationalId and DateOfBirth: handlers, search, discovery,
    CSV and exports, kproof data, seeders, Finance and Inventory displays, and the e2e and API proofs.
 2. List every DTO and contract the plan §6 changes, with the exact before and after.
 3. Run the duplicate national-ID query across ALL beneficiaries (active and inactive) and quote the rows.
 4. Give the permission catalog count now and after (+2).
 5. Confirm the outbox event and handler pattern you will use, and whether Finance already consumes
    Beneficiaries events.
 6. Confirm how loans and pending payee documents can be queried from Beneficiaries for the merge blockers
    (through a Contracts read probe, not a cross-module write).
 STOP. If there are duplicate national IDs, wait for the owner (the plan §5 default rule needs approval).

FAM-A1: the schema and FamiliesV1 migration, exactly as in plan §2 and §5:
 - the 4 seeded lookups;
 - FamilyMembers, with the filtered unique index for one active head and UX_FamilyMembers_NationalId (all
   statuses, non-null);
 - FamilyEvents (insert-only);
 - the family columns IncomeStatusId, MonthlyIncome, IncomeSources and MergedIntoId;
 - ben_fam_number_seq;
 - one head member per beneficiary, with Gender from national ID digit 13 when it parses;
 - the CSV backup scratchpad/ben_identity_backup.csv, with its row count;
 - the proof (counts, one head per family, EXCEPT both ways = 0) BEFORE dropping
   Beneficiaries.NationalId, DateOfBirth and their indexes;
 - a Down that restores those columns from the head members.
 Run pg_dump -Fc and take the beneficiary snapshot first, and run the kept-column EXCEPT after. Prove it on dev
 and on a fresh database.

FAM-A2: members and contracts (plan §3, §4.1, §4.2 and §6):
 - member CRUD and status;
 - family create with the head and optional members in one transaction;
 - 409 FamilyMember.NationalIdTaken, with args {memberNumber, memberName, relationAr, familyNumber,
   familyName, headName} and the Arabic text from plan §3.1 in both resx files;
 - FamilyMember.HeadMustBeReplaced;
 - the health fields gated by Inventory.Beneficiaries.Members.Health (omitted on read, ignored on write);
 - the BeneficiarySummary changes and FamilyMemberDto;
 - IBeneficiaryDirectory.GetMembersAsync;
 - search that matches member names, national IDs and BEN_FAM_ numbers and returns the family;
 - list filters incomeStatusId, hasOrphans, hasDisabledMember, educationStatusId, and the membersCount sort;
 - the 2 new permissions, seeded like Update. Quote the catalog count.
 Hand the web the exact contract diff.

FAM-A3: restructuring (plan §4.3–4.6):
 - POST /head, /members/move (split or move to an existing family) and /merge;
 - every operation needs a reason, runs in one transaction, re-sets relations, and writes a FamilyEvent on
   each family involved;
 - the source family is never left without an active head;
 - outbox events FamilyMembersMoved and FamilyMerged in the same transaction. Finance's handler is
   idempotent: it retargets Draft, Active and Suspended sponsorships (by MemberId for moves, by BeneficiaryId
   for merges) and adds a history note;
 - blockers: an open loan returns 409 Family.MergeOpenLoan or Family.MemberHasOpenLoan, and pending payee
   documents return 409;
 - a merged family is inactive with MergedIntoId; nothing is deleted;
 - the BS-A4 delete is extended (it deletes the members and events, the snapshot includes the members, and a
   family that took part in a merge is "linked");
 - IFamilyMemberUsageProbe (Finance counts sponsorships by MemberId), used by the member DELETE, which is
   allowed only for a non-head, unlinked member.

FAM-A4: Sponsorships.MemberId:
 - a nullable uuid with no FK;
 - create and update validate it: the member belongs to the sponsorship's family (409
   Sponsorship.MemberNotInFamily) and is Active (409 Sponsorship.MemberInactive);
 - reads include member {id, number, fullNameAr, relationAr, isOrphan};
 - a memberId list filter;
 - resx in both languages.

Proofs: run every item in plan §9 for real and quote the requests and responses, the SQL and the counts.
Also run the existing suites green, update the kproof and seed data, and list every assertion you changed.

Rules:
- the source wins over this prompt and the plan; say so when they differ, and stop if it changes a
  decision;
- never edit a shipped migration;
- event contracts are never renamed;
- every cross-module access is a read through Contracts or an outbox event, never a direct write;
- revert dev writes where an endpoint exists to revert them;
- never save credentials to a file; never push or merge. Open a draft PR only when asked.
```

---

## Prompt B: web (`association_web`), sessions FAM-W1 … W3

```
You are in association_web on master. The API side, FAM-A1…A4, is on :5280 with the families contracts.
Read docs/FAMILIES-PLAN.md (§2, §3, §4 and §7 are the web's part) and the API's FAM-A2 contract diff in
../accosiation_api/PROGRESS.md. Read the API source for the exact shapes; never guess them.

If UIA-W is still in progress, finish it first, or base this work on its latest committed phase. Use
ams-pager / ams-paged-table and the new sidebar icons (the beneficiaries page uses handHeart).

Sessions. Each one ends with a commit, a PROGRESS "## FAM-Wx" entry, the gate, and then STOP and report.
Wait for "go".

FAM-W1:
 - Labels sweep:
   - «المستفيدون» becomes «الأسر» (nav, page titles, reports catalog, breadcrumbs);
   - «مستفيد» becomes «أسرة» where a family is meant: the pickers in inventory distributions and returns,
     kitchen meal lines, the finance payee, the borrower and sponsorships;
   - routes stay /beneficiaries;
   - list every label you changed.
 - Settings: the 4 new lookups (education, work, health, income) in the beneficiaries section.
 - Family list:
   - columns: number, family name, head name and national ID, members (registered / declared), social status,
     case types, priority, income status, active;
   - the «أيتام» and «إعاقة» badges;
   - filters: incomeStatus, hasOrphans, hasDisabledMember, educationStatus, caseType, priority;
   - sort by priority or members.
 - Create family, a 3-step wizard: general information and income → the head (required) → other members
   (optional rows).
   - FamilyMember.NationalIdTaken shows INLINE under the national ID field, with the templated Arabic message
     from the args (person, relation, family number, head).
   - A malformed national ID is still only a warning.
 - Family profile:
   - tabs البيانات العامة (with income), أفراد الأسرة, الكفالات, التوزيعات والوجبات, المرفقات, سجل الأسرة;
   - the members tab: a table (number, name, relation, gender, age, education, work, health only with the
     permission, orphan, status), an add/edit drawer, and «تسجيل وفاة / ترك الأسرة» with a date and reason.

FAM-W2 (actions shown only with Inventory.Beneficiaries.Restructure):
 - «تغيير رب الأسرة», ONE dialog:
   - the new head (active members; a warning under 18);
   - the reason type and note;
   - what happens to the old head (stays, deceased, left);
   - the relations of the others to the new head, prefilled;
   - «تحديث اسم الأسرة» (on by default);
   - a summary, then confirm.
 - «فصل أفراد في أسرة جديدة» and «نقل إلى أسرة…», a wizard: the members → the target (search for a family, or
   «أسرة جديدة» with general fields prefilled from the source) → the relations (prefilled) → the source's new
   head if the head is moving → the reason → a summary.
 - «دمج في أسرة أخرى», a wizard: the target → a preview of the members and relations → the API blockers listed
   (open loan, pending payee documents) → the reason → a summary.
 - The «سجل الأسرة» timeline from FamilyEvents, with links to the other family.
 - The «مدمجة في BEN_x» banner on a merged family, and «أسر مدمجة» on the target.

FAM-W3:
 - Sponsorship form: once the family is picked, «الفرد المكفول (اختياري)», listing active members, orphans
   first, with a «يتيم» badge. Map Sponsorship.MemberNotInFamily and MemberInactive to inline messages.
 - Sponsorship list and detail: «أسرة BEN_x — {member}».
 - Search results: show the matched member under the family.
 - The final responsive sweep (390/768/1100/1440) and axe on the list, the profile, the wizards and the
   sponsorship form.

Gate (every session):
- ng lint and the production build are clean, and all specs pass;
- the Latin-letter sweep passes;
- tokens only, and no new breakpoints;
- zero 403s and zero GUIDs on screen.

Live proofs through the real /login, quoted in PROGRESS:
 - InventoryManager:
   - create a family with a head and 3 members;
   - adding a member whose national ID belongs to a son in another family shows the inline error naming «ابن»,
     the family number and the head;
   - change the head (death) with the relations re-set;
   - split 2 members into a new family;
   - merge a family; the banner and history show.
 - A role without the health permission: the health column and fields are hidden.
 - Accountant: a sponsorship naming an orphan member shows «أسرة BEN_x — …». After the split it shows under
   the new family.
 - Storekeeper: the distribution picker says «أسرة» and still works.

Rules:
- web only; never change the API, and if it disagrees with the plan, stop and report;
- Arabic only;
- no change to any permission gate except the new Restructure and Health permissions;
- localStorage only inside try/catch;
- never save credentials to a file; never push or merge.
```
