# Turning beneficiaries into families: options

**Where we are today:**

- **One person per row.** `ben.Beneficiaries` holds one row per person:
  - the number, `FullNameAr`, national ID and status;
  - the household size as a **number only** (which members are in it isn't recorded);
  - social status, case types (many) and priority;
  - attachments.
- **Every module points at that one row through `BeneficiaryId`:**

  | Module | What points at the beneficiary |
  |---|---|
  | Finance | sponsorships (`Sponsorships.BeneficiaryId`), the payee of expenses (`PayeeBeneficiaryId`), the borrower on interest-free loans |
  | Inventory | distributions, returns |
  | Kitchen | per-beneficiary meal distribution lines |
  | Beneficiaries | the delete check (`IBeneficiaryUsageProbe`) runs across all of the above |

- **Owner rule from earlier work:** *beneficiary data must be protected.* Whatever is chosen, no existing beneficiary row or link may be lost.

The real question is **what the unit of aid is**: who receives a food basket, who is sponsored, who borrows. The answer decides the option.

---

## Option A — rename: a beneficiary *is* a family, plus a members list

The beneficiary row becomes the family, with the person in it today as its head. A new **`ben.FamilyMembers`** table is added under it.

```
ben.Beneficiaries (= الأسرة)            ben.FamilyMembers
  Id, Number (FAM_…), HeadName, …   1──*  Id, FamilyId, FullNameAr, Relation (رب الأسرة/زوجة/ابن/ابنة/…),
  HouseholdSize → computed                 NationalId?, BirthDate, Gender, IsOrphan, Education/Work?, IsActive
```

- **The other modules don't change.** Sponsorships, distributions, loans and meals keep pointing at the same `BeneficiaryId`, which now means the family.
- **In the UI:** «المستفيدون» becomes «الأسر», the profile gets a «أفراد الأسرة» tab, and household size is counted from the members.
- **Migrating the data:** each current row becomes one family, and its person becomes the head member (name and national ID copied). Nothing is deleted.

| For | Against |
|---|---|
| Smallest change: one module plus web labels | No way to say *which* child an orphan sponsorship is for |
| Zero risk to links | Reports can't count individuals by age or gender, only through the members list |
| Can ship fast | |

## Option B — two levels: the family is a parent, people stay beneficiaries

Add a new **`ben.Families`** table. Each existing beneficiary becomes a person who belongs to a family, with a relation. Every module then chooses whether it serves the **family** or a **person**.

```
ben.Families  1──*  ben.Beneficiaries (persons: FamilyId, Relation, …)
```

| For | Against |
|---|---|
| The most flexible: food goes to the family and a sponsorship goes to a child | Every consumer has to change: distributions, meals, sponsorships, loans, payee, the delete check, reports |
| Accurate individual statistics | Each linked document needs "family or person?" decided, and usually a second column |
| | The largest migration and the most UI work |
| | High risk of double counting in reports |

## Option C — hybrid, recommended: the family is the beneficiary, and a sponsorship can name one member

This is A, plus **one optional link** where the person actually matters.

- **The family is the unit of aid**, as in A. Distributions, meals, loans and payee stay at family level and don't change.
- **`FamilyMembers`**, as in A, with `IsOrphan`, birth date and gender.
- **Sponsorships get `MemberId`** (nullable, and it must belong to the same family). This allows «كفالة يتيم: أحمد (ابن) — أسرة محمد علي». A family-level sponsorship leaves it empty.
- **Optional later:** `MemberId` on loans, if the borrower must be a named adult in the family. The guarantor stays as it is today.

| For | Against |
|---|---|
| Matches how associations work: a family case study plus orphan sponsorship | A little more than A: one nullable column in Finance and a picker in the sponsorship form |
| Other modules unchanged | |
| Individual statistics come from the members table | |
| Existing data migrates 1:1 | |

---

## Side-by-side

| | A: rename | B: two levels | C: hybrid ✅ |
|---|---|---|---|
| Modules that change | Beneficiaries + web | All five | Beneficiaries + one Finance column + web |
| Risk to existing links | None | High | None |
| Sponsor a specific orphan | ✗ | ✓ | ✓ |
| Age, gender and orphan statistics | ✓ (from members) | ✓ | ✓ |
| Migration | 1 family per row, head = the person | Families created, persons re-parented | Same as A |
| Effort (rough) | S | L | S–M |

---

## Decisions needed before a plan

1. **Option:** A, B or C. I recommend **C**.
2. **Member fields:**
   - name, relation, national ID, birth date, gender and orphan flag;
   - also needed? education or school, work, disability or chronic illness, income per member.

   Health data is sensitive, so keep it minimal and behind permissions.
3. **National ID:** unique across **all** members of all families? (Recommended, to catch duplicate registration.) Is it required for adults only?
4. **Head of household changes** (death, divorce): do you simply pick another member as head, keeping the history in the audit log?
5. **Splitting or merging families:** needed in v1, or later?
6. **Numbering and naming:** keep `BEN_` numbers or switch to `FAM_`? Is the screen name «الأسر» or «الأسر المستفيدة»?
7. **The family-level fields:** which ones stay, and which move to members? Address, phone, social status, case types, priority, income, housing.

Once you choose, I'll write the plan and the Claude Code prompt. Like the BS release, they will cover API + migration + web and include the beneficiary-data proofs.
