// FAM (FAMILIES-PLAN §9): beneficiaries become families. One proof group per session, appended as each session lands.
//
// A1.1  Every family has exactly one active head; members >= families; no ben."Beneficiaries"."NationalId"/"DateOfBirth"
//       column and neither old national-id index; the 4 lookups seeded; ben_fam_number_seq at least the member count.
// A1.2  No national id repeats across ALL members (any status) - UX_FamilyMembers_NationalId; every stored id is normalised.
// A2.1  Catalog 203 with Members.Health and Restructure; Seed.FamiliesV1 present; every role holding Beneficiaries.Update
//       holds both; Admin 203, InventoryManager 76.
// A2.2  Create a family with its head and 3 members in one call (numbers BEN_ + 3 x BEN_FAM_); the head is «رب الأسرة».
// A2.3  Plan §9: adding to family B a person who is a SON in family A -> 409 FamilyMember.NationalIdTaken naming «(ابن)»,
//       family A's number and its head (args and the Arabic detail); the same with spaces/Arabic digits; and the same when
//       family A is INACTIVE.
// A2.4  Member rules: a second head via POST 400 RelationHeadNotAllowed; the head deceased -> 409 HeadMustBeReplaced; a
//       non-head deceased -> 204 + a MemberStatusChanged event; a malformed id is accepted with nationalIdValid=false.
// A2.5  Plan §9 health: a caller without Members.Health gets no health keys on GET members / no hasDisabledMember on the
//       family, a PUT sending health values leaves them unchanged, the hasDisabledMember filter 403; with it, all present.
// A2.6  Search: a member's name, BEN_FAM_ number and national id (normalised input) each find the family, with
//       matchedMember; the global search finds it too.
// A2.7  List filters incomeStatusId, hasOrphans, educationStatusId, hasDisabledMember and sort=membersCount; the summary
//       carries head, membersCount, incomeStatus, hasOrphans.
// A2.8  The 4 lookups: admin CRUD (Settings) and the pickers; delete of an inactive unlinked family removes its members
//       and its Delete snapshot lists them.
// A3.1  A sponsorship naming the orphan son: 201; list and detail carry member {id, number, fullNameAr, relationAr,
//       isOrphan}; ?memberId= filters to it; a whole-family sponsorship has member null.
// A3.2  Plan §9: a member of ANOTHER family (or no member) -> 409 Sponsorship.MemberNotInFamily; a member who LEFT -> 409
//       Sponsorship.MemberInactive, on create and on activating a Draft that named him while active.
// A3.3  A Draft's memberId changes and clears through PUT.
// A3.4  Member DELETE: the head 409 HeadCannotBeDeleted; a sponsored member 409 FamilyMember.InUse «كفالات: 1»; an
//       unlinked member 204 - gone, with a Delete audit row holding its snapshot.
import { api, eq, familyHead, log, ok, request, sql, sql1, suite, userToken, EXPECTED_CATALOG } from './lib.mjs';
import { expectError, grantPermission } from './finlib.mjs';
import { newUser } from './rvlib.mjs';

const GOV = ['01', '02', '12', '21', '88'];

/** A structurally valid national id that no family member holds yet. */
export function freshMemberNid(seed = 0) {
  for (let i = 0; i < 200; i++) {
    const serial = String(Math.floor(Math.random() * 10000)).padStart(4, '0');
    const nid = `29${(seed + i) % 9}0315${GOV[(seed + i) % GOV.length]}${serial}1`; // 2 | 9y | 03 | 15 | gov | serial | 1
    if (nid.length === 14 && !sql1(`select 1 from ben."FamilyMembers" where "NationalId" = '${nid}'`)) return nid;
  }
  throw new Error('no free member national id');
}

const toArabicDigits = (s) => s.replace(/[0-9]/g, (d) => '٠١٢٣٤٥٦٧٨٩'[Number(d)]);

