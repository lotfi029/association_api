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
      monthlyIncome: null, incomeSources: null, governorateId: sql1(`select "Id" from ben."Governorates" where "Code"='01'`) || null },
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

const typeId = (table, name) => sql1(`select "Id" from ben."${table}" where "NameAr"='${name}'`);

/** A2: the standard address, money (net −500, per person −100 for 5 people: income 3000, expenses 3500), housing,
 * research. PUTs replace, so a rerun leaves the same state. */
export async function ensureMoney(admin, id) {
  const f = await api('GET', `/api/families/${id}`, admin);
  const gov = sql1(`select "Id" from ben."Governorates" where "Code"='01'`);
  await api('PUT', `/api/families/${id}`, admin, {
    nameAr: f.nameAr, phone: f.phone, declaredHouseholdSize: f.declaredHouseholdSize, address: f.standardAddress?.detail ?? f.address,
    notes: f.notes, caseTypeIds: f.caseTypes.map((c) => c.id), priorityId: f.priority?.id ?? null, incomeStatusId: f.incomeStatus?.id ?? null,
    monthlyIncome: f.monthlyIncome, incomeSources: f.incomeSources, governorateId: gov, centerId: null, villageId: null,
    benefitsFromFoodBank: false, hasRationCard: true,
  }, [204]);
  const people = await api('GET', `/api/families/${id}/beneficiaries`, admin);
  const who = (name) => people.find((p) => p.fullNameAr === name)?.id ?? null;
  await api('PUT', `/api/families/${id}/incomes`, admin, { lines: [
    { beneficiaryId: who('KPROOF-FC الأب'), typeId: typeId('IncomeTypes', 'عمل الأب (الزوج)'), amount: 2000, note: null },
    { beneficiaryId: who('KPROOF-FC الابن المتزوج'), typeId: typeId('IncomeTypes', 'عمل الأبناء'), amount: 1000, note: null },
  ] }, [200]);
  const totals = await api('PUT', `/api/families/${id}/expenses`, admin, { lines: [
    { beneficiaryId: null, typeId: typeId('ExpenseTypes', 'إيجار / كهرباء / مياه / غاز / صرف'), amount: 2000, note: null },
    { beneficiaryId: who('KPROOF-FC الأم'), typeId: typeId('ExpenseTypes', 'كشف طبي / علاج / تحاليل / أشعة'), amount: 1500, note: null },
  ] }, [200]);
  await api('PUT', `/api/families/${id}/housing`, admin, { dwellingType: 'House', tenure: 'Rented', floorsCount: 1, roomsCount: 2,
    bathroom: 'Shared', roof: 'Wood', walls: 'RedBrick', flooring: 'Cement', paint: 'PlasterOnly', overallCondition: 'Modest', notes: null }, [204]);
  await api('PUT', `/api/families/${id}/research`, admin, { researcherName: 'KPROOF باحث', researchDate: null, researcherOpinion: 'Deserving',
    aidInKind: true, aidCash: true, researcherNotes: 'KPROOF ملاحظات الباحث', reviewerName: null, reviewDate: null, reviewerNotes: null }, [204]);
  log(`sample family money: income ${totals.totalIncome} expenses ${totals.totalExpenses} net ${totals.netIncome} per person ${totals.incomePerCapita} (members ${totals.membersCount})`);
  return totals;
}

const ROOT = { medical: '0f1c0205-0000-7000-8000-000001000000', marriage: '0f1c0205-0000-7000-8000-000002000000', appliances: '0f1c0205-0000-7000-8000-000003000000' };
const node = (r, i = 0, j = 0) => `0f1c0205-0000-7000-8000-0000${r.toString(16).padStart(2, '0')}${i.toString(16).padStart(2, '0')}${j.toString(16).padStart(2, '0')}00`;

/** A3: the sample family's needs - a fridge for the family (أجهزة), a chronic heart follow-up for the mother (طبي, monthly),
 * a bride's equipment for the 19-year-old daughter (زواج). Added only when the family has no needs yet. */
export async function ensureNeeds(admin, id) {
  // Its own three needs, not any need: other proofs (the NWF perf seed) add needs to the KPROOF families too.
  if (sql1(`select count(*) from ben."Needs" where "FamilyId"='${id}' and "Description"='KPROOF متابعة قلب'`) !== '0') { log('sample family needs exist'); return; }
  const people = await api('GET', `/api/families/${id}/beneficiaries`, admin);
  const who = (name) => people.find((p) => p.fullNameAr === name)?.id ?? null;
  // NWF: one need = one item with a type (POST /api/families/{id}/needs). Finance needs with no account: «بيانات ناقصة».
  const need = (o) => api('POST', `/api/families/${id}/needs`, admin, {
    beneficiaryId: null, kind: 'Finance', itemId: null, quantity: null, warehouseId: null, receiverName: null, receiverNationalId: null,
    receiverPhone: null, periodType: null, amount: null, accountId: null, expenseCategoryId: null, description: null, priority: null,
    neededBy: null, notes: null, ...o }, [201]);
  await need({ categoryId: node(3, 1), amount: 8000, description: 'KPROOF ثلاجة' });
  await need({ categoryId: node(1, 2, 2), beneficiaryId: who('KPROOF-FC الأم'), amount: 600, description: 'KPROOF متابعة قلب' });
  await need({ categoryId: node(2, 1), beneficiaryId: who('KPROOF-FC الابنة'), amount: 15000, description: 'KPROOF تجهيز' });
  log('sample family needs added (أجهزة, طبي, زواج)');
}

if (import.meta.url === `file://${process.argv[1]}`) {
  const admin = await adminToken();
  const id = await ensurePeople(admin);
  const parts = process.argv.slice(2);
  if ((parts.length === 0 || parts.includes('money')) && sql1(`select to_regclass('ben."FamilyIncomes"') is not null`) === 't') await ensureMoney(admin, id);
  if (parts.length === 0 || parts.includes('needs')) await ensureNeeds(admin, id);
  const n = sql1(`select count(*) from ben."Beneficiaries" b join ben."Families" f on f."Id"=b."FamilyId" where f."NameAr"='${SAMPLE_NAME}'`);
  log(`sample family people: ${n}`);
}
