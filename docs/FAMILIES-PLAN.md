# Families (FAM): beneficiaries become families with members — the plan

> **Revised after the FAM-A0 review** (`FAM-A0-PLAN-REVIEW.md`):
> - A3 and A4 are swapped, so `MemberId` exists before the handler that retargets by it;
> - the handler has a `fromFamilyId` guard;
> - merge is also blocked by drafts in Inventory and Kitchen;
> - national IDs are normalised.

**Option chosen:** C, the hybrid (see `BENEFICIARY-TO-FAMILY-OPTIONS.md`).

- The **family is the beneficiary**: the unit of aid.
- Each family has **named members**.
- A sponsorship can optionally name **one member** (for example, an orphan).

**Repos:** `accosiation_api` (Beneficiaries, plus a small Finance change) and `association_web`. The two releases go out together.

**Grounded in the code on disk:**
- `Beneficiaries.Domain/Beneficiary.cs`
- `BeneficiaryConfiguration.cs`
- `BeneficiaryContracts.cs`
- `IBeneficiaryDirectory.cs`
- `BeneficiaryLinks.cs`
- `DocumentNumbering.cs`
- `BeneficiaryErrors.cs`
- `BeneficiariesPermissions.cs`

---

## 0. Owner decisions (2026-10-23)

| # | Decision |
|---|---|
| O1 | Option **C**. |
| O2 | **Per member:** education status, work status, health status (including disability). **Per family:** income status. |
| O3 | **National ID is unique across all members of all families.** Registering someone who already belongs to another family is refused with a message naming the person, their **relation**, and the family they belong to. |
| O4 | **Changing the head of the family** must be easy, with a **reason**. |
| O5 | **Split, merge and move members** are in v1. **Existing beneficiaries are not removed**: each becomes a family, keeping all its data. |
| O6 | **Families keep `BEN_` numbers.** Members are numbered **`BEN_FAM_…`**. |
| O7 | **General information stays on the family:** address, phone, social status, case types, priority, notes, attachments and income. **Personal details live on the member:** identity, education, work, health. |

**Owner rule carried over from BS:** beneficiary data must be protected. No migration deletes or loses a beneficiary's data, and everything that moves is proved by checksum.

---

## 1. Today

`ben.Beneficiaries` holds **one person** per row:

- **Identity:** `BeneficiaryNumber` (`BEN_…`, from the `ben_number_seq` sequence), `FullNameAr`, `NationalId` and `DateOfBirth`.
- **Contact and background:** `Phone`, `SocialStatusId`, `PriorityId`, `HouseholdSize` (a number only), `Address`, `Notes`.
- **Record:** `RegisteredOn`, `IsActive`, attachments and case types.

How the national ID behaves today:

- It is **optional**.
- A malformed national ID is a **warning, never a rejection** (FR-BEN-005).
- `DateOfBirth` is derived from the national ID unless it was typed by hand.
- It must be unique **only among active beneficiaries** (`UX_Beneficiaries_NationalId`, filtered on `IsActive`).

Other modules link to a beneficiary by `BeneficiaryId`, checked through `BeneficiaryLinkGuard` and counted by `IBeneficiaryUsageProbe`:

- Finance sponsorships;
- the expense payee;
- the loan borrower;
- Inventory distributions and returns;
- Kitchen meal lines.

---

## 2. Target model

### 2.1 Family = the existing `ben.Beneficiaries` row (same table, same Id)

**The table is not renamed, and `BeneficiaryId` keeps its meaning (now the family) everywhere.** As a result, Inventory, Kitchen, loans and the payee need **no change**.

| Column | Change |
|---|---|
| `BeneficiaryNumber` (`BEN_…`) | kept |
| `FullNameAr` | **kept, now «اسم الأسرة»**. The migration copies today's value to the head member. When the head changes, the UI offers to update it (§4.3). |
| `Phone`, `Address`, `SocialStatusId`, `PriorityId`, case types, `Notes`, `RegisteredOn`, `IsActive`, attachments | kept, as family-level data |
| `HouseholdSize` | kept, as the **declared** size («عدد الأفراد المُعلن»). The UI shows "registered members / declared". |
| `NationalId`, `DateOfBirth` | **moved to the head member**, then dropped from this table after the proof (§5). They are personal data. |
| **new** `IncomeStatusId` | FK to the lookup, nullable |
| **new** `MonthlyIncome` | `numeric(12,2)`, nullable, ≥ 0 |
| **new** `IncomeSources` | `varchar(300)`, nullable |
| **new** `MergedIntoId` | self-FK, nullable. Set when this family is merged into another (§4.5). |

