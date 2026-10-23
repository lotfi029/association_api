# Review: FAM-A0 execution plan (Families reconnaissance)

**Verdict: approve, with revisions R1–R8.**

The reconnaissance is thorough, accurate and grounded in file and line references. Several of its findings change A1–A4 for the better and are accepted as they are:

- the indexes and columns are owned by Inventory's `InitialInv`;
- `BEN_` has a width of 4;
- Finance's `Borrower.NationalId` is a different piece of data;
- the publish pattern follows Inventory → Finance;
- sponsorship history gets its own `fin.SponsorshipEvents` table;
- the cloud-dev caveat on the duplicate check is right.

Below are what it misses, plus one ordering bug that was in **my** `FAMILIES-PLAN.md`, now fixed.

| # | Revision | Severity |
|---|---|---|
| **R1** | **Plan ordering bug:** A3's Finance handler retargets by `Sponsorships.MemberId`, but that column was only added in A4. **A3 and A4 are swapped** | High |
| **R2** | **The duplicate check must normalise the national ID.** Spaces, Arabic-Indic digits (٠١٢…) and dashes hide duplicates from a plain `GROUP BY`, and from the new unique index | High |
| **R3** | **The handler needs a state guard,** not only dedupe: retarget only where `BeneficiaryId = fromFamilyId` | Medium |
| **R4** | **Merge blockers miss Inventory and Kitchen drafts.** A draft distribution, return or meal line on the source family becomes impossible to confirm once the source is inactive | Medium |
| **R5** | **§1 misses everything that *creates* a beneficiary.** A2 makes `Head` required, so every kproof, seed, e2e and smoke script that POSTs `/api/beneficiaries` breaks | High |
| **R6** | **Check the project-reference graph before adding `Beneficiaries.Application → Finance.Contracts`** | Low–Medium |
| **R7** | **Give the owner a ready-to-run command for production and local dev**, not just the SQL | Low |
| **R8** | **Small additions to the inventory of touch points:** the delete snapshot, `SetBeneficiaryActive`'s reactivation path, and the list query's shape | Low |

---

## R1 — swap A3 and A4 (my plan's bug)

`FAMILIES-PLAN.md` had **A3 = restructure** (including the handler that retargets sponsorships *by `MemberId`*) and **A4 = `Sponsorships.MemberId`**. The handler would be written against a column that doesn't exist yet.

**The fixed order (in the plan §8):**

| Session | Contents |
|---|---|
| **A1** | Schema and the `FamiliesV1` migration |
| **A2** | Members, contracts and search |
| **A3** | **`Sponsorships.MemberId`**, with validation, read, filter and `IFamilyMemberUsageProbe` |
| **A4** | **Restructure** (head, move/split, merge), events, the handler, `fin.SponsorshipEvents` and the blockers |

The prompt file's `FAM-A3:` and `FAM-A4:` blocks keep their old content under a revision note; the plan §8 order wins.

**In FAM-A0:** move §7's "sponsorship history" and §5's handler notes under **A4**. Record the swap in PROGRESS.

## R2 — normalise national IDs

Today the national ID is stored as typed, apart from blank → null. A plain `GROUP BY "NationalId"` misses these cases:

- `'29001011234567'` versus `' 29001011234567'`;
- `'٢٩٠٠١٠١١٢٣٤٥٦٧'` written in Arabic-Indic digits;
- `'2900101-1234567'` with a dash.

The new **all-status** unique index would let the same cases through, which defeats O3 ("unique across all families").

**Change §3 to run the query twice:**
- once **as stored**, which is today's query;
- once on the **normalised** value:

```sql
WITH n AS (
  SELECT "Id","BeneficiaryNumber","FullNameAr","IsActive","RegisteredOn",
         nullif(regexp_replace(translate(btrim("NationalId"),
              '٠١٢٣٤٥٦٧٨٩۰۱۲۳۴۵۶۷۸۹','01234567890123456789'), '[^0-9]', '', 'g'), '') AS nid
  FROM ben."Beneficiaries" WHERE "NationalId" IS NOT NULL)
SELECT nid, count(*) AS n,
       string_agg("BeneficiaryNumber"||' '||"FullNameAr"||CASE WHEN "IsActive" THEN ' (نشط)' ELSE ' (غير نشط)' END
                  ||' '||"RegisteredOn", ' | ' ORDER BY "RegisteredOn") AS rows
FROM n WHERE nid IS NOT NULL GROUP BY nid HAVING count(*) > 1;
```

Also report:
- how many rows change under normalisation (`NationalId <> nid`);
- how many rows have non-digit characters left after `btrim`.

**For A1 (recorded in the plan §2.2):**
- `FamilyMember.NationalId` is **stored normalised**;
- one normaliser lives in SharedKernel next to `EgyptianNationalId`, and both the migration's SQL and the C# use the same rule;
- the migration's proof checks that the C# normaliser and the SQL produce the same output on every row.

## R3 — handler guard

