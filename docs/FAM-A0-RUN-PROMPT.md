# Claude Code prompt: FAM-A0 go, with revisions

```
Your FAM-A0 plan is approved, with revisions R1–R8. Read docs/FAM-A0-PLAN-REVIEW.md. Also refresh
docs/FAMILIES-PLAN.md, which has been revised: A3 and A4 are swapped, the handler has a guard, merge has draft
blockers in Inventory and Kitchen, and national IDs are normalised.

Fold the revisions into FAM-A0:

R1 Session order is now A1 schema → A2 members/contracts → A3 Sponsorships.MemberId + IFamilyMemberUsageProbe →
   A4 restructure + events + handler + fin.SponsorshipEvents + blockers. Move your §5 handler and §7
   sponsorship-history notes under A4, and record the swap in PROGRESS.

R2 Run the duplicate check twice: once on the national ID as stored, and once normalised (btrim, Arabic-Indic
   and Persian digits to 0–9, strip non-digits, blank → null; SQL in the review). Also quote:
   - the number of rows normalisation would change;
   - the number of rows still containing non-digits.
   Record for A1: FamilyMember.NationalId is stored normalised, with one normaliser in SharedKernel next to
   EgyptianNationalId. The migration proves that the SQL rule and the C# rule agree on every row.

R3 For A4: the handler retargets only where BeneficiaryId = fromFamilyId (and MemberId is among the moved ids
   for a move). A late or out-of-order event is a recorded no-op. Plan the proof: process the merge, then the
   move, and the sponsorship stays in the merge target.

R4 IFamilyRestructureBlockerProbe has many implementations: Finance (open loans with status 1–4, pending payee
   documents), plus Inventory (draft distributions and returns) and Kitchen (unconfirmed meal-distribution
   lines). Together these give 409 Family.MergePendingDocuments. Quote the exact status values per table.

R5 Add §1b: every creator of beneficiaries. Grep for POST /api/beneficiaries and direct "Beneficiaries"
   inserts in scripts/kproof/**, kproof-data.mjs, cloud-*.sh, deploy/**, the seeders and
   ../association_web/e2e/**, with file:line for each. A2 updates them all in the same commit, sending a real
   head; there is no headless-create fallback.

R6 Quote the ProjectReferences of Finance.Contracts, Beneficiaries.Contracts, Beneficiaries.Application and
   Finance.Infrastructure. If Beneficiaries.Application → Finance.Contracts would create a cycle, declare the
   two events in Beneficiaries.Contracts instead, and say why.

R7 Commit scripts/fam/a0-duplicate-nid.sql. It holds both queries and the counts (total, with an ID, blank,
   parses, malformed, changed by normalisation). In PROGRESS, give the owner the exact commands to run it on
   local dev and on production. On production it runs read-only inside the database container, using the
   container and database names quoted from deploy/. Never write credentials to a file.

R8 Note these in PROGRESS:
   - the DeleteBeneficiary audit snapshot shape (A4 adds the members to it);
   - SetBeneficiaryActive's national-ID reactivation check and its 23505 mapping are removed in A1/A2;
   - the list adds Head, MembersCount, HasOrphans and HasDisabledMember through correlated subqueries or one
     grouped join on IX_FamilyMembers_FamilyId, never one query per row;
   - the web references to householdSize, which is renamed to declaredHouseholdSize.

Deliverable: commit docs/*, PROGRESS ## FAM-A0 and scripts/fam/a0-duplicate-nid.sql only
(git diff --stat shows nothing else). dotnet build -warnaserror stays unchanged. STOP. A1 waits for "go"
and for the owner's local and production duplicate results, or the owner's approval of the default rule in
plan §5. Never push or merge.
```