### 2.2 `ben.FamilyMembers` (new)

| Column | Notes |
|---|---|
| `Id` | `uuid` PK |
| `FamilyId` | FK to `Beneficiaries`, Restrict |
| `MemberNumber` | `BEN_FAM_000001`: a new **global** sequence, `ben.ben_fam_number_seq`, width 6. The number **stays with the person when they move** between families, so it does not encode the family. |
| `FullNameAr` | 150, `ar_eg_icu`, required |
| `Relation` | enum relative to the head: رب الأسرة, زوج, زوجة, ابن, ابنة, أب, أم, أخ, أخت, حفيد, حفيدة, أخرى. With «أخرى», `RelationOther` (60) is required. |
| `IsHead` | bool. **Exactly one active head per active family**, enforced by a filtered unique index on `(FamilyId) WHERE IsHead AND Status = Active`. |
| `Gender` | enum ذكر or أنثى. Required for new members. For migrated rows it is derived from national ID digit 13 when that parses, otherwise null. |
| `NationalId` | 30, nullable. **Stored normalised** (rev. FAM-A0 R2): trimmed, Arabic-Indic and Persian digits converted to 0–9, spaces and dashes removed, blank becomes null. **Unique across all members of all families, whatever their status**: `UX_FamilyMembers_NationalId WHERE NationalId IS NOT NULL`. A malformed format is still only a warning (FR-BEN-005). |
| `DateOfBirth` | the same derive and hand-typed rules as `Beneficiary` today. Move that logic into the member. |
| `Phone` | optional |
| `IsOrphan` | bool, set by hand |
| `EducationStatusId`, `EducationDetail` | lookup FK and text (100), e.g. «الصف الثالث الابتدائي» |
| `WorkStatusId`, `Occupation` | lookup FK and text (100) |
| `HealthStatusId`, `HasDisability`, `HealthNotes` | lookup FK, bool, and text (500). Visible only with the health permission (§6). |
| `Status` | Active, Deceased or Left, with `StatusDate` and `StatusReason`. **Not deleted in normal use** (§4.6). |
| `Notes`, audit columns, `xmin` | as on other tables |

### 2.3 Lookups (new)

Each lookup has the same shape as `SocialStatus` and is managed in Settings with the existing beneficiary lookup permission. Deactivate, never delete. These are the seeds:

| Table | Seed values |
|---|---|
| `ben.EducationStatuses` | غير ملتحق · رياض أطفال · ابتدائي · إعدادي · ثانوي · فني / دبلوم · جامعي · دراسات عليا · منقطع عن الدراسة · أمّي · يقرأ ويكتب |
| `ben.WorkStatuses` | لا يعمل · يعمل بأجر منتظم · عمالة غير منتظمة · عمل حر · طالب · ربة منزل · متقاعد / معاش · غير قادر على العمل |
| `ben.HealthStatuses` | سليم · مرض مزمن · إعاقة · مرض يحتاج علاجًا مستمرًا · كبير سن يحتاج رعاية |
| `ben.IncomeStatuses` | بلا دخل · دخل غير منتظم · أقل من الحد الأدنى · دخل محدود · دخل كافٍ |

### 2.4 `ben.FamilyEvents` (new): the family's history

| Column | Notes |
|---|---|
| `Id`, `FamilyId` | |
| `Kind` | HeadChanged, MembersMovedOut, MembersMovedIn, Split, MergedInto, MergedFrom, MemberStatusChanged |
| `ReasonKind` | enum: وفاة · طلاق / انفصال · زواج · سفر · عجز · تصحيح بيانات · أخرى |
| `ReasonText` | 3..500, required |
| `Payload` | `jsonb`: member ids and numbers, from/to head, the other family's id and number, relations before and after |
| `ActorId`, `AtUtc` | |

It is insert-only, and is shown as «سجل الأسرة».

### 2.5 Finance: one nullable column