Inbox dedupe plus `(SponsorshipId, SourceEventId)` stops the **same** event being applied twice. It doesn't stop a **late** event undoing a newer state.

**An example:** a member moves A → B, then B is merged into C. If `FamilyMembersMoved` is processed after `FamilyMerged`, which can happen on a retry, the sponsorship would be sent back to B.

**The rule:**
- `FamilyMembersMoved` retargets only where `MemberId ∈ ids` **and** `BeneficiaryId = fromFamilyId`;
- `FamilyMerged` retargets only where `BeneficiaryId = fromFamilyId`.
- Anything else is a recorded no-op.

**The proof:** apply the merge event first, then the move event, and show the sponsorship stays in C.

## R4 — drafts in other modules block a merge

After a merge the source family is inactive, and `BeneficiaryLinkGuard` refuses links to an inactive beneficiary. So any of the source's **drafts** — Inventory distributions or returns in Draft, Kitchen meal-distribution lines that aren't confirmed — become documents nobody can confirm.

**The fix:**
- Make `IFamilyRestructureBlockerProbe` **many-implementation**, like `IBeneficiaryUsageProbe`.
- Implement it in Inventory and in Kitchen as well as in Finance, so a merge returns 409 `Family.MergePendingDocuments` listing those drafts.
- In §6, list the exact draft statuses per table for each module.
- Added to the plan §4.5.

**Split and move aren't affected:** the source family stays active.

## R5 — everything that creates a beneficiary

§1 lists the readers and writers of the national ID and date of birth. It doesn't list what **creates** beneficiaries, and from A2 the create body requires `Head`. **Add a §1b** that greps for `POST /api/beneficiaries` and for direct inserts into `"Beneficiaries"` across:

- `scripts/kproof/**`, `kproof-data.mjs`;
- `cloud-*.sh`, `deploy/**`;
- the seeders;
- `association_web/e2e/**`.

List every caller with its file and line. A2 updates all of them in the same commit. An alternative is to accept a create without `Head` and build the head from the family name. **Don't do that**; it hides missing data. Each test must send a real head.

## R6 — reference graph

`Beneficiaries.Application → Finance.Contracts` is fine **only if** `Finance.Contracts` doesn't reference any Beneficiaries project. If it did, that would be a cycle.

**For A0:** quote the `ProjectReference`s of:

- `Finance.Contracts`
- `Beneficiaries.Contracts`
- `Beneficiaries.Application`
- `Finance.Infrastructure`

If a cycle would appear, declare `FamilyMembersMoved` and `FamilyMerged` in **`Beneficiaries.Contracts`** instead, because the publisher owns them. Say why that departs from the `VendorReceiptConfirmed` precedent.

## R7 — the owner's duplicate check, ready to run

In PROGRESS, give the owner both queries (as stored and normalised) as commands to paste:

- **Local dev:**
  ```
  psql "$LOCAL_CONN" -f scripts/fam/a0-duplicate-nid.sql
  ```
- **Production:** run it on the VPS against a **read-only** session in the database container, for example:
  ```
  docker exec -i <db-container> psql -U <user> -d <db> -v ON_ERROR_STOP=1 -c 'SET default_transaction_read_only = on' -f - < a0-duplicate-nid.sql
  ```
  Use the container and database names from `deploy/`; quote them, and never write credentials to a file.

Commit `scripts/fam/a0-duplicate-nid.sql`. It contains both queries and the counts (total, with an ID, blank, parses, malformed, changed by normalisation). It is SQL only, so `git diff --stat` stays docs + PROGRESS + that one script.

## R8 — small inventory additions

- **`DeleteBeneficiary.cs`:** the BS-A4 audit snapshot serialises the row, which today includes the national ID and date of birth. A4 must add the members to the snapshot. List the serializer shape.
- **`SetBeneficiaryActive.cs:41-47,63-64`:** the national-ID check on reactivation and the 23505 mapping are **removed** in A1/A2. Uniqueness then lives on members, for every status. Note that reactivating a family can no longer clash on a national ID.
- **`GetBeneficiaries.cs`:** the list projection will need `Head`, `MembersCount`, `HasOrphans` and `HasDisabledMember` for each row. Note now that A2 builds them as correlated subqueries or a single grouped join on a new `IX_FamilyMembers_FamilyId`, never one query per row. Paging is already server-side.
- **Web e2e `bsw2.mjs:182-185`:** listed. Also grep the web for `householdSize`, which is renamed to `declaredHouseholdSize`.

---

## What FAM-A0 does after the revisions

1. Copy the docs.
2. Bring up the cloud env.
3. Run **both** duplicate queries, plus the counts (R2).
4. Check the catalog live, and the role counts.
5. Inventory the creators (R5), the reference graph (R6) and the R8 points.
6. Commit `scripts/fam/a0-duplicate-nid.sql` (R7).
7. Write PROGRESS `## FAM-A0` with §1–§7, §1b, the R1 swap noted, and the owner's commands.
8. Commit: docs, PROGRESS and the one SQL script. **STOP.**
