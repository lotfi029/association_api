// FC review F11: THE sample family of FAMILY-MODULE-PLAN §9 (acceptance items 2-6), created THROUGH THE API and
// idempotent by its name (a rerun finds it and only fills what is missing). It grows with the run: A1 = the people,
// A2 = money/housing/research, A3 = needs. Synthetic data only (KPROOF), national ids generated fresh.
//
//   AMS_KPROOF_CONFIRM=ams_modular node scripts/fc/seed-sample-family.mjs [people|money|needs ...]   (default: all available)
//
// The family «KPROOF-FC أسرة العينة»:
//   head   father  (Male, ~50)  married      - works (income 2000 from A2)
//   wife   mother  (Female, ~45) married     - medical need (A3)
//   son    married son (Male, ~25) married   - works (income 1000 from A2); زواج refused for him (married)
//   daughter       (Female, ~19) single      - زواج need allowed (A3)
//   child  12-year-old (Male)   single       - زواج refused (under 16)
import { api, adminToken, freshNationalId, log, sql1 } from '../kproof/proofs/lib.mjs';

export const SAMPLE_NAME = 'KPROOF-FC أسرة العينة';

/** A national id whose birth date is `yearsAgo` years ago (Egyptian structure; governorate 01). */
export function nidBornYearsAgo(yearsAgo, gender) {
  for (let i = 0; i < 300; i++) {
    const d = new Date();
    d.setUTCFullYear(d.getUTCFullYear() - yearsAgo);
    d.setUTCDate(d.getUTCDate() - 30 - Math.floor(Math.random() * 200)); // a few months before the birthday line
    const y = d.getUTCFullYear();
    const c = y >= 2000 ? '3' : '2';
    const ymd = `${String(y % 100).padStart(2, '0')}${String(d.getUTCMonth() + 1).padStart(2, '0')}${String(d.getUTCDate()).padStart(2, '0')}`;
    const g = gender === 'Female' ? 2 * Math.floor(Math.random() * 5) : 2 * Math.floor(Math.random() * 5) + 1;
    const nid = `${c}${ymd}01${String(Math.floor(Math.random() * 1000)).padStart(3, '0')}${g}${Math.floor(Math.random() * 10)}`;
    if (sql1(`select count(*) from ben."Beneficiaries" where "NationalId"='${nid}'`) === '0') return nid;
  }
  throw new Error('no free national id');
}

const statusId = (name) => sql1(`select "Id" from ben."SocialStatuses" where "NameAr"='${name}'`);

export async function ensurePeople(admin) {
  let id = sql1(`select "Id" from ben."Families" where "NameAr"='${SAMPLE_NAME}'`);
  if (id) { log(`sample family exists: ${id}`); return id; }
  const married = statusId('متزوج/ة');
  const single = statusId('أعزب/عزباء');
  const person = (fullNameAr, relation, gender, years, socialStatusId, extra = {}) =>
    ({ fullNameAr, relation, gender, nationalId: nidBornYearsAgo(years, gender), socialStatusId, isOrphan: false, ...extra });
  const r = await api('POST', '/api/families', admin, {
    family: { nameAr: SAMPLE_NAME, phone: '01000000000', declaredHouseholdSize: 5, address: 'KPROOF عنوان العينة', notes: null,
      caseTypeIds: [sql1(`select "Id" from ben."CaseTypes" where "NameAr"='كفالات أسر'`)], priorityId: null, incomeStatusId: null,
      monthlyIncome: null, incomeSources: null },
    head: person('KPROOF-FC الأب', 'Head', 'Male', 50, married, { nickname: 'أبو محمد', occupation: 'عامل' }),
    beneficiaries: [
      person('KPROOF-FC الأم', 'Wife', 'Female', 45, married),
      person('KPROOF-FC الابن المتزوج', 'Son', 'Male', 25, married, { occupation: 'سائق' }),
      person('KPROOF-FC الابنة', 'Daughter', 'Female', 19, single),
      person('KPROOF-FC الطفل', 'Son', 'Male', 12, single),
    ],
  }, [201]);
  id = r.id;
  log(`sample family created: ${id} (${sql1(`select "FamilyNumber" from ben."Families" where "Id"='${id}'`)})`);
  return id;
}

if (import.meta.url === `file://${process.argv[1]}`) {
  const admin = await adminToken();
  await ensurePeople(admin);
  const n = sql1(`select count(*) from ben."Beneficiaries" b join ben."Families" f on f."Id"=b."FamilyId" where f."NameAr"='${SAMPLE_NAME}'`);
  log(`sample family people: ${n}`);
}