- **`fin.Sponsorships.MemberId`** (`uuid`, nullable, no FK, the cross-module convention):
  - The member must belong to the sponsorship's `BeneficiaryId` and be Active **when the sponsorship is created or updated**.
  - When it is empty, the sponsorship is for the whole family.
- **Loans, payee, Inventory and Kitchen** don't change: aid stays at family level.

---

## 3. Rules

1. **National ID uniqueness (O3).** Creating or updating a member with a national ID that another member holds returns **409 `FamilyMember.NationalIdTaken`**.
   - The args are `{memberNumber, memberName, relationAr, familyNumber, familyName, headName}`.
   - The Arabic message reads: «هذا الرقم القومي مسجَّل بالفعل لـ «{memberName}» ({relationAr}) في أسرة {familyNumber} — رب الأسرة: {headName}. لنقله إلى هذه الأسرة استخدم «نقل أفراد».»
   - Add it to both resx files, with the args templated in the web as in the earlier `ar.json` pattern.
2. A family **cannot become active without an active head**. Every active family has exactly one active head.
3. **Relations are always relative to the current head.** Changing the head, or moving members, asks for the relation of each affected member again. The UI prefills a sensible guess, and the user confirms it.
4. **The head must be Active.** A member under 18 can be made head, but only after a confirmation warning.
5. **Every change to the family's structure** (§4.3–4.6) needs a reason, runs in one transaction, and writes a `FamilyEvent` on each family involved.
6. **History stays where it happened.** Past distributions, meal lines, payments and loans stay on the family they were written to. Only **live** sponsorships that name a moved member follow that member (§4.4).
7. **`BeneficiaryLinkGuard`** keeps working on the family id. A merged family is **inactive**, so new links to it are refused, as today.

---

## 4. Operations: API endpoints and UI

All operations sit under `/api/beneficiaries/{familyId}/…`.

### 4.1 Family create and update

- **Create takes the family fields and the head**, which is required: name, gender, relation = رب الأسرة, national ID, date of birth, education, work and health. It may also take **other members**. Everything is written in one transaction, and the family number and member numbers are assigned together.
- **Update** changes family fields only. Members have their own endpoints.

### 4.2 Members

- `GET /members`
- `POST /members`
- `PUT /members/{memberId}`
- `POST /members/{memberId}/status`: Active, Deceased or Left, with a date and reason. A deceased or departed **head** must be replaced first (§4.3); the API returns 409 `FamilyMember.HeadMustBeReplaced`.
- `DELETE /members/{memberId}`: **only for a data-entry mistake.**
  - It requires the member to be non-head and unlinked, which a new member usage probe checks. Finance counts sponsorships naming the member.
  - It writes an audit snapshot first.
  - Otherwise use a status instead.

### 4.3 Change the head (O4): one dialog

`POST /head`, with body `{ newHeadMemberId, oldHeadStatus: StaysMember | Deceased | Left, reasonKind, reasonText, relations: [{memberId, relation}], updateFamilyName: bool }`.

- **The dialog «تغيير رب الأسرة»:**
  1. pick the new head from the active members;
  2. pick the reason (وفاة, طلاق, …) and write a note;
  3. say what happens to the old head;
  4. confirm the relations of the other members to the new head. These are prefilled; for example, when the wife becomes head, the sons and daughters stay sons and daughters.
  5. tick «تحديث اسم الأسرة إلى اسم رب الأسرة الجديد» (on by default).
- **Result:** one transaction and one `HeadChanged` event.

### 4.4 Move members, or split them into a new family (O5)

`POST /members/move`, with body `{ memberIds[], target: { existingFamilyId } | { newFamily: {general fields…, headMemberId} }, relations: [{memberId, relation}], reasonKind, reasonText }`.