export default async function fam(f) {
  const s = suite('fam');
  const { admin, sk } = f.tokens;

  // ---------------- A1: the FamiliesV1 shape ----------------
  await s.proof('A1.1', 'FamiliesV1: one active head per family; the identity columns and their indexes gone; lookups seeded; sequence', async () => {
    const r = sql1(`select
        (select count(*) from ben."Beneficiaries"),
        (select count(*) from ben."FamilyMembers"),
        (select count(*) from ben."Beneficiaries" b where (select count(*) from ben."FamilyMembers" m where m."FamilyId"=b."Id" and m."IsHead" and m."Status"=1) <> 1),
        (select count(*) from information_schema.columns where table_schema='ben' and table_name='Beneficiaries' and column_name in ('NationalId','DateOfBirth')),
        (select count(*) from pg_indexes where schemaname='ben' and indexname in ('UX_Beneficiaries_NationalId','IX_Beneficiaries_NationalId_Search')),
        (select count(*) from ben."EducationStatuses") || '/' || (select count(*) from ben."WorkStatuses") || '/' || (select count(*) from ben."HealthStatuses") || '/' || (select count(*) from ben."IncomeStatuses"),
        (select last_value from ben.ben_fam_number_seq) >= (select count(*) from ben."FamilyMembers")`);
    log(`fam A1.1: families | members | without one active head | old columns | old indexes | lookups | seq ok = ${r}`);
    const [families, members, bad, cols, idx, lookups, seq] = r.split(' | ');
    ok(Number(members) >= Number(families), 'members >= families');
    eq(bad, '0', 'families without exactly one active head');
    eq(cols, '0', 'Beneficiaries.NationalId/DateOfBirth dropped');
    eq(idx, '0', 'old national-id indexes dropped');
    ok(lookups.split('/').every((n) => Number(n) >= 5), `lookups seeded (${lookups})`);
    eq(seq, 't', 'ben_fam_number_seq covers every member number');
  });

  await s.proof('A1.2', 'No national id repeats across all members of all families, whatever their status; every stored id is normalised (digits only)', async () => {
    const r = sql1(`select (select count(*) from (select "NationalId" from ben."FamilyMembers" where "NationalId" is not null group by 1 having count(*) > 1) d),
        (select count(*) from ben."FamilyMembers" where "NationalId" !~ '^[0-9]+$'),
        (select indexdef from pg_indexes where indexname='UX_FamilyMembers_NationalId')`);
    log(`fam A1.2: duplicates | non-normalised | index = ${r}`);
    const [dups, raw, def] = r.split(' | ');
    eq(dups, '0', 'repeated national ids');
    eq(raw, '0', 'non-normalised national ids');
    ok(def.includes('UNIQUE') && def.includes('"NationalId" IS NOT NULL') && !def.includes('Status'), 'unique over every status');
  });

  // ---------------- A2: members, contracts, search, permissions ----------------
  await s.proof('A2.1', `Catalog ${EXPECTED_CATALOG}: Members.Health and Restructure; Seed.FamiliesV1; every role holding Beneficiaries.Update holds both`, async () => {
    const catalog = await api('GET', '/api/permissions/catalog', admin);
    const fam = catalog.filter((p) => ['Inventory.Beneficiaries.Members.Health', 'Inventory.Beneficiaries.Restructure'].includes(p.permission))
      .map((p) => `${p.permission}:${p.labelAr}:dangerous=${p.isDangerous}`);
    log(`fam A2.1: catalog ${catalog.length}; ${fam.join(' ; ')}; marker: ${sql1(`select "Description" from hr.settings where "Key"='Seed.FamiliesV1'`)}`);
    eq(catalog.length, EXPECTED_CATALOG, 'catalog');
    eq(fam.length, 2, 'the two family permissions');
    const missing = sql1(`select count(*) from hr."AspNetRoleClaims" h
      where h."ClaimType"='permissions' and h."ClaimValue"='Inventory.Beneficiaries.Update'
        and (select count(*) from hr."AspNetRoleClaims" g where g."RoleId"=h."RoleId" and g."ClaimType"='permissions'
             and g."ClaimValue" in ('Inventory.Beneficiaries.Members.Health','Inventory.Beneficiaries.Restructure')) <> 2`);
    eq(missing, '0', 'roles with Update missing a family permission');
    const counts = sql(`select r."Name", count(*) from hr."AspNetRoleClaims" c join hr."AspNetRoles" r on r."Id"=c."RoleId"
      where r."Name" in ('Admin','InventoryManager') group by 1 order by 1`);
    log(`fam A2.1: ${counts.replace(/\n/g, ' ; ')}`);
    ok(counts.includes(`Admin | ${EXPECTED_CATALOG}`) && counts.includes('InventoryManager | 76'), 'Admin 203, InventoryManager 76');
  });

  const social = sql1(`select "SocialStatusId" from ben."Beneficiaries" where "Id"='${f.ids.beneficiary}'`);
  const caseType = sql1(`select "CaseTypeId" from ben."BeneficiaryCaseTypes" where "BeneficiaryId"='${f.ids.beneficiary}' limit 1`);
  const education = sql1(`select "Id" from ben."EducationStatuses" where "NameAr"='ابتدائي'`);
  const work = sql1(`select "Id" from ben."WorkStatuses" where "NameAr"='لا يعمل'`);
  const health = sql1(`select "Id" from ben."HealthStatuses" where "NameAr"='إعاقة'`);
  const income = sql1(`select "Id" from ben."IncomeStatuses" where "NameAr"='بلا دخل'`);
  const sonNid = freshMemberNid(1);
  const fatherName = `KPROOF-FAM أب ${f.tag}`;
  const sonName = `KPROOF-FAM ابن ${f.tag}`;
  let familyA;
  let familyB;

  await s.proof('A2.2', 'A family is created with its head and 3 members in one call; BEN_ + BEN_FAM_ numbers; the head is «رب الأسرة»', async () => {
    familyA = (await api('POST', '/api/beneficiaries', admin, {
      fullNameAr: `KPROOF-FAM أسرة أ ${f.tag}`, phone: '01000000001', socialStatusId: social, declaredHouseholdSize: 5, address: 'KPROOF',
      notes: null, caseTypeIds: [caseType], priorityId: null, incomeStatusId: income, monthlyIncome: 1500.5, incomeSources: 'معاش',
      head: { fullNameAr: fatherName, relation: 'Son', gender: 'Male', nationalId: freshMemberNid(2), dateOfBirth: null, isOrphan: false, educationStatusId: null, workStatusId: work },
      members: [
        { fullNameAr: `KPROOF-FAM أم ${f.tag}`, relation: 'Wife', gender: 'Female', nationalId: null, dateOfBirth: '1985-05-05', isOrphan: false },
        { fullNameAr: sonName, relation: 'Son', gender: 'Male', nationalId: sonNid, isOrphan: true, educationStatusId: education,
          educationDetail: 'الصف الثالث الابتدائي', healthStatusId: health, hasDisability: true, healthNotes: 'KPROOF' },
        { fullNameAr: `KPROOF-FAM ابنة ${f.tag}`, relation: 'Daughter', gender: 'Female', nationalId: null, dateOfBirth: '2015-01-01', isOrphan: true },
      ],
    }, [201])).id;
    const members = await api('GET', `/api/beneficiaries/${familyA}/members`, admin);
    const family = await api('GET', `/api/beneficiaries/${familyA}`, admin);
    log(`fam A2.2: ${family.beneficiaryNumber} head ${JSON.stringify(family.head)} members ${family.membersCount}/${family.declaredHouseholdSize}; ${members.map((m) => `${m.memberNumber} ${m.relationAr}${m.isHead ? '*' : ''}`).join(', ')}`);
    eq(members.length, 4, 'four members');
    ok(/^BEN_\d+$/.test(family.beneficiaryNumber) && members.every((m) => /^BEN_FAM_\d{6}$/.test(m.memberNumber)), 'numbers');
    const head = members.find((m) => m.isHead);
    eq(head.relationAr, 'رب الأسرة', 'the head relation is forced');
    eq(head.fullNameAr, fatherName, 'head');
    eq(family.head.memberNumber, head.memberNumber, 'summary head');
    eq(family.membersCount, 4, 'membersCount');
    eq(family.incomeStatus?.nameAr, 'بلا دخل', 'income status');
    eq(family.monthlyIncome, 1500.5, 'monthly income');
    eq(family.hasOrphans, true, 'hasOrphans');
    eq(family.hasDisabledMember, true, 'hasDisabledMember (admin holds Health)');
    ok(!('nationalId' in family) && !('dateOfBirth' in family) && !('householdSize' in family), 'nationalId/dateOfBirth/householdSize gone from the family');
    const son = members.find((m) => m.fullNameAr === sonName);
    eq(son.educationStatus?.nameAr, 'ابتدائي', 'education');
    eq(son.hasDisability, true, 'health stored');
    eq(son.nationalIdValid, true, 'valid id');
    ok(son.dateOfBirth !== null && son.age !== null, 'DOB derived from the id');
  });

  await s.proof('A2.3', 'Plan §9: a son of family A registered in family B -> 409 naming «(ابن)», BEN_x and the head; spaced/Arabic digits too; and while family A is inactive', async () => {
    familyB = (await api('POST', '/api/beneficiaries', admin, {
      fullNameAr: `KPROOF-FAM أسرة ب ${f.tag}`, socialStatusId: social, caseTypeIds: [caseType], head: familyHead(`KPROOF-FAM رب ب ${f.tag}`),
    }, [201])).id;
    const numberA = sql1(`select "BeneficiaryNumber" from ben."Beneficiaries" where "Id"='${familyA}'`);
    const check = async (nationalId, label) => {
      const r = await request('POST', `/api/beneficiaries/${familyB}/members`, { token: admin, body: { fullNameAr: `KPROOF-FAM مكرر ${f.tag}`, relation: 'Brother', gender: 'Male', nationalId } });
      log(`  ${label}: POST members -> ${r.status} ${r.data?.title} «${r.data?.detail}» args ${JSON.stringify(r.data?.args)} existingMember ${JSON.stringify(r.data?.existingMember)}`);
      eq(r.status, 409, `${label} status`);
      eq(r.data.title, 'FamilyMember.NationalIdTaken', `${label} code`);
      ok(r.data.detail.includes(`«${sonName}» (ابن) في أسرة ${numberA} — رب الأسرة: ${fatherName}`), `${label} Arabic text names the son, his family and its head`);
      eq(r.data.args?.[2], 'ابن', `${label} args relation`);
      eq(r.data.existingMember?.familyNumber, numberA, `${label} extension`);
    };
    await check(sonNid, 'as typed');
    await check(` ${sonNid.slice(0, 7)}-${sonNid.slice(7)} `, 'spaces and a dash');
    await check(toArabicDigits(sonNid), 'Arabic-Indic digits');
    // the same when the family holding the id is inactive (unique across every status)
    await api('PUT', `/api/beneficiaries/${familyA}/active`, admin, { isActive: false }, [204]);
    await check(sonNid, 'family A inactive');
    // and on create, too
    const r = await request('POST', '/api/beneficiaries', { token: admin, body: { fullNameAr: `KPROOF-FAM أسرة ج ${f.tag}`, socialStatusId: social, caseTypeIds: [caseType], head: familyHead(`KPROOF-FAM ج ${f.tag}`, { nationalId: sonNid }) } });
    eq(r.status, 409, 'create with the son\'s id');
    eq(r.data.title, 'FamilyMember.NationalIdTaken', 'create code');
    await api('PUT', `/api/beneficiaries/${familyA}/active`, admin, { isActive: true }, [204]);
  });

  await s.proof('A2.4', 'Member rules: a second head 400; the head deceased 409 HeadMustBeReplaced; a member deceased 204 + event; a malformed id is a warning', async () => {
    await expectError('POST', `/api/beneficiaries/${familyB}/members`, admin, { fullNameAr: `KPROOF-FAM رب ثان ${f.tag}`, relation: 'Head', gender: 'Male' }, 400, 'FamilyMember.RelationHeadNotAllowed');
    await expectError('POST', `/api/beneficiaries/${familyB}/members`, admin, { fullNameAr: `KPROOF-FAM بلا نوع ${f.tag}`, relation: 'Son' }, 400);
    const members = await api('GET', `/api/beneficiaries/${familyA}/members`, admin);
    const head = members.find((m) => m.isHead);
    await expectError('POST', `/api/beneficiaries/${familyA}/members/${head.id}/status`, admin, { status: 'Deceased', date: null, reason: 'وفاة رب الأسرة' }, 409, 'FamilyMember.HeadMustBeReplaced');
    const mother = members.find((m) => m.relation === 'Wife');
    await api('POST', `/api/beneficiaries/${familyA}/members/${mother.id}/status`, admin, { status: 'Left', date: null, reason: 'سفر للعمل بالخارج', reasonKind: 'Travel' }, [204]);
    const ev = sql1(`select "Kind" || ' ' || "ReasonKind" || ' ' || "ReasonText" || ' ' || ("Payload"->>'to') from ben."FamilyEvents" where "FamilyId"='${familyA}' order by "AtUtc" desc limit 1`);
    log(`fam A2.4: event ${ev}`);
    eq(ev, '7 4 سفر للعمل بالخارج Left', 'MemberStatusChanged event');
    const after = (await api('GET', `/api/beneficiaries/${familyA}`, admin)).membersCount;
    eq(after, 3, 'membersCount counts active members only');
    await api('POST', `/api/beneficiaries/${familyA}/members/${mother.id}/status`, admin, { status: 'Active', date: null, reason: 'عادت إلى الأسرة', reasonKind: 'Other' }, [204]);
    const malformed = (await api('POST', `/api/beneficiaries/${familyB}/members`, admin, { fullNameAr: `KPROOF-FAM رقم غير صالح ${f.tag}`, relation: 'Son', gender: 'Male', nationalId: `12-${String(Date.now()).slice(-6)}` }, [201])).id;
    const m = (await api('GET', `/api/beneficiaries/${familyB}/members`, admin)).find((x) => x.id === malformed);
    log(`fam A2.4: malformed stored ${m.nationalId} valid=${m.nationalIdValid}`);
    eq(m.nationalIdValid, false, 'malformed is a warning');
  });

  await s.proof('A2.5', 'Plan §9 health: without Members.Health no health keys on read, a PUT ignores them, the disability filter 403; with it, all present', async () => {
    // a fresh Storekeeper (Beneficiaries.View only) given Update by override - so it can PUT - but never Health. Fresh,
    // so the shared kproof storekeeper's permissions never change.
    const skUser = await newUser(admin, 'famhealth', ['Storekeeper']);
    await grantPermission(admin, skUser, 'Inventory.Beneficiaries.Update');
    const skToken = await userToken(admin, skUser);
    const plain = await api('GET', `/api/beneficiaries/${familyA}/members`, skToken);
    const son = plain.find((m) => m.fullNameAr === sonName);
    log(`fam A2.5: storekeeper sees keys ${Object.keys(son).join(',')}`);
    ok(!('healthStatus' in son) && !('hasDisability' in son) && !('healthNotes' in son), 'no health keys');
    ok(!('hasDisabledMember' in (await api('GET', `/api/beneficiaries/${familyA}`, skToken))), 'no hasDisabledMember on the family');
    await expectError('GET', '/api/beneficiaries?hasDisabledMember=true', skToken, undefined, 403, 'Family.HealthFilterForbidden');
    await api('PUT', `/api/beneficiaries/${familyA}/members/${son.id}`, skToken, {
      fullNameAr: sonName, relation: 'Son', gender: 'Male', nationalId: sonNid, dateOfBirth: son.dateOfBirth, isOrphan: true,
      educationStatusId: education, educationDetail: 'الصف الرابع الابتدائي', workStatusId: null, healthStatusId: null, hasDisability: false, healthNotes: 'تغيير',
    }, [204]);
    const stored = sql1(`select coalesce("HealthStatusId"::text,'∅') || ' ' || "HasDisability" || ' ' || coalesce("HealthNotes",'∅') || ' ' || "EducationDetail" from ben."FamilyMembers" where "Id"='${son.id}'`);
    log(`fam A2.5: after the storekeeper's PUT: ${stored}`);
    eq(stored, `${health} true KPROOF الصف الرابع الابتدائي`, 'health ignored, the rest applied');
    const full = (await api('GET', `/api/beneficiaries/${familyA}/members`, admin)).find((m) => m.id === son.id);
    ok('healthStatus' in full && full.hasDisability === true && full.healthNotes === 'KPROOF', 'admin sees health');
  });

  await s.proof('A2.6', 'Search: a member\'s name, BEN_FAM_ number and national id each find the family (matchedMember); global search too', async () => {
    const son = (await api('GET', `/api/beneficiaries/${familyA}/members`, admin)).find((m) => m.fullNameAr === sonName);
    for (const [label, text] of [['name', `ابن ${f.tag}`], ['member number', son.memberNumber], ['national id (Arabic digits)', toArabicDigits(sonNid.slice(3, 11))]]) {
      const list = await api('GET', `/api/beneficiaries?includeInactive=true&searchText=${encodeURIComponent(text)}`, admin);
      const hit = list.find((b) => b.id === familyA);
      log(`  search ${label} «${text}»: ${list.length} rows; family A ${hit ? `matchedMember ${JSON.stringify(hit.matchedMember)}` : 'missing'}`);
      ok(hit && hit.matchedMember?.id === son.id, `${label} finds family A through the son`);
    }
    const own = (await api('GET', `/api/beneficiaries?searchText=${encodeURIComponent(`أسرة أ ${f.tag}`)}`, admin)).find((b) => b.id === familyA);
    ok(own && !('matchedMember' in own), 'a match on the family itself has no matchedMember');
    const g = await api('GET', `/api/search?q=${encodeURIComponent(son.memberNumber)}`, admin);
    const group = (g.groups ?? g).find?.((x) => x.key === 'beneficiaries');
    log(`  global search ${son.memberNumber}: ${JSON.stringify(group)}`);
    ok(group && group.items.some((i) => i.id === familyA), 'global search finds the family');
  });

  await s.proof('A2.7', 'List filters incomeStatusId, hasOrphans, educationStatusId, hasDisabledMember; sort=membersCount', async () => {
    const ids = async (q) => (await api('GET', `/api/beneficiaries?includeInactive=true&${q}`, admin)).map((b) => b.id);
    ok((await ids(`incomeStatusId=${income}`)).includes(familyA), 'income filter');
    ok(!(await ids(`incomeStatusId=${income}`)).includes(familyB), 'income filter excludes B');
    ok((await ids('hasOrphans=true')).includes(familyA) && (await ids('hasOrphans=false')).includes(familyB), 'orphans filter');
    ok((await ids(`educationStatusId=${education}`)).includes(familyA), 'education filter');
    ok((await ids('hasDisabledMember=true')).includes(familyA) && !(await ids('hasDisabledMember=true')).includes(familyB), 'disability filter');
    const sorted = await api('GET', '/api/beneficiaries?includeInactive=true&sort=membersCount', admin);
    ok(sorted.every((b, i) => i === 0 || sorted[i - 1].membersCount >= b.membersCount), 'membersCount descending');
    log(`fam A2.7: sort=membersCount first ${sorted.slice(0, 3).map((b) => `${b.beneficiaryNumber}:${b.membersCount}`).join(', ')}`);
    await expectError('GET', '/api/beneficiaries?sort=bogus', admin, undefined, 400);
  });

  await s.proof('A2.8', 'The 4 lookups: admin CRUD and pickers; deleting an inactive unlinked family removes its members, and the snapshot lists them', async () => {
    for (const route of ['education-statuses', 'work-statuses', 'health-statuses', 'income-statuses']) {
      const id = (await api('POST', `/api/${route}`, admin, { nameAr: `KPROOF-FAM ${route} ${f.tag}` }, [201])).id;
      await api('PUT', `/api/${route}/${id}`, admin, { nameAr: `KPROOF-FAM ${route} ${f.tag}`, isActive: false }, [204]);
      const picker = await api('GET', `/api/beneficiaries/lookups/${route}?includeInactive=true`, sk);
      ok(picker.some((x) => x.id === id && x.isActive === false), `${route} picker`);
      await expectError('POST', `/api/${route}`, sk, { nameAr: 'x' }, 403);
    }
    const gone = (await api('POST', '/api/beneficiaries', admin, {
      fullNameAr: `KPROOF-FAM للحذف ${f.tag}`, socialStatusId: social, caseTypeIds: [caseType], head: familyHead(`KPROOF-FAM رب للحذف ${f.tag}`),
      members: [{ fullNameAr: `KPROOF-FAM فرد للحذف ${f.tag}`, relation: 'Son', gender: 'Male' }],
    }, [201])).id;
    await api('PUT', `/api/beneficiaries/${gone}/active`, admin, { isActive: false }, [204]);
    await api('DELETE', `/api/beneficiaries/${gone}`, admin, undefined, [204]);
    const left = sql1(`select count(*) from ben."FamilyMembers" where "FamilyId"='${gone}'`);
    const snap = sql1(`select old_values->'deleteSnapshot'->'members' from shared.audit_logs where entity_name='Beneficiary' and entity_id='${gone}' and action=3`);
    log(`fam A2.8: members left ${left}; snapshot members ${snap}`);
    eq(left, '0', 'members deleted with the family');
    ok(snap.includes(`KPROOF-FAM فرد للحذف ${f.tag}`) && snap.includes('رب الأسرة'), 'the snapshot lists both members');
  });

  // ---------------- A3: Sponsorships.MemberId + IFamilyMemberUsageProbe ----------------
  const sponsorshipBody = (beneficiaryId, memberId, label) => ({
    sponsorSupplierId: f.ids.donor, beneficiaryId, fundId: null, categoryId: null, amount: 500, preset: 'Monthly', intervalUnit: null,
    intervalCount: null, startDate: sql1('select current_date'), endDate: null, purpose: `KPROOF-FAM كفالة ${label} ${f.tag}`, notes: null, memberId,
  });
  let sonId;
  let sponsored;

  await s.proof('A3.1', 'A sponsorship naming the orphan son: list and detail carry member; ?memberId= filters; a family sponsorship has member null', async () => {
    const members = await api('GET', `/api/beneficiaries/${familyA}/members`, admin);
    sonId = members.find((m) => m.fullNameAr === sonName).id;
    sponsored = (await api('POST', '/api/finance/sponsorships', admin, sponsorshipBody(familyA, sonId, 'يتيم'), [201])).id;
    await api('POST', `/api/finance/sponsorships/${sponsored}/activate`, admin, undefined, [204]);
    const whole = (await api('POST', '/api/finance/sponsorships', admin, sponsorshipBody(familyA, null, 'أسرة'), [201])).id;
    const detail = await api('GET', `/api/finance/sponsorships/${sponsored}`, admin);
    log(`fam A3.1: detail member ${JSON.stringify(detail.member)}; db MemberId ${sql1(`select "MemberId" from fin."Sponsorships" where "Id"='${sponsored}'`)}`);
    eq(detail.member?.id, sonId, 'detail member');
    eq(detail.member?.relationAr, 'ابن', 'relation');
    eq(detail.member?.isOrphan, true, 'orphan');
    ok(/^BEN_FAM_\d{6}$/.test(detail.member?.number ?? ''), 'member number');
    const page = await api('GET', `/api/finance/sponsorships?memberId=${sonId}&size=200`, admin);
    log(`fam A3.1: ?memberId -> ${page.totalCount} row(s): ${page.items.map((x) => `${x.number}:${x.member?.fullNameAr}`).join(', ')}`);
    ok(page.items.length >= 1 && page.items.every((x) => x.member?.id === sonId), 'memberId filter');
    const family = (await api('GET', `/api/finance/sponsorships?beneficiaryId=${familyA}&size=200`, admin)).items;
    eq(family.find((x) => x.id === whole)?.member, null, 'a whole-family sponsorship has member null');
  });

  await s.proof('A3.2', 'Plan §9: a member of another family 409 MemberNotInFamily; a member who left 409 MemberInactive (create, and activate)', async () => {
    const otherMember = (await api('GET', `/api/beneficiaries/${familyB}/members`, admin))[0].id;
    await expectError('POST', '/api/finance/sponsorships', admin, sponsorshipBody(familyA, otherMember, 'غريب'), 409, 'Sponsorship.MemberNotInFamily');
    await expectError('POST', '/api/finance/sponsorships', admin, sponsorshipBody(familyA, '00000000-0000-0000-0000-00000000f001', 'مجهول'), 409, 'Sponsorship.MemberNotInFamily');
    const daughter = (await api('GET', `/api/beneficiaries/${familyA}/members`, admin)).find((m) => m.relation === 'Daughter');
    const draft = (await api('POST', '/api/finance/sponsorships', admin, sponsorshipBody(familyA, daughter.id, 'ابنة'), [201])).id;
    await api('POST', `/api/beneficiaries/${familyA}/members/${daughter.id}/status`, admin, { status: 'Left', date: null, reason: 'انتقلت للإقامة مع الجدة', reasonKind: 'Other' }, [204]);
    await expectError('POST', '/api/finance/sponsorships', admin, sponsorshipBody(familyA, daughter.id, 'ابنة 2'), 409, 'Sponsorship.MemberInactive');
    await expectError('POST', `/api/finance/sponsorships/${draft}/activate`, admin, undefined, 409, 'Sponsorship.MemberInactive');
    await api('POST', `/api/beneficiaries/${familyA}/members/${daughter.id}/status`, admin, { status: 'Active', date: null, reason: 'عادت إلى الأسرة', reasonKind: 'Other' }, [204]);
    await api('POST', `/api/finance/sponsorships/${draft}/activate`, admin, undefined, [204]);
    log(`fam A3.2: the draft activated once the member was active again: ${sql1(`select "Status" from fin."Sponsorships" where "Id"='${draft}'`)}`);
  });

  await s.proof('A3.3', 'A Draft\'s memberId changes and clears through PUT', async () => {
    const draft = (await api('POST', '/api/finance/sponsorships', admin, sponsorshipBody(familyA, sonId, 'تعديل'), [201])).id;
    const mother = (await api('GET', `/api/beneficiaries/${familyA}/members`, admin)).find((m) => m.relation === 'Wife').id;
    await api('PUT', `/api/finance/sponsorships/${draft}`, admin, sponsorshipBody(familyA, mother, 'تعديل'), [204]);
    eq(sql1(`select "MemberId" from fin."Sponsorships" where "Id"='${draft}'`), mother, 'changed');
    await api('PUT', `/api/finance/sponsorships/${draft}`, admin, sponsorshipBody(familyA, null, 'تعديل'), [204]);
    eq(sql1(`select coalesce("MemberId"::text,'∅') from fin."Sponsorships" where "Id"='${draft}'`), '∅', 'cleared');
    await api('POST', `/api/finance/sponsorships/${draft}/cancel`, admin, { reason: 'KPROOF FAM-A3' }, [204]);
  });

  await s.proof('A3.4', 'Member DELETE: the head 409; a sponsored member 409 FamilyMember.InUse; an unlinked member 204 with a Delete snapshot', async () => {
    const members = await api('GET', `/api/beneficiaries/${familyA}/members`, admin);
    await expectError('DELETE', `/api/beneficiaries/${familyA}/members/${members.find((m) => m.isHead).id}`, admin, undefined, 409, 'FamilyMember.HeadCannotBeDeleted');
    const inUse = await expectError('DELETE', `/api/beneficiaries/${familyA}/members/${sonId}`, admin, undefined, 409, 'FamilyMember.InUse');
    ok(inUse.detail.includes('كفالات: 1') && inUse.usages?.[0]?.count === 1, 'the sponsorship is named');
    const mistake = (await api('POST', `/api/beneficiaries/${familyA}/members`, admin, { fullNameAr: `KPROOF-FAM خطأ إدخال ${f.tag}`, relation: 'Other', relationOther: 'ابن عم', gender: 'Male' }, [201])).id;
    await api('DELETE', `/api/beneficiaries/${familyA}/members/${mistake}`, admin, undefined, [204]);
    const left = sql1(`select count(*) from ben."FamilyMembers" where "Id"='${mistake}'`);
    const snap = sql1(`select old_values->'deleteSnapshot' from shared.audit_logs where entity_name='FamilyMember' and entity_id='${mistake}' and action=3`);
    log(`fam A3.4: rows left ${left}; snapshot ${snap}`);
    eq(left, '0', 'deleted');
    ok(snap.includes(`KPROOF-FAM خطأ إدخال ${f.tag}`) && snap.includes('ابن عم'), 'snapshot');
  });

  return s.results;
}