- **Moving to a new family** is a **split**. The new family gets a new `BEN_` number. Its general fields are prefilled from the source family and can be edited in the wizard. Its head is one of the moved members.
- **Moving to an existing family** covers cases such as a daughter marrying into a family that is already registered. Relations are set relative to the target's head.
- **The source family can't be left without an active head.** Moving the head requires choosing the source's new head in the same request (`sourceNewHeadId`), or the API returns 409.
- **Each moved member keeps their `BEN_FAM_` number.** Events are written on both families.
- **Sponsorships follow the member:**
  - In the same transaction, Beneficiaries writes an outbox event, **`FamilyMembersMoved { memberIds, fromFamilyId, toFamilyId }`**.
  - Finance handles it **idempotently**: every **Draft, Active or Suspended** sponsorship whose `MemberId` is among the moved members **and whose `BeneficiaryId` still equals `fromFamilyId`** gets `BeneficiaryId = toFamilyId`, and a sponsorship history note records the move. The `fromFamilyId` guard means a late or replayed event can never move a sponsorship back (rev. FAM-A0 R3).
  - Completed and cancelled sponsorships keep the old family.
- **Exception:** the move is refused (409 `Family.MemberHasOpenLoan`) if a moved member is the head of the source family and the source has an **open loan**, because the borrower is the family.

### 4.5 Merge (O5)

`POST /merge`, with body `{ intoFamilyId, relations: [{memberId, relation}], reasonKind, reasonText }`.

- **What happens:** every active member of the source moves into the target, with relations set relative to the target's head. The source's head becomes an ordinary member.
- **The source family is never deleted.** It becomes **inactive**, with `MergedIntoId` set, and the profile shows «مدمجة في BEN_x».
- **Its history stays on it.** The target's profile lists «أسر مدمجة» with links to them.
- **Sponsorships:** `FamilyMerged { fromFamilyId, intoFamilyId }` retargets the source's Draft, Active and Suspended sponsorships, the same way as §4.4.
- **Refused (409) when the source:**
  - has an **open loan** (`Family.MergeOpenLoan`);
  - has **pending finance documents** in which it is the payee;
  - has **draft documents in other modules** (rev. FAM-A0 R4): Inventory draft distributions or returns, and Kitchen draft meal-distribution lines. After the merge the source is inactive, so these drafts could never be confirmed. This returns 409 `Family.MergePendingDocuments`, with the list.

  The UI lists what blocks the merge.

### 4.6 Delete a family

The existing BS-A4 delete still applies only to an **inactive, unlinked** family.
- It now also deletes its members and events.
- The audit snapshot includes the members.
- A family that was the source or target of a merge is "linked", so it can't be deleted.

---

## 5. Migration `FamiliesV1` and the beneficiary-data proofs

**Before the migration:**
- `pg_dump -Fc`;
- a snapshot of `ben.Beneficiaries`, `ben.BeneficiaryCaseTypes`, `ben.SocialStatuses` and the attachments: row count plus `md5(string_agg(row::text, '' ORDER BY "Id"))`.

**Pre-check that stops the migration if it fails.** List every national ID shared by more than one beneficiary, **active or inactive**: today's index only covers active ones, so duplicates can exist.
- **If there are none**, continue.
- **If there are any**, stop and show the list to the owner. **Default rule, once approved:** the national ID stays on the **active** beneficiary (or the most recently registered, if none is active). Each other copy's head member gets `NationalId = null`, plus the note «رقم قومي مكرر مع BEN_x: …», so nothing is lost.

**Steps:**
1. Create the 4 lookups (seeded), `FamilyMembers`, `FamilyEvents` and the new family columns. Create `ben_fam_number_seq`.
2. For every beneficiary, insert **one head member**, copying:
   - `FullNameAr`, `NationalId`, `DateOfBirth` and `Phone`;
   - `Relation = Head`, `IsHead = true`;
   - `Status` = Active if the family is active, otherwise Active as well (the family's own `IsActive` carries the state);
   - `Gender` derived from the national ID when it parses;
   - a `MemberNumber` from the new sequence, in `BeneficiaryNumber` order.
3. Export `(Id, BeneficiaryNumber, NationalId, DateOfBirth)` to `scratchpad/ben_identity_backup.csv` and quote the row count.
4. **Proof before dropping anything:**
   - the number of members equals the number of beneficiaries;
   - every family has exactly one head;
   - `(familyId, FullNameAr, NationalId, DateOfBirth, Phone)` compared with `EXCEPT` both ways against the beneficiaries = 0 rows.
5. Drop `Beneficiaries.NationalId`, `DateOfBirth` and both national-ID indexes.
6. **After the migration:**
   - the beneficiary snapshot over the **kept** columns: `EXCEPT` both ways = 0;
   - the case types and attachments: count and checksum equal.
7. **`Down`:** re-adds the two columns, copies them back from the head members, then drops the new tables.

**The migration never deletes a beneficiary row.**

---

## 6. Contracts, permissions and search

**Permissions:** 2 new ones, both seeded to the roles that already hold `Inventory.Beneficiaries.Update`. Quote the catalog count before and after.
- **`Inventory.Beneficiaries.Members.Health`** — read and write `HealthStatusId`, `HasDisability` and `HealthNotes`. Without it, these fields are omitted from responses and ignored on write. Health data is sensitive.
- **`Inventory.Beneficiaries.Restructure`** — head change, move/split and merge.

Member CRUD uses `Inventory.Beneficiaries.Update`.

**Contracts:**
- **`BeneficiarySummary`:**
  - removes `NationalId` and `DateOfBirth`;
  - adds `Head {memberId, memberNumber, fullNameAr, nationalId}`, `MembersCount`, `DeclaredHouseholdSize`, `IncomeStatus {id, nameAr}?`, `MonthlyIncome?`, `MergedInto {id, number}?`, `HasOrphans` and `HasDisabledMember`.

  These changes are coupled with the web release, as in BS. List the exact diff.
- **`FamilyMemberDto`** — all of §2.2, with the health fields present only when the caller has the permission.
- **`IBeneficiaryDirectory`** gains `GetMembersAsync(ids)`, which returns `FamilyMemberRef(Id, Number, FullNameAr, FamilyId, RelationAr, IsActive, IsOrphan)`. Finance uses it to validate `MemberId` and to show the member's name.
- **`SearchAsync`**, the global `BeneficiarySearchSource` and the list's `SearchText` match these fields and return the **family** with the matched member highlighted:
  - the family name;
  - the number;
  - **any member's name, national ID or `BEN_FAM_` number.**
- **List filters:**
  - added: `incomeStatusId`, `hasOrphans`, `hasDisabledMember`, `educationStatusId` (any member);
  - kept: `caseTypeId`, `priorityId`;
  - a new sort: `membersCount`.

**Finance, sponsorships:**
- create, update and read gain `memberId?` and `member {id, number, fullNameAr, relationAr, isOrphan}?`;
- list filter: `memberId`;
- new errors: `Sponsorship.MemberNotInFamily` and `Sponsorship.MemberInactive`.

**Usage probes:** a new `IFamilyMemberUsageProbe`. Finance counts the sponsorships naming the member.

---

## 7. Web

- **Labels:**
  - «المستفيدون» becomes «الأسر» in the navigation, page titles, catalog and breadcrumbs;
  - «مستفيد» becomes «أسرة» wherever a family is meant (pickers in distributions and meals, the payee, the borrower, sponsorships).

  The **routes stay `/beneficiaries`**, so existing links keep working. Do a full sweep and list every label changed.
- **The family list** shows:
  - columns: number, family name, head (name and national ID), members (registered / declared), social status, case types, priority, income status, active;
  - the new filters from §6;
  - badges for «أيتام» and «إعاقة».
- **Create family** is a 3-step wizard:
  1. general information and income;
  2. the head, required;
  3. other members, optional, added as rows.

  National-ID errors appear inline under the field, with the full relation message from §3.1.
- **The family profile** has these tabs:
  - البيانات العامة, including income;
  - **أفراد الأسرة**;
  - الكفالات;
  - التوزيعات والوجبات, reading the existing endpoints;
  - المرفقات;
  - **سجل الأسرة**, the timeline of `FamilyEvents`;
  - plus a header banner «مدمجة في BEN_x» when the family was merged.
- **The members tab:**
  - **Table columns:** number, name, relation, gender, age, education, work, health (with permission), orphan, status.
  - **Row actions:** edit, «تعيين ربًّا للأسرة», «نقل إلى أسرة…», and «تسجيل وفاة / ترك الأسرة».
  - **Header actions:** «إضافة فرد», «فصل أفراد في أسرة جديدة», «دمج في أسرة أخرى».
  - The restructure actions show only with `Restructure`.
- **Dialogs and wizards:**
  - **Change head:** as described in §4.3.
  - **Move or split:**
    1. choose the members;
    2. choose the target, either a family search or «أسرة جديدة»;
    3. set the relations, prefilled;
    4. give the reason.
  - **Merge:**
    1. search for the target family;
    2. preview the members and relations;
    3. check for blockers (open loan, pending payee documents);
    4. give the reason.

  Each one ends with a summary screen before it is confirmed.
- **The sponsorship form:** after a family is chosen, add «الفرد المكفول (اختياري)».
  - It lists the family's active members, orphans first, with a «يتيم» badge.
  - The sponsorship list and detail show «أسرة BEN_x — {member}».
- **Settings:** the 4 new lookups go into the beneficiaries section.
- **Arabic only, tokens only, responsive, axe clean,** as in every web session.

---

## 8. Sessions

Each session ends with a commit, PROGRESS, the proofs, and a **stop for review**.

| Session | Repo | Contents |
|---|---|---|
| **FAM-A0** | api | **Reconnaissance, writing no code.** Every reader of `Beneficiary.NationalId` and `DateOfBirth` (handlers, search, discovery, CSV, kproof, Finance and Inventory displays, seeders), every DTO touched, the duplicate national-ID query result, and the permission count. **STOP** for the owner (duplicates). |
| **FAM-A1** | api | Lookups, the tables and columns, the `FamiliesV1` migration with every §5 proof, the member domain (with the date-of-birth logic moved in), numbering. |
| **FAM-A2** | api | Member CRUD and status, the national-ID rule with the relation message, family create with the head, the contract changes from §6, directory and search, list filters, the health permission. |
| **FAM-A3** | api | **(Moved before restructuring — rev. FAM-A0 R1.)** `Sponsorships.MemberId`: migration, validation, read, filter, resx, and `IFamilyMemberUsageProbe` (Finance counts by `MemberId`). |
| **FAM-A4** | api | Head change, move/split and merge, `FamilyEvents`, the outbox events, the idempotent Finance handler with its `fromFamilyId` guard and `fin.SponsorshipEvents`, the blockers (Finance, Inventory and Kitchen), and the extended delete. |
| **FAM-W1** | web | Labels sweep, settings lookups, family list, create wizard, profile with the members tab. |
| **FAM-W2** | web | Change-head dialog, move/split and merge wizards, the family history timeline, the merged banner. |
| **FAM-W3** | web | Sponsorship member picker, the «أسرة / فرد» displays, final responsive and axe sweep, PROGRESS. |
| **FAM-R** | both | Coupled release: production `pg_dump`, deploy the API and then the web, smoke test as each role. |

## 9. Proofs: the API sessions must show each of these

- **Migration:** the counts, `EXCEPT` both ways = 0, one head per family, the CSV row count, and the kept-column snapshot unchanged.
- **National-ID uniqueness:**
  - adding to family B a person who is already a son in family A returns 409 with «… (ابن) في أسرة BEN_x — رب الأسرة: …»;
  - the same applies even when the other family is **inactive**.
- **Head change:**
  - the wife becomes head after the husband's death: the old head is Deceased, the relations are re-set, one event is written, and the family name is updated;
  - a family whose only active member dies without a replacement returns 409.
- **Split:** two members leave for a new family with a new `BEN_`. Their member numbers stay the same, and the sponsorship naming one of them now points to the new family.
- **Moving the source's head without naming a new one** returns 409.
- **Merge:**
  - B into A: B is inactive with `MergedIntoId`, its members are now in A, its sponsorships are retargeted, and its distribution history still sits on B;
  - a merge with an open loan returns 409.
- **Idempotency:** the Finance handler runs twice and produces no double change.
- **Health permission:** without it, the health fields are absent from `GET` and ignored on `PUT`.
- **Sponsorship member rules:** a member from another family returns 409 `MemberNotInFamily`, and an inactive member returns 409.
- **Delete:** an unlinked inactive family is deleted with its members, and the snapshot contains them. A family that took part in a merge returns 409.
- **Existing suites:** green. The kproof and seed data are updated, and every assertion that changed is listed.

## 10. Out of scope (v1)

- a borrower **member** on loans;
- per-member income;
- automatic orphan detection;
- reports or statistics pages for families;
- moving attachments between families.

Each of these is noted as a follow-up.
