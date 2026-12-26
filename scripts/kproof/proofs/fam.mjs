// FAM (FAMILIES-PLAN §9): beneficiaries become families. One proof group per session, appended as each session lands.
//
// A1.1  Every family (except a merged source - FAM-A4: its members all left - and FC A0's deliberate no-head edge rows
//       `KPROOF-FC-%`) has exactly one active head; members >= families; no ben."Families"."NationalId"/"DateOfBirth"
//       column and neither old national-id index; the 4 lookups seeded; ben_fam_number_seq at least the member count.
// A1.2  No national id repeats across ALL members (any status) - UX_Beneficiaries_IdNumber; every stored id is normalised.
// A2.1  Catalog 203 with Members.Health and Restructure; Seed.FamiliesV1 present; every role holding Beneficiaries.Update
//       holds both; Admin 203, InventoryManager 76.
// A2.2  Create a family with its head and 3 members in one call (numbers BEN_ + 3 x BEN_FAM_); the head is «رب الأسرة».
// A2.3  Plan §9: adding to family B a person who is a SON in family A -> 409 FamilyMember.NationalIdTaken naming «(ابن)»,
//       family A's number and its head (args and the Arabic detail); the same with spaces/Arabic digits; and the same when
//       family A is INACTIVE.
// A2.4  Member rules: a second head via POST 400 RelationHeadNotAllowed; the head deceased -> 409 HeadMustBeReplaced; a
//       non-head deceased -> 204 + a MemberStatusChanged event; a malformed id is accepted with identityComplete=false.
// A2.5  Plan §9 health: a caller without Members.Health gets no health keys on GET members / no hasDisabledMember on the
//       family, a PUT sending health values leaves them unchanged, the hasDisabledMember filter 403; with it, all present.
// A2.6  Search: a member's name, BEN_FAM_ number and national id (normalised input) each find the family, with
//       matchedMember; the global search finds it too.
// A2.7  List filters incomeStatusId, hasOrphans, educationStatusId, hasDisabledMember and sort=membersCount; the summary
//       carries head, membersCount, incomeStatus, hasOrphans.
// A2.8  The 4 lookups: admin CRUD (Settings) and the pickers; delete of an inactive unlinked family removes its members
//       and its Delete snapshot lists them.
// A3.1  A sponsorship naming the orphan son: 201; list and detail carry member {id, number, fullNameAr, relationAr,
//       isOrphan}; ?beneficiaryId= filters to it; a whole-family sponsorship has member null.
// A3.2  Plan §9: a member of ANOTHER family (or no member) -> 409 Sponsorship.MemberNotInFamily; a member who LEFT -> 409
//       Sponsorship.MemberInactive, on create and on activating a Draft that named him while active.
// A3.3  A Draft's beneficiaryId changes and clears through PUT.
// A3.4  Member DELETE: the head 409 HeadCannotBeDeleted; a sponsored member 409 FamilyMember.InUse «كفالات: 1»; an
//       unlinked member 204 - gone, with a Delete audit row holding its snapshot.
// A4.1  Plan §9 head change on a death: relations re-set, the old head Deceased, the family renamed, one HeadChanged event
//       (and its «سجل الأسرة» row through GET /events with View only); a short reason 400; no Restructure 403.
// A4.2  A sole active member dying: 409 HeadMustBeReplaced (status route) and 409 NewHeadInvalid (head route).
// A4.3  Plan §9 split: a new BEN_, the moved member's BEN_FAM_ kept, Split/MembersMovedIn events; through the outbox the
//       Active sponsorship naming him follows (Applied history row, detail history[]), a Cancelled one stays (Skipped).
// A4.4  Moving the head without a replacement 409 HeadMoveNeedsReplacement; same family 400; with a replacement the
//       source gets its new head (HeadChanged) and the target keeps one head.
// A4.5  Plan §9 merge B → A: B inactive + mergedInto, members in A (B's head an ordinary member), both sponsorships
//       retargeted, the distribution history stays on B; ?mergedIntoId=; reactivation 409; delete 409 «دمج أسر».
// A4.6  Blockers: draft distribution, return and meal line -> 409 MergePendingDocuments (blockers[]); an open loan -> 409
//       MergeOpenLoan and the head can't move (MemberHasOpenLoan); each cleared by cancelling (BR-007, no delete).
// A4.7  Idempotency: the merge event replayed twice (processed_utc reset; then with its inbox rows deleted) - no change.
// A4.8  R3: a late move from an already-merged family is Skipped; a move whose target was merged lands on the survivor.
// A4.9  Delete of an inactive unlinked family that has its own events: 204, members and events gone, the snapshot keeps
//       them; a raw DELETE of the events is still refused by the trigger.
import { api, eq, familyHead, freshNationalId, log, ok, request, sql, sql1, suite, today, userToken, waitFor, EXPECTED_CATALOG, EXPECTED_ROLE_CLAIMS, familyBody, legacyFamily } from './lib.mjs';
import { setup as loanSetup } from './loanlib.mjs';
import { expectError, financeFixture, grantPermission } from './finlib.mjs';
import { newUser } from './rvlib.mjs';

const GOV = ['01', '02', '12', '21', '88'];

/** A structurally valid national id that no family member holds yet. */
export function freshMemberNid(seed = 0) {
  for (let i = 0; i < 200; i++) {
    const serial = String(Math.floor(Math.random() * 10000)).padStart(4, '0');
    const nid = `29${(seed + i) % 9}0315${GOV[(seed + i) % GOV.length]}${serial}1`; // 2 | 9y | 03 | 15 | gov | serial | 1
    if (nid.length === 14 && !sql1(`select 1 from ben."Beneficiaries" where "NationalId" = '${nid}'`)) return nid;
  }
  throw new Error('no free member national id');
}

const toArabicDigits = (s) => s.replace(/[0-9]/g, (d) => '٠١٢٣٤٥٦٧٨٩'[Number(d)]);

export default async function fam(f) {
  const s = suite('fam');
  const { admin, sk } = f.tokens;

  // ---------------- A1: the FamiliesV1 shape ----------------
  await s.proof('A1.1', 'FamiliesV1: one active head per family; the identity columns and their indexes gone; lookups seeded; sequence; IsActive never false (F6)', async () => {
    const r = sql1(`select
        (select count(*) from ben."Families"),
        (select count(*) from ben."Beneficiaries"),
        (select count(*) from ben."Families" b where b."MergedIntoId" is null and b."NameAr" not like 'KPROOF-FC-%' and (select count(*) from ben."Beneficiaries" m where m."FamilyId"=b."Id" and m."IsHead" and m."Status"=1) <> 1),
        (select count(*) from information_schema.columns where table_schema='ben' and table_name='Families' and column_name in ('NationalId','DateOfBirth')),
        (select count(*) from pg_indexes where schemaname='ben' and indexname in ('UX_Beneficiaries_NationalId','IX_Beneficiaries_NationalId_Search')),
        (select count(*) from ben."EducationStatuses") || '/' || (select count(*) from ben."WorkStatuses") || '/' || (select count(*) from ben."HealthStatuses") || '/' || (select count(*) from ben."IncomeStatuses"),
        (select last_value from ben.ben_fam_number_seq) >= (select count(*) from ben."Beneficiaries"),
        (select count(*) from ben."Beneficiaries" where not "IsActive")`);
    log(`fam A1.1: families | members | without one active head | old columns | old indexes | lookups | seq ok | IsActive=false = ${r}`);
    const [families, members, bad, cols, idx, lookups, seq, inactiveFlag] = r.split(' | ');
    eq(inactiveFlag, '0', 'FAM-A5/F6: no member has the unused convention IsActive = false (Status is the state)');
    ok(Number(members) >= Number(families), 'members >= families');
    eq(bad, '0', 'families without exactly one active head');
    eq(cols, '0', 'Beneficiaries.NationalId/DateOfBirth dropped');
    eq(idx, '0', 'old national-id indexes dropped');
    ok(lookups.split('/').every((n) => Number(n) >= 5), `lookups seeded (${lookups})`);
    eq(seq, 't', 'ben_fam_number_seq covers every member number');
  });

  await s.proof('A1.2', 'No national id repeats across all members of all families, whatever their status; every stored Egyptian national id is normalised (digits only; FC A1: a passport number is IdType 2)', async () => {
    const r = sql1(`select (select count(*) from (select "IdType", "NationalId" from ben."Beneficiaries" where "NationalId" is not null group by 1, 2 having count(*) > 1) d),
        (select count(*) from ben."Beneficiaries" where "IdType" = 1 and "NationalId" !~ '^[0-9]+$'),
        (select indexdef from pg_indexes where indexname='UX_Beneficiaries_IdNumber')`);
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
        -- SPM (S3): the runtime dev-only role «SPM-DEV-SocialWorker» lacks Members.Health on purpose (scripts/spm/dev-role.mjs)
        and h."RoleId" not in (select "Id" from hr."AspNetRoles" where "Name" = 'SPM-DEV-SocialWorker')
        -- RR: BeneficiaryOfficer never restructures a family, on purpose (RoleCatalog: a dangerous permission, managers only)
        and h."RoleId" not in (select "Id" from hr."AspNetRoles" where "Name" = 'BeneficiaryOfficer')
        and (select count(*) from hr."AspNetRoleClaims" g where g."RoleId"=h."RoleId" and g."ClaimType"='permissions'
             and g."ClaimValue" in ('Inventory.Beneficiaries.Members.Health','Inventory.Beneficiaries.Restructure')) <> 2`);
    eq(missing, '0', 'roles with Update missing a family permission');
    const counts = sql(`select r."Name", count(*) from hr."AspNetRoleClaims" c join hr."AspNetRoles" r on r."Id"=c."RoleId"
      where r."Name" in ('Admin','InventoryManager') group by 1 order by 1`);
    log(`fam A2.1: ${counts.replace(/\n/g, ' ; ')}`);
    ok(counts.includes(`Admin | ${EXPECTED_CATALOG}`) && counts.includes(`InventoryManager | ${EXPECTED_ROLE_CLAIMS.InventoryManager}`), 'Admin and InventoryManager = the pinned counts (FC A4: 204 / 77)');
  });

  const social = sql1(`select "SocialStatusId" from ben."Beneficiaries" where "FamilyId"='${f.ids.beneficiary}' and "IsHead"`); // FC A1: the head's (S1)
  const caseType = sql1(`select "CaseTypeId" from ben."FamilyCaseTypes" where "FamilyId"='${f.ids.beneficiary}' limit 1`);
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
    familyA = (await api('POST', '/api/families', admin, familyBody({
      fullNameAr: `KPROOF-FAM أسرة أ ${f.tag}`, phone: '01000000001', socialStatusId: social, declaredHouseholdSize: 5, address: 'KPROOF',
      notes: null, caseTypeIds: [caseType], priorityId: null, incomeStatusId: income, monthlyIncome: 1500.5, incomeSources: 'معاش',
      head: { fullNameAr: fatherName, relation: 'Son', gender: 'Male', nationalId: freshMemberNid(2), dateOfBirth: null, isOrphan: false, educationStatusId: null, workStatusId: work },
      members: [
        { fullNameAr: `KPROOF-FAM أم ${f.tag}`, relation: 'Wife', gender: 'Female', nationalId: freshNationalId('Female'), dateOfBirth: '1985-05-05', isOrphan: false },
        { fullNameAr: sonName, relation: 'Son', gender: 'Male', nationalId: sonNid, isOrphan: true, educationStatusId: education,
          educationDetail: 'الصف الثالث الابتدائي', healthStatusId: health, hasDisability: true, healthNotes: 'KPROOF' },
        { fullNameAr: `KPROOF-FAM ابنة ${f.tag}`, relation: 'Daughter', gender: 'Female', nationalId: freshNationalId('Female'), dateOfBirth: '2015-01-01', isOrphan: true },
      ],
    }), [201])).id;
    const members = await api('GET', `/api/families/${familyA}/beneficiaries`, admin);
    const family = legacyFamily(await api('GET', `/api/families/${familyA}`, admin));
    log(`fam A2.2: ${family.beneficiaryNumber} head ${JSON.stringify(family.head)} members ${family.membersCount}/${family.declaredHouseholdSize}; ${members.map((m) => `${m.beneficiaryNumber} ${m.relationAr}${m.isHead ? '*' : ''}`).join(', ')}`);
    eq(members.length, 4, 'four members');
    ok(/^BEN_\d+$/.test(family.beneficiaryNumber) && members.every((m) => /^BEN_FAM_\d{6}$/.test(m.beneficiaryNumber)), 'numbers');
    const head = members.find((m) => m.isHead);
    eq(head.relationAr, 'العائل', 'the head relation is forced (RD2 label «العائل»)');
    eq(head.fullNameAr, fatherName, 'head');
    eq(family.head.memberNumber, head.beneficiaryNumber, 'summary head (the alias GET keeps the FAM head shape)');
    eq(family.membersCount, 4, 'membersCount');
    eq(family.incomeStatus?.nameAr, 'بلا دخل', 'income status');
    eq(family.monthlyIncome, 1500.5, 'monthly income');
    eq(family.hasOrphans, true, 'hasOrphans');
    eq(family.hasDisabledMember, true, 'hasDisabledMember (admin holds Health)');
    ok(!('nationalId' in family) && !('dateOfBirth' in family) && !('householdSize' in family), 'nationalId/dateOfBirth/householdSize gone from the family');
    const son = members.find((m) => m.fullNameAr === sonName);
    eq(son.educationStatus?.nameAr, 'ابتدائي', 'education');
    eq(son.hasDisability, true, 'health stored');
    eq(son.identityComplete, true, 'valid id');
    ok(son.dateOfBirth !== null && son.age !== null, 'DOB derived from the id');
  });

  await s.proof('A2.3', 'Plan §9: a son of family A registered in family B -> 409 naming «(ابن)», BEN_x and the head; spaced/Arabic digits too; and while family A is inactive', async () => {
    familyB = (await api('POST', '/api/families', admin, familyBody({
      fullNameAr: `KPROOF-FAM أسرة ب ${f.tag}`, socialStatusId: social, caseTypeIds: [caseType], head: familyHead(`KPROOF-FAM رب ب ${f.tag}`),
    }), [201])).id;
    const numberA = sql1(`select "FamilyNumber" from ben."Families" where "Id"='${familyA}'`);
    const check = async (nationalId, label) => {
      const r = await request('POST', `/api/families/${familyB}/beneficiaries`, { token: admin, body: { fullNameAr: `KPROOF-FAM مكرر ${f.tag}`, relation: 'Brother', gender: 'Male', nationalId } });
      log(`  ${label}: POST members -> ${r.status} ${r.data?.title} «${r.data?.detail}» args ${JSON.stringify(r.data?.args)} existingMember ${JSON.stringify(r.data?.existingMember)}`);
      eq(r.status, 409, `${label} status`);
      eq(r.data.title, 'FamilyMember.NationalIdTaken', `${label} code`);
      ok(r.data.detail.includes(`«${sonName}» (ابن) لدى المستفيد ${numberA} — العائل: ${fatherName}`), `${label} Arabic text names the son, his family and its head`);
      eq(r.data.args?.[2], 'ابن', `${label} args relation`);
      eq(r.data.existingMember?.familyNumber, numberA, `${label} extension`);
    };
    await check(sonNid, 'as typed');
    await check(` ${sonNid.slice(0, 7)}-${sonNid.slice(7)} `, 'spaces and a dash');
    await check(toArabicDigits(sonNid), 'Arabic-Indic digits');
    // the same when the family holding the id is inactive (unique across every status)
    await api('PUT', `/api/families/${familyA}/active`, admin, { isActive: false }, [204]);
    await check(sonNid, 'family A inactive');
    // and on create, too
    const r = await request('POST', '/api/families', { token: admin, body: familyBody({ fullNameAr: `KPROOF-FAM أسرة ج ${f.tag}`, socialStatusId: social, caseTypeIds: [caseType], head: familyHead(`KPROOF-FAM ج ${f.tag}`, { nationalId: sonNid }) } )});
    eq(r.status, 409, 'create with the son\'s id');
    eq(r.data.title, 'FamilyMember.NationalIdTaken', 'create code');
    await api('PUT', `/api/families/${familyA}/active`, admin, { isActive: true }, [204]);
  });

  await s.proof('A2.4', 'Member rules: a second head 400; the head deceased 409 HeadMustBeReplaced; a member deceased 204 + event; a malformed id is refused (FC A1)', async () => {
    await expectError('POST', `/api/families/${familyB}/beneficiaries`, admin, { fullNameAr: `KPROOF-FAM رب ثان ${f.tag}`, relation: 'Head', gender: 'Male', nationalId: freshNationalId('Male') }, 400, 'FamilyMember.RelationHeadNotAllowed');
    await expectError('POST', `/api/families/${familyB}/beneficiaries`, admin, { fullNameAr: `KPROOF-FAM بلا هوية ${f.tag}`, relation: 'Son' }, 400, 'Beneficiary.IdNumberRequired'); // FC A1: the gender is derived now; the id is what is required
    const members = await api('GET', `/api/families/${familyA}/beneficiaries`, admin);
    const head = members.find((m) => m.isHead);
    await expectError('POST', `/api/families/${familyA}/beneficiaries/${head.id}/status`, admin, { status: 'Deceased', date: null, reason: 'وفاة رب الأسرة' }, 409, 'FamilyMember.HeadMustBeReplaced');
    const mother = members.find((m) => m.relation === 'Wife');
    await api('POST', `/api/families/${familyA}/beneficiaries/${mother.id}/status`, admin, { status: 'Left', date: null, reason: 'سفر للعمل بالخارج', reasonKind: 'Travel' }, [204]);
    const ev = sql1(`select "Kind" || ' ' || "ReasonKind" || ' ' || "ReasonText" || ' ' || ("Payload"->>'to') from ben."FamilyEvents" where "FamilyId"='${familyA}' order by "AtUtc" desc limit 1`);
    log(`fam A2.4: event ${ev}`);
    eq(ev, '7 4 سفر للعمل بالخارج Left', 'MemberStatusChanged event');
    const after = (legacyFamily(await api('GET', `/api/families/${familyA}`, admin))).membersCount;
    eq(after, 3, 'membersCount counts active members only');
    await api('POST', `/api/families/${familyA}/beneficiaries/${mother.id}/status`, admin, { status: 'Active', date: null, reason: 'عادت إلى الأسرة', reasonKind: 'Other' }, [204]);
    // FC A1 (ERD rule 3): a malformed national id is no longer a warning - it is refused, naming the failing part.
    await expectError('POST', `/api/families/${familyB}/beneficiaries`, admin,
      { fullNameAr: `KPROOF-FAM رقم غير صالح ${f.tag}`, relation: 'Son', gender: 'Male', nationalId: `12-${String(Date.now()).slice(-6)}` },
      400, 'Beneficiary.NationalIdInvalid');
  });

  await s.proof('A2.5', 'Plan §9 health: without Members.Health no health keys on read, a PUT ignores them, the disability filter 403; with it, all present', async () => {
    // a fresh Storekeeper (Beneficiaries.View only) given Update by override - so it can PUT - but never Health. Fresh,
    // so the shared kproof storekeeper's permissions never change.
    const skUser = await newUser(admin, 'famhealth', ['Storekeeper']);
    await grantPermission(admin, skUser, 'Inventory.Beneficiaries.Update');
    const skToken = await userToken(admin, skUser);
    const plain = await api('GET', `/api/families/${familyA}/beneficiaries`, skToken);
    const son = plain.find((m) => m.fullNameAr === sonName);
    log(`fam A2.5: storekeeper sees keys ${Object.keys(son).join(',')}`);
    ok(!('healthStatus' in son) && !('hasDisability' in son) && !('healthNotes' in son), 'no health keys');
    ok(!('hasDisabledMember' in (legacyFamily(await api('GET', `/api/families/${familyA}`, skToken)))), 'no hasDisabledMember on the family');
    await expectError('GET', '/api/families?hasDisabledMember=true', skToken, undefined, 403, 'Family.HealthFilterForbidden');
    await api('PUT', `/api/families/${familyA}/beneficiaries/${son.id}`, skToken, {
      fullNameAr: sonName, relation: 'Son', gender: 'Male', nationalId: sonNid, dateOfBirth: son.dateOfBirth, isOrphan: true,
      educationStatusId: education, educationDetail: 'الصف الرابع الابتدائي', workStatusId: null, healthStatusId: null, hasDisability: false, healthNotes: 'تغيير',
    }, [204]);
    const stored = sql1(`select coalesce("HealthStatusId"::text,'∅') || ' ' || "HasDisability" || ' ' || coalesce("HealthNotes",'∅') || ' ' || "EducationDetail" from ben."Beneficiaries" where "Id"='${son.id}'`);
    log(`fam A2.5: after the storekeeper's PUT: ${stored}`);
    eq(stored, `${health} true KPROOF الصف الرابع الابتدائي`, 'health ignored, the rest applied');
    const full = (await api('GET', `/api/families/${familyA}/beneficiaries`, admin)).find((m) => m.id === son.id);
    ok('healthStatus' in full && full.hasDisability === true && full.healthNotes === 'KPROOF', 'admin sees health');
  });

  await s.proof('A2.6', 'Search: a member\'s name, BEN_FAM_ number and national id each find the family (matchedMember); global search too', async () => {
    const son = (await api('GET', `/api/families/${familyA}/beneficiaries`, admin)).find((m) => m.fullNameAr === sonName);
    for (const [label, text] of [['name', `ابن ${f.tag}`], ['member number', son.beneficiaryNumber], ['national id (Arabic digits)', toArabicDigits(sonNid.slice(3, 11))]]) {
      const list = (await api('GET', `/api/families?includeInactive=true&searchText=${encodeURIComponent(text)}`, admin)).map(legacyFamily);
      const hit = list.find((b) => b.id === familyA);
      log(`  search ${label} «${text}»: ${list.length} rows; family A ${hit ? `matchedMember ${JSON.stringify(hit.matchedMember)}` : 'missing'}`);
      ok(hit && hit.matchedMember?.id === son.id, `${label} finds family A through the son`);
    }
    const own = (await api('GET', `/api/families?searchText=${encodeURIComponent(`أسرة أ ${f.tag}`)}`, admin)).find((b) => b.id === familyA);
    ok(own && !('matchedMember' in own), 'a match on the family itself has no matchedMember');
    const g = await api('GET', `/api/search?q=${encodeURIComponent(son.beneficiaryNumber)}`, admin);
    const group = (g.groups ?? g).find?.((x) => x.key === 'beneficiaries');
    log(`  global search ${son.beneficiaryNumber}: ${JSON.stringify(group)}`);
    ok(group && group.items.some((i) => i.id === familyA), 'global search finds the family');
  });

  await s.proof('A2.7', 'List filters incomeStatusId, hasOrphans, educationStatusId, hasDisabledMember; sort=membersCount', async () => {
    const ids = async (q) => (await api('GET', `/api/families?includeInactive=true&${q}`, admin)).map(legacyFamily).map((b) => b.id);
    ok((await ids(`incomeStatusId=${income}`)).includes(familyA), 'income filter');
    ok(!(await ids(`incomeStatusId=${income}`)).includes(familyB), 'income filter excludes B');
    ok((await ids('hasOrphans=true')).includes(familyA) && (await ids('hasOrphans=false')).includes(familyB), 'orphans filter');
    ok((await ids(`educationStatusId=${education}`)).includes(familyA), 'education filter');
    ok((await ids('hasDisabledMember=true')).includes(familyA) && !(await ids('hasDisabledMember=true')).includes(familyB), 'disability filter');
    const sorted = (await api('GET', '/api/families?includeInactive=true&sort=membersCount', admin)).map(legacyFamily);
    ok(sorted.every((b, i) => i === 0 || sorted[i - 1].membersCount >= b.membersCount), 'membersCount descending');
    log(`fam A2.7: sort=membersCount first ${sorted.slice(0, 3).map((b) => `${b.beneficiaryNumber}:${b.membersCount}`).join(', ')}`);
    await expectError('GET', '/api/families?sort=bogus', admin, undefined, 400);
  });

  await s.proof('A2.8', 'The 4 lookups: admin CRUD and pickers; deleting an inactive unlinked family removes its members, and the snapshot lists them', async () => {
    for (const route of ['education-statuses', 'work-statuses', 'health-statuses', 'income-statuses']) {
      const id = (await api('POST', `/api/${route}`, admin, { nameAr: `KPROOF-FAM ${route} ${f.tag}` }, [201])).id;
      await api('PUT', `/api/${route}/${id}`, admin, { nameAr: `KPROOF-FAM ${route} ${f.tag}`, isActive: false }, [204]);
      const picker = await api('GET', `/api/families/lookups/${route}?includeInactive=true`, sk);
      ok(picker.some((x) => x.id === id && x.isActive === false), `${route} picker`);
      await expectError('POST', `/api/${route}`, sk, { nameAr: 'x' }, 403);
    }
    const gone = (await api('POST', '/api/families', admin, familyBody({
      fullNameAr: `KPROOF-FAM للحذف ${f.tag}`, socialStatusId: social, caseTypeIds: [caseType], head: familyHead(`KPROOF-FAM رب للحذف ${f.tag}`),
      members: [{ fullNameAr: `KPROOF-FAM فرد للحذف ${f.tag}`, relation: 'Son', gender: 'Male', nationalId: freshNationalId('Male') }],
    }), [201])).id;
    await api('PUT', `/api/families/${gone}/active`, admin, { isActive: false }, [204]);
    await api('DELETE', `/api/families/${gone}`, admin, undefined, [204]);
    const left = sql1(`select count(*) from ben."Beneficiaries" where "FamilyId"='${gone}'`);
    const snap = sql1(`select old_values->'deleteSnapshot'->'members' from shared.audit_logs where entity_name in ('Family','Beneficiary') and entity_id='${gone}' and action=3`);
    log(`fam A2.8: members left ${left}; snapshot members ${snap}`);
    eq(left, '0', 'members deleted with the family');
    ok(snap.includes(`KPROOF-FAM فرد للحذف ${f.tag}`) && snap.includes('العائل'), 'the snapshot lists both members');
  });

  // ---------------- A3: Sponsorships.MemberId + IFamilyMemberUsageProbe ----------------
  const sponsorshipBody = (familyId, beneficiaryId, label) => ({
    sponsorSupplierId: f.ids.donor, familyId, fundId: null, categoryId: null, amount: 500, preset: 'Monthly', intervalUnit: null,
    intervalCount: null, startDate: sql1('select current_date'), endDate: null, purpose: `KPROOF-FAM كفالة ${label} ${f.tag}`, notes: null, beneficiaryId,
  });
  let sonId;
  let sponsored;

  await s.proof('A3.1', 'A sponsorship naming the orphan son: list and detail carry member; ?beneficiaryId= filters; a family sponsorship has member null', async () => {
    const members = await api('GET', `/api/families/${familyA}/beneficiaries`, admin);
    sonId = members.find((m) => m.fullNameAr === sonName).id;
    sponsored = (await api('POST', '/api/finance/sponsorships', admin, sponsorshipBody(familyA, sonId, 'يتيم'), [201])).id;
    await api('POST', `/api/finance/sponsorships/${sponsored}/activate`, admin, undefined, [204]);
    const whole = (await api('POST', '/api/finance/sponsorships', admin, sponsorshipBody(familyA, null, 'أسرة'), [201])).id;
    const detail = await api('GET', `/api/finance/sponsorships/${sponsored}`, admin);
    log(`fam A3.1: detail member ${JSON.stringify(detail.member)}; db MemberId ${sql1(`select "BeneficiaryId" from fin."Sponsorships" where "Id"='${sponsored}'`)}`);
    eq(detail.member?.id, sonId, 'detail member');
    eq(detail.member?.relationAr, 'ابن', 'relation');
    eq(detail.member?.isOrphan, true, 'orphan');
    ok(/^BEN_FAM_\d{6}$/.test(detail.member?.number ?? ''), 'member number');
    const page = await api('GET', `/api/finance/sponsorships?beneficiaryId=${sonId}&size=200`, admin);
    log(`fam A3.1: ?beneficiaryId -> ${page.totalCount} row(s): ${page.items.map((x) => `${x.number}:${x.member?.fullNameAr}`).join(', ')}`);
    ok(page.items.length >= 1 && page.items.every((x) => x.member?.id === sonId), 'beneficiaryId filter');
    const family = (await api('GET', `/api/finance/sponsorships?familyId=${familyA}&size=200`, admin)).items;
    eq(family.find((x) => x.id === whole)?.member, null, 'a whole-family sponsorship has member null');
  });

  // FAM-A5 (F1): a Draft naming the member now blocks the status change itself, so the "member left after the draft"
  // case is reached through a PUT of a member-less draft instead (the activate re-check stays as defence in depth).
  await s.proof('A3.2', 'Plan §9: a member of another family 409 MemberNotInFamily; a member who left 409 MemberInactive (create, and a draft PUT)', async () => {
    const otherMember = (await api('GET', `/api/families/${familyB}/beneficiaries`, admin))[0].id;
    await expectError('POST', '/api/finance/sponsorships', admin, sponsorshipBody(familyA, otherMember, 'غريب'), 409, 'Sponsorship.MemberNotInFamily');
    await expectError('POST', '/api/finance/sponsorships', admin, sponsorshipBody(familyA, '00000000-0000-0000-0000-00000000f001', 'مجهول'), 409, 'Sponsorship.MemberNotInFamily');
    const daughter = (await api('GET', `/api/families/${familyA}/beneficiaries`, admin)).find((m) => m.relation === 'Daughter');
    const draft = (await api('POST', '/api/finance/sponsorships', admin, sponsorshipBody(familyA, null, 'ابنة'), [201])).id;
    await api('POST', `/api/families/${familyA}/beneficiaries/${daughter.id}/status`, admin, { status: 'Left', date: null, reason: 'انتقلت للإقامة مع الجدة', reasonKind: 'Other' }, [204]);
    await expectError('POST', '/api/finance/sponsorships', admin, sponsorshipBody(familyA, daughter.id, 'ابنة 2'), 409, 'Sponsorship.MemberInactive');
    await expectError('PUT', `/api/finance/sponsorships/${draft}`, admin, sponsorshipBody(familyA, daughter.id, 'ابنة'), 409, 'Sponsorship.MemberInactive');
    await api('POST', `/api/families/${familyA}/beneficiaries/${daughter.id}/status`, admin, { status: 'Active', date: null, reason: 'عادت إلى الأسرة', reasonKind: 'Other' }, [204]);
    await api('PUT', `/api/finance/sponsorships/${draft}`, admin, sponsorshipBody(familyA, daughter.id, 'ابنة'), [204]);
    await api('POST', `/api/finance/sponsorships/${draft}/activate`, admin, undefined, [204]);
    log(`fam A3.2: the draft took the member and activated once she was active again: ${sql1(`select "Status" || ' ' || "BeneficiaryId" from fin."Sponsorships" where "Id"='${draft}'`)}`);
  });

  await s.proof('A3.3', 'A Draft\'s beneficiaryId changes and clears through PUT', async () => {
    const draft = (await api('POST', '/api/finance/sponsorships', admin, sponsorshipBody(familyA, sonId, 'تعديل'), [201])).id;
    const mother = (await api('GET', `/api/families/${familyA}/beneficiaries`, admin)).find((m) => m.relation === 'Wife').id;
    await api('PUT', `/api/finance/sponsorships/${draft}`, admin, sponsorshipBody(familyA, mother, 'تعديل'), [204]);
    eq(sql1(`select "BeneficiaryId" from fin."Sponsorships" where "Id"='${draft}'`), mother, 'changed');
    await api('PUT', `/api/finance/sponsorships/${draft}`, admin, sponsorshipBody(familyA, null, 'تعديل'), [204]);
    eq(sql1(`select coalesce("BeneficiaryId"::text,'∅') from fin."Sponsorships" where "Id"='${draft}'`), '∅', 'cleared');
    await api('POST', `/api/finance/sponsorships/${draft}/cancel`, admin, { reason: 'KPROOF FAM-A3' }, [204]);
  });

  await s.proof('A3.4', 'Member DELETE: the head 409; a sponsored member 409 FamilyMember.InUse; an unlinked member 204 with a Delete snapshot', async () => {
    const members = await api('GET', `/api/families/${familyA}/beneficiaries`, admin);
    await expectError('DELETE', `/api/families/${familyA}/beneficiaries/${members.find((m) => m.isHead).id}`, admin, undefined, 409, 'FamilyMember.HeadCannotBeDeleted');
    const inUse = await expectError('DELETE', `/api/families/${familyA}/beneficiaries/${sonId}`, admin, undefined, 409, 'FamilyMember.InUse');
    ok(inUse.detail.includes('كفالات: 1') && inUse.usages?.[0]?.count === 1, 'the sponsorship is named');
    const mistake = (await api('POST', `/api/families/${familyA}/beneficiaries`, admin, { fullNameAr: `KPROOF-FAM خطأ إدخال ${f.tag}`, relation: 'Other', relationOther: 'ابن عم', gender: 'Male', nationalId: freshNationalId('Male') }, [201])).id;
    await api('DELETE', `/api/families/${familyA}/beneficiaries/${mistake}`, admin, undefined, [204]);
    const left = sql1(`select count(*) from ben."Beneficiaries" where "Id"='${mistake}'`);
    const snap = sql1(`select old_values->'deleteSnapshot' from shared.audit_logs where entity_name in ('FamilyMember','Beneficiary') and entity_id='${mistake}' and action=3`);
    log(`fam A3.4: rows left ${left}; snapshot ${snap}`);
    eq(left, '0', 'deleted');
    ok(snap.includes(`KPROOF-FAM خطأ إدخال ${f.tag}`) && snap.includes('ابن عم'), 'snapshot');
  });

  // ---------------- A4: restructure, the Finance handlers, blockers ----------------
  const makeFamily = async (label, members = []) => {
    const id = (await api('POST', '/api/families', admin, familyBody({
      fullNameAr: `KPROOF-FAM ${label} ${f.tag}`, socialStatusId: social, caseTypeIds: [caseType],
      head: familyHead(`KPROOF-FAM رب ${label} ${f.tag}`),
      members: members.map(([name, relation, gender]) => ({ fullNameAr: `KPROOF-FAM ${name} ${label} ${f.tag}`, relation, gender, nationalId: freshNationalId(gender) })),
    }), [201])).id;
    const rows = await api('GET', `/api/families/${id}/beneficiaries`, admin);
    const by = (rel) => rows.find((m) => m.relation === rel);
    return { id, rows, head: rows.find((m) => m.isHead), by };
  };
  const reason = (kind = 'Other', text = 'KPROOF-FAM إعادة هيكلة') => ({ reasonKind: kind, reasonText: text });
  const memberRow = (id) => sql1(`select "FamilyId" || ' | ' || case when "IsHead" then 't' else 'f' end || ' | ' || "Relation" || ' | ' || "Status" || ' | ' || "BeneficiaryNumber" from ben."Beneficiaries" where "Id"='${id}'`);
  const sponsorshipFamily = (id) => sql1(`select "FamilyId" from fin."Sponsorships" where "Id"='${id}'`);
  const historyRows = (id) => sql(`select "Kind" || ':' || "Outcome" || ':' || "SourceEventId" || ':' || coalesce("Note", '') from fin."SponsorshipEvents" where "SponsorshipId"='${id}' order by "AtUtc", "Id"`);
  const lastEvent = (familyId, kind) => sql1(`select "Id" from ben."FamilyEvents" where "FamilyId"='${familyId}' and "Kind"=${kind} order by "AtUtc" desc, "Id" desc limit 1`);
  const outboxOf = (familyEventId) => sql1(`select id || ' | ' || coalesce(processed_utc::text, 'null') || ' | ' || attempts || ' | ' || coalesce(error, '') from shared.outbox_messages where type like 'Finance.Contracts.Events.Family%' and content->>'familyEventId' = '${familyEventId}'`);
  const processed = (familyEventId, label) => waitFor(() => { const r = outboxOf(familyEventId); return r && !r.split(' | ')[1].includes('null') ? r : null; }, `outbox ${label} processed`);
  const activeSponsorship = async (familyId, beneficiaryId, label) => {
    const id = (await api('POST', '/api/finance/sponsorships', admin, sponsorshipBody(familyId, beneficiaryId, label), [201])).id;
    await api('POST', `/api/finance/sponsorships/${id}/activate`, admin, undefined, [204]);
    return id;
  };

  let headFamily;
  await s.proof('A4.1', 'Plan §9 head change on a death: the wife becomes head, the old head Deceased, relations re-set, the family renamed, one HeadChanged event', async () => {
    headFamily = await makeFamily('وفاة', [['زوجة', 'Wife', 'Female'], ['ابن', 'Son', 'Male']]);
    const { head, by } = headFamily;
    const wife = by('Wife');
    const son = by('Son');
    await expectError('POST', `/api/families/${headFamily.id}/head`, admin, {
      newHeadMemberId: wife.id, oldHeadStatus: 'Deceased', ...reason('Death', 'و'), relations: [],
    }, 400);
    await expectError('POST', `/api/families/${headFamily.id}/head`, admin, {
      newHeadMemberId: wife.id, oldHeadStatus: 'Deceased', ...reason('Death', 'وفاة رب الأسرة'), relations: [{ beneficiaryId: son.id, relation: 'Son' }],
    }, 400, 'Family.RelationsIncomplete');
    await expectError('POST', `/api/families/${headFamily.id}/head`, sk, {
      newHeadMemberId: wife.id, oldHeadStatus: 'Deceased', ...reason('Death', 'وفاة رب الأسرة'), relations: [],
    }, 403);
    await api('POST', `/api/families/${headFamily.id}/head`, admin, {
      newHeadMemberId: wife.id, oldHeadStatus: 'Deceased', ...reason('Death', 'وفاة رب الأسرة'),
      relations: [{ beneficiaryId: head.id, relation: 'Husband' }, { beneficiaryId: son.id, relation: 'Son' }], updateFamilyName: true,
    }, [204]);
    log(`fam A4.1: old head ${memberRow(head.id)} | wife ${memberRow(wife.id)} | son ${memberRow(son.id)}`);
    eq(memberRow(head.id).split(' | ').slice(1, 4).join('/'), 'f/2/2', 'old head: not head, Husband, Deceased');
    eq(memberRow(wife.id).split(' | ').slice(1, 4).join('/'), 't/1/1', 'wife: head, Head, Active');
    const family = legacyFamily(await api('GET', `/api/families/${headFamily.id}`, admin));
    eq(family.fullNameAr, wife.fullNameAr, 'the family took the new head\'s name');
    eq(family.head.memberId, wife.id, 'summary head');
    eq(sql1(`select count(*) from ben."FamilyEvents" where "FamilyId"='${headFamily.id}' and "Kind"=1`), '1', 'one HeadChanged event');
    const ev = (await api('GET', `/api/families/${headFamily.id}/events`, sk))[0];
    log(`fam A4.1: events[0] ${ev.kind} ${ev.kindAr} ${ev.reasonAr} «${ev.reasonText}» by ${ev.actorNameAr}; toHead ${ev.payload.toHead.fullNameAr}`);
    eq(ev.kind, 'HeadChanged', 'event kind');
    eq(ev.payload.toHead.id, wife.id, 'payload toHead');
    eq(ev.payload.oldHeadStatus, 'Deceased', 'payload old head status');
  });

  await s.proof('A4.2', 'A family whose only active member dies with no replacement: the status route 409 HeadMustBeReplaced, the head route 409 NewHeadInvalid', async () => {
    const lone = await makeFamily('وحيد');
    await expectError('POST', `/api/families/${lone.id}/beneficiaries/${lone.head.id}/status`, admin, { status: 'Deceased', date: null, reason: 'وفاة', reasonKind: 'Death' }, 409, 'FamilyMember.HeadMustBeReplaced');
    await expectError('POST', `/api/families/${lone.id}/head`, admin, { newHeadMemberId: lone.head.id, oldHeadStatus: 'Deceased', ...reason('Death', 'وفاة رب الأسرة'), relations: [] }, 409, 'Family.NewHeadInvalid');
    eq(memberRow(lone.head.id).split(' | ').slice(1, 4).join('/'), 't/1/1', 'the head is unchanged');
  });

  let split;
  let splitSponsorship;
  let splitSkipped;
  await s.proof('A4.3', 'Plan §9 split: the married son leaves for a new family (new BEN_, his BEN_FAM_ kept); his Active sponsorship follows (outbox → Finance), a Cancelled one stays (Skipped)', async () => {
    split = await makeFamily('فصل', [['زوجة', 'Wife', 'Female'], ['ابن متزوج', 'Son', 'Male'], ['ابنة', 'Daughter', 'Female']]);
    const son = split.by('Son');
    splitSponsorship = await activeSponsorship(split.id, son.id, 'ابن متزوج');
    splitSkipped = (await api('POST', '/api/finance/sponsorships', admin, sponsorshipBody(split.id, son.id, 'ملغاة'), [201])).id;
    await api('POST', `/api/finance/sponsorships/${splitSkipped}/cancel`, admin, { reason: 'KPROOF FAM-A4' }, [204]);
    const numberBefore = son.beneficiaryNumber;
    const r = await api('POST', `/api/families/${split.id}/beneficiaries/move`, admin, {
      beneficiaryIds: [son.id], ...reason('Marriage', 'زواج الابن واستقلاله'), relations: [],
      target: { existingFamilyId: null, newFamily: { nameAr: `KPROOF-FAM أسرة الابن ${f.tag}`, phone: null, declaredHouseholdSize: 1,
        address: null, notes: null, caseTypeIds: [caseType], priorityId: null, incomeStatusId: null, monthlyIncome: null, incomeSources: null, headMemberId: son.id } },
    });
    log(`fam A4.3: move -> ${JSON.stringify(r)}; son now ${memberRow(son.id)}`);
    ok(/^BEN_\d+$/.test(r.targetFamilyNumber), 'a new BEN_ number');
    const [fam, isHead, rel, , number] = memberRow(son.id).split(' | ');
    eq(fam, r.targetFamilyId, 'the son is in the new family');
    eq(`${isHead}/${rel}`, 't/1', 'he heads it');
    eq(number, numberBefore, 'his BEN_FAM_ number is kept');
    eq(sql1(`select count(*) from ben."Beneficiaries" where "FamilyId"='${split.id}' and "IsHead" and "Status"=1`), '1', 'the source keeps one active head');
    const splitEvent = lastEvent(split.id, 4);
    ok(splitEvent && lastEvent(r.targetFamilyId, 3), 'Split on the source, MembersMovedIn on the target');
    log(`fam A4.3: outbox ${await processed(splitEvent, 'FamilyMembersMoved')}`);
    eq(sponsorshipFamily(splitSponsorship), r.targetFamilyId, 'the Active sponsorship followed the son');
    eq(sponsorshipFamily(splitSkipped), split.id, 'the Cancelled one stayed');
    log(`fam A4.3: history active ${historyRows(splitSponsorship).replace(/\n/g, ' ; ')} | cancelled ${historyRows(splitSkipped).replace(/\n/g, ' ; ')}`);
    ok(historyRows(splitSponsorship).startsWith(`1:1:${splitEvent}`), 'an Applied history row');
    ok(historyRows(splitSkipped).startsWith(`1:2:${splitEvent}`), 'a Skipped history row');
    const detail = await api('GET', `/api/finance/sponsorships/${splitSponsorship}`, admin);
    log(`fam A4.3: detail history ${JSON.stringify(detail.history)}`);
    eq(detail.history?.length, 1, 'detail history');
    eq(detail.history[0].outcome, 'Applied', 'history outcome');
    eq(detail.history[0].toFamilyId, r.targetFamilyId, 'history target');
    eq(detail.familyId, r.targetFamilyId, 'detail beneficiary');
  });

  await s.proof('A4.4', 'Moving the head needs a replacement (409 HeadMoveNeedsReplacement); with one, the source gets its new head and a HeadChanged event', async () => {
    const src = await makeFamily('نقل رب', [['زوجة', 'Wife', 'Female'], ['ابن', 'Son', 'Male']]);
    const dest = await makeFamily('أسرة مستقبلة');
    await expectError('POST', `/api/families/${src.id}/beneficiaries/move`, admin, {
      beneficiaryIds: [src.head.id], target: { existingFamilyId: dest.id, newFamily: null }, relations: [{ beneficiaryId: src.head.id, relation: 'Brother' }], ...reason('Divorce', 'انفصال'),
    }, 409, 'Family.HeadMoveNeedsReplacement');
    await expectError('POST', `/api/families/${src.id}/beneficiaries/move`, admin, {
      beneficiaryIds: [src.head.id], target: { existingFamilyId: src.id, newFamily: null }, relations: [{ beneficiaryId: src.head.id, relation: 'Brother' }], ...reason('Divorce', 'انفصال'),
    }, 400, 'Family.SameFamily');
    const wife = src.by('Wife');
    await api('POST', `/api/families/${src.id}/beneficiaries/move`, admin, {
      beneficiaryIds: [src.head.id], target: { existingFamilyId: dest.id, newFamily: null }, relations: [{ beneficiaryId: src.head.id, relation: 'Brother' }],
      sourceNewHeadId: wife.id, sourceRelations: [{ beneficiaryId: src.by('Son').id, relation: 'Son' }], ...reason('Divorce', 'انفصال'),
    });
    log(`fam A4.4: moved head ${memberRow(src.head.id)} | new source head ${memberRow(wife.id)}`);
    eq(memberRow(src.head.id).split(' | ').slice(0, 3).join('/'), `${dest.id}/f/8`, 'the old head is a Brother in the target');
    eq(memberRow(wife.id).split(' | ').slice(1, 3).join('/'), 't/1', 'the wife heads the source');
    ok(lastEvent(src.id, 1) && lastEvent(src.id, 2) && lastEvent(dest.id, 3), 'HeadChanged + MembersMovedOut on the source, MembersMovedIn on the target');
    eq(sql1(`select count(*) from ben."Beneficiaries" where "FamilyId"='${dest.id}' and "IsHead" and "Status"=1`), '1', 'the target keeps its one head');
  });

  let mergeA;
  let mergeB;
  let mergeFamilySponsorship;
  let mergeMemberSponsorship;
  let mergeEvent;
  await s.proof('A4.5', 'Plan §9 merge B → A: B inactive with mergedInto, its members in A, its sponsorships retargeted (outbox), its distribution history kept on B; B can\'t be reactivated or deleted', async () => {
    mergeA = await makeFamily('دمج هدف', [['زوجة', 'Wife', 'Female']]);
    mergeB = await makeFamily('دمج مصدر', [['ابن', 'Son', 'Male']]);
    const bSon = mergeB.by('Son');
    mergeFamilySponsorship = await activeSponsorship(mergeB.id, null, 'أسرة مدمجة');
    mergeMemberSponsorship = await activeSponsorship(mergeB.id, bSon.id, 'ابن مدمج');
    // INV2-S4: a distribution is an Issue/Family stock entry; history = a submitted then cancelled one.
    const PH = await f.product('FAM-HIST');
    await f.receipt(f.ids.main, [[PH, 1]], { supplierId: f.ids.donor });
    const dist = (await f.familyIssue(mergeB.id, [[PH, 1]])).id;
    await f.cancelEntry(dist);
    await expectError('POST', `/api/families/${mergeB.id}/merge`, admin, { intoFamilyId: mergeB.id, relations: [], ...reason() }, 400, 'Family.SameFamily');
    await expectError('POST', `/api/families/${mergeB.id}/merge`, admin, { intoFamilyId: mergeA.id, relations: [{ beneficiaryId: bSon.id, relation: 'Grandson' }], ...reason() }, 400, 'Family.RelationsIncomplete');
    await api('POST', `/api/families/${mergeB.id}/merge`, admin, {
      intoFamilyId: mergeA.id, relations: [{ beneficiaryId: mergeB.head.id, relation: 'Brother' }, { beneficiaryId: bSon.id, relation: 'Other', relationOther: 'ابن أخ' }], ...reason('Other', 'تسجيل مكرر لنفس الأسرة'),
    }, [204]);
    const b = sql1(`select case when "IsActive" then 't' else 'f' end || ' | ' || coalesce("MergedIntoId"::text, '∅') from ben."Families" where "Id"='${mergeB.id}'`);
    log(`fam A4.5: B ${b}; B head ${memberRow(mergeB.head.id)}; B son ${memberRow(bSon.id)}`);
    eq(b, `f | ${mergeA.id}`, 'B inactive, merged into A');
    eq(memberRow(mergeB.head.id).split(' | ').slice(0, 3).join('/'), `${mergeA.id}/f/8`, 'B\'s head is an ordinary member of A');
    eq(memberRow(bSon.id).split(' | ')[0], mergeA.id, 'B\'s son is in A');
    eq(sql1(`select count(*) from ben."Beneficiaries" where "FamilyId"='${mergeA.id}' and "IsHead" and "Status"=1`), '1', 'A keeps one head');
    mergeEvent = lastEvent(mergeB.id, 5);
    ok(mergeEvent && lastEvent(mergeA.id, 6), 'MergedInto on B, MergedFrom on A');
    log(`fam A4.5: outbox ${await processed(mergeEvent, 'FamilyMerged')}`);
    eq(sponsorshipFamily(mergeFamilySponsorship), mergeA.id, 'the family sponsorship moved to A');
    eq(sponsorshipFamily(mergeMemberSponsorship), mergeA.id, 'the member sponsorship moved to A');
    eq(sql1(`select "FamilyId" from inv."StockEntries" where "Id"='${dist}'`), mergeB.id, 'the distribution history stays on B');
    const summary = legacyFamily(await api('GET', `/api/families/${mergeB.id}`, admin));
    eq(summary.mergedInto?.id, mergeA.id, 'summary mergedInto');
    const list = (await api('GET', `/api/families?includeInactive=true&mergedIntoId=${mergeA.id}`, admin)).map(legacyFamily);
    ok(list.some((x) => x.id === mergeB.id), 'the mergedIntoId filter');
    await expectError('PUT', `/api/families/${mergeB.id}/active`, admin, { isActive: true }, 409, 'Family.MergedCannotActivate');
    const del = await expectError('DELETE', `/api/families/${mergeB.id}`, admin, undefined, 409, 'Beneficiary.InUse');
    log(`fam A4.5: delete of the merged family -> ${del.detail}`);
    ok(del.detail.includes('دمج أسر'), 'the merge is named');
    await expectError('POST', `/api/families/${mergeB.id}/merge`, admin, { intoFamilyId: mergeA.id, relations: [], ...reason() }, 409, 'Family.AlreadyMerged');
  });

  await s.proof('A4.6', 'Merge blockers: draft distribution / return / meal line -> 409 MergePendingDocuments naming each; an open loan -> 409 MergeOpenLoan, and the head can\'t move (MemberHasOpenLoan)', async () => {
    const c = await makeFamily('عوائق', [['ابن', 'Son', 'Male']]);
    const dest = await makeFamily('عوائق هدف');
    // INV2-S4: draft stock entries (Issue/Family and Receipt/FamilyReturn).
    const PB = await f.product('FAM-BLOCK');
    const dist = (await f.familyIssue(c.id, [[PB, 1]], { submit: false })).id;
    const ret = (await f.familyReturn(c.id, [[PB, 1]], { submit: false })).id;
    const P = await f.product('FAM-A4');
    const meal = await f.meal('FAM-A4', [[P, 1]]);
    const md = (await api('POST', '/api/meal-distributions', f.tokens.km, { kitchenId: f.ids.kitchen, date: today(), mode: 'Beneficiaries', recipientNote: 'KPROOF-FAM' })).id;
    await api('POST', `/api/meal-distributions/${md}/lines`, f.tokens.km, { mealId: meal, qty: 1, familyId: c.id });
    const body = { intoFamilyId: dest.id, relations: c.rows.map((m) => ({ beneficiaryId: m.id, relation: 'Other', relationOther: 'قريب' })), ...reason() };
    const blockers = await api('GET', `/api/families/${c.id}/restructure-blockers`, admin);
    log(`fam A4.6: blockers ${JSON.stringify(blockers.filter((b) => b.count > 0))}`);
    const pending = await expectError('POST', `/api/families/${c.id}/merge`, admin, body, 409, 'Family.MergePendingDocuments');
    log(`fam A4.6: merge -> ${pending.detail}`);
    for (const code of ['draftDistribution', 'draftReturn', 'draftMealLine']) ok(pending.blockers?.some((b) => b.code === code && b.count === 1), `blocker ${code}`);
    await api('DELETE', `/api/inventory/stock-entries/${dist}`, admin, undefined, [204]);
    await api('DELETE', `/api/inventory/stock-entries/${ret}`, admin, undefined, [204]);
    await api('PUT', `/api/meal-distributions/${md}/cancel`, f.tokens.km, undefined, [204]);
    eq((await api('GET', `/api/families/${c.id}/restructure-blockers`, admin)).filter((b) => b.count > 0).length, 0, 'no blocker once cancelled');

    const places = await loanSetup(f, admin, 'FAM');
    const product = (await api('POST', '/api/finance/loans/products', admin, { nameAr: `KPROOF-FAM منتج ${f.tag}`, amount: 1000, discountRate: 0, months: 10, notes: null })).id;
    const borrower = (await api('POST', '/api/finance/borrowers', admin, {
      fullName: `KPROOF-FAM مقترض ${f.tag}`, nationalId: freshMemberNid(3), phone: null, centerId: places.center, villageId: places.village, familyId: c.id, notes: null,
    })).id;
    const loan = (await api('POST', '/api/finance/loans', admin, { borrowerId: borrower, newBorrower: null, productId: product, projectId: places.project, registrationDate: today(), executionDateOverride: null, guarantor: null, notes: null }, [201])).id;
    log(`fam A4.6: loan status ${sql1(`select "Status" from fin."Loans" where "Id"='${loan}'`)}`);
    const loanErr = await expectError('POST', `/api/families/${c.id}/merge`, admin, body, 409, 'Family.MergeOpenLoan');
    ok(loanErr.blockers?.some((b) => b.code === 'openLoan' && b.count === 1), 'openLoan in the blockers');
    await expectError('POST', `/api/families/${c.id}/beneficiaries/move`, admin, {
      beneficiaryIds: [c.head.id], target: { existingFamilyId: dest.id, newFamily: null }, relations: [{ beneficiaryId: c.head.id, relation: 'Brother' }],
      sourceNewHeadId: c.by('Son').id, sourceRelations: [], ...reason(),
    }, 409, 'Family.MemberHasOpenLoan');
    await api('POST', `/api/finance/loans/${loan}/cancel`, admin, { reason: 'KPROOF-FAM' }, [204]);
    eq((await api('GET', `/api/families/${c.id}/restructure-blockers`, admin)).filter((b) => b.count > 0).length, 0, 'no blocker once the loan is cancelled');
    eq(sql1(`select "IsActive" from ben."Families" where "Id"='${c.id}'`), 't', 'nothing merged');
  });

  await s.proof('A4.7', 'Idempotency: the merge event replayed (processed_utc reset), then replayed with its inbox rows deleted - no second change, one history row per sponsorship', async () => {
    const id = outboxOf(mergeEvent).split(' | ')[0];
    const before = `${historyRows(mergeFamilySponsorship)} / ${historyRows(mergeMemberSponsorship)}`;
    sql(`update shared.outbox_messages set processed_utc = null where id = '${id}'`);
    log(`fam A4.7: replay 1 ${await processed(mergeEvent, 'replay')}`);
    const deleted = sql(`delete from shared.inbox_messages where event_id = '${id}' returning handler_name`);
    sql(`update shared.outbox_messages set processed_utc = null where id = '${id}'`);
    log(`fam A4.7: inbox rows deleted ${deleted.replace(/\n/g, ', ')}; replay 2 ${await processed(mergeEvent, 'replay 2')}`);
    eq(`${historyRows(mergeFamilySponsorship)} / ${historyRows(mergeMemberSponsorship)}`, before, 'history unchanged');
    eq(sql1(`select count(*) from fin."SponsorshipEvents" where "SourceEventId"='${mergeEvent}'`), '2', 'one row per sponsorship');
    eq(sponsorshipFamily(mergeFamilySponsorship), mergeA.id, 'still in A');
  });

  await s.proof('A4.8', 'R3: a late FamilyMembersMoved from B (already merged) leaves the sponsorship in A (Skipped); a move landing on merged B lands on A', async () => {
    const type = sql1(`select type from shared.outbox_messages where type like 'Finance.Contracts.Events.FamilyMembersMoved,%' limit 1`);
    // the integration event keeps its FAM shape (never renamed - K0): its person list is still `memberIds`
    const inject = (familyEventId, memberIds, from, to) => {
      const eventId = sql1('select gen_random_uuid()');
      const content = JSON.stringify({ eventId, occurredAtUtc: new Date().toISOString(), familyEventId, memberIds, fromFamilyId: from, toFamilyId: to });
      sql(`insert into shared.outbox_messages (id, type, content, occurred_utc, attempts) values ('${eventId}', '${type}', '${content}'::jsonb, now(), 0)`);
    };
    const stale = sql1('select gen_random_uuid()');
    inject(stale, [mergeB.by('Son').id], mergeB.id, split.id);
    log(`fam A4.8: stale move ${await processed(stale, 'stale move')}`);
    eq(sponsorshipFamily(mergeMemberSponsorship), mergeA.id, 'the sponsorship stays in A');
    log(`fam A4.8: history ${historyRows(mergeMemberSponsorship).replace(/\n/g, ' ; ')}`);
    ok(historyRows(mergeMemberSponsorship).includes(`1:2:${stale}:`), 'a Skipped row for the late event');

    // Out of order: a move whose target was merged before Finance saw it (B → A here) lands on the surviving family A.
    const g = await makeFamily('ترتيب', [['ابن', 'Son', 'Male']]);
    const gSon = g.by('Son');
    const sp = await activeSponsorship(g.id, gSon.id, 'ترتيب');
    const late = sql1('select gen_random_uuid()');
    inject(late, [gSon.id], g.id, mergeB.id);
    log(`fam A4.8: move to merged B ${await processed(late, 'move to merged')}`);
    eq(sponsorshipFamily(sp), mergeA.id, 'landed on A, never on the inactive B');
    log(`fam A4.8: history ${historyRows(sp)}`);
    // the synthetic event moved no member: put the dev data back the API way (cancel the sponsorship - BR-007, no delete)
    await api('POST', `/api/finance/sponsorships/${sp}/cancel`, admin, { reason: 'KPROOF FAM-A4 R3 synthetic' }, [204]);
  });

  await s.proof('A4.9', 'Delete of an inactive unlinked family with its own events: 204 - the members and events go (the FamiliesV1 trigger exception), the snapshot holds them', async () => {
    const d = await makeFamily('حذف بأحداث', [['زوجة', 'Wife', 'Female']]);
    await api('POST', `/api/families/${d.id}/head`, admin, { newHeadMemberId: d.by('Wife').id, oldHeadStatus: 'Left', ...reason('Travel', 'سفر رب الأسرة'), relations: [{ beneficiaryId: d.head.id, relation: 'Husband' }] }, [204]);
    let refused = '';
    try { sql(`delete from ben."FamilyEvents" where "FamilyId"='${d.id}'`); } catch (e) { refused = String(e.message ?? e).split('\n').find((l) => l.includes('ERROR')) ?? 'refused'; }
    log(`fam A4.9: a raw delete of the events outside the family delete -> ${refused}`);
    ok(refused.length > 0, 'the trigger refuses a raw delete');
    await api('PUT', `/api/families/${d.id}/active`, admin, { isActive: false }, [204]);
    await api('DELETE', `/api/families/${d.id}`, admin, undefined, [204]);
    const left = sql1(`select (select count(*) from ben."Beneficiaries" where "FamilyId"='${d.id}') || '/' || (select count(*) from ben."FamilyEvents" where "FamilyId"='${d.id}')`);
    const snap = sql1(`select old_values->'deleteSnapshot'->>'eventCount' || ' | ' || jsonb_array_length(old_values->'deleteSnapshot'->'members') from shared.audit_logs where entity_name in ('Family','Beneficiary') and entity_id='${d.id}' and action=3`);
    log(`fam A4.9: members/events left ${left}; snapshot eventCount | members ${snap}`);
    eq(left, '0/0', 'members and events gone');
    eq(snap, '1 | 2', 'the snapshot counts the event and lists both members');
  });

  // ---------------- A5: the implementation review's fix round (F1-F3) ----------------
  const spnNumber = (id) => sql1(`select "Number" from fin."Sponsorships" where "Id"='${id}'`);
  const cancelSponsorship = (id) => api('POST', `/api/finance/sponsorships/${id}/cancel`, admin, { reason: 'KPROOF FAM-A5' }, [204]);

  await s.proof('A5.1', 'F1: an Active sponsorship naming the son -> his status Deceased 409 FamilyMember.HasLiveSponsorship listing SPN_; once cancelled through the API -> 204', async () => {
    const fam = await makeFamily('وفاة ابن مكفول', [['ابن', 'Son', 'Male']]);
    const son = fam.by('Son');
    const spn = await activeSponsorship(fam.id, son.id, 'ابن متوفى');
    const body = { status: 'Deceased', date: null, reason: 'وفاة الابن', reasonKind: 'Death' };
    const r = await expectError('POST', `/api/families/${fam.id}/beneficiaries/${son.id}/status`, admin, body, 409, 'FamilyMember.HasLiveSponsorship');
    log(`fam A5.1: liveUsages ${JSON.stringify(r.liveUsages)}; args ${JSON.stringify(r.args)}`);
    ok(r.detail.includes(`كفالات نشطة: 1 (${spnNumber(spn)})`), 'the detail names the sponsorship');
    ok(r.detail.includes('علّق أو أنهِ أو ألغِ الكفالة، أو احذف الفرد منها إن كانت مسودة.'), 'the detail says what to do');
    eq(r.liveUsages?.[0]?.numbers?.[0], spnNumber(spn), 'liveUsages numbers');
    eq(memberRow(son.id).split(' | ')[3], '1', 'the son is still Active');
    await cancelSponsorship(spn);
    await api('POST', `/api/families/${fam.id}/beneficiaries/${son.id}/status`, admin, body, [204]);
    log(`fam A5.1: after the cancel -> 204; son ${memberRow(son.id)}`);
    eq(memberRow(son.id).split(' | ')[3], '2', 'Deceased');
  });

  await s.proof('A5.2', 'F1: an Active sponsorship naming the head -> a head change with oldHeadStatus Deceased 409 HasLiveSponsorship, Left too (nothing changed); cancelled -> Deceased 204', async () => {
    const fam = await makeFamily('وفاة رب مكفول', [['زوجة', 'Wife', 'Female']]);
    const wife = fam.by('Wife');
    const spn = await activeSponsorship(fam.id, fam.head.id, 'رب مكفول');
    const body = (status) => ({ newHeadMemberId: wife.id, oldHeadStatus: status, ...reason('Death', 'وفاة رب الأسرة'), relations: [{ beneficiaryId: fam.head.id, relation: 'Husband' }] });
    const r = await expectError('POST', `/api/families/${fam.id}/head`, admin, body('Deceased'), 409, 'FamilyMember.HasLiveSponsorship');
    ok(r.detail.includes(spnNumber(spn)), 'the detail names the sponsorship');
    await expectError('POST', `/api/families/${fam.id}/head`, admin, body('Left'), 409, 'FamilyMember.HasLiveSponsorship');
    eq(memberRow(fam.head.id).split(' | ').slice(1, 4).join('/'), 't/1/1', 'the head is unchanged');
    eq(sql1(`select count(*) from ben."FamilyEvents" where "FamilyId"='${fam.id}' and "Kind"=1`), '0', 'no HeadChanged event');
    await cancelSponsorship(spn);
    await api('POST', `/api/families/${fam.id}/head`, admin, body('Deceased'), [204]);
    log(`fam A5.2: after the cancel -> 204; old head ${memberRow(fam.head.id)} | wife ${memberRow(wife.id)}`);
    eq(memberRow(fam.head.id).split(' | ').slice(1, 4).join('/'), 'f/2/2', 'old head: Husband, Deceased');
  });

  await s.proof('A5.3', 'F2: merged B -> add a member 409 Family.AlreadyMerged, A -> 201; a departed member left on a merged family -> Active 409 AlreadyMerged, but his details still edit (204)', async () => {
    await expectError('POST', `/api/families/${mergeB.id}/beneficiaries`, admin, { fullNameAr: `KPROOF-FAM إضافة لمدمجة ${f.tag}`, relation: 'Son', gender: 'Male', nationalId: freshNationalId('Male') }, 409, 'Family.AlreadyMerged');
    const added = (await api('POST', `/api/families/${mergeA.id}/beneficiaries`, admin, { fullNameAr: `KPROOF-FAM إضافة للهدف ${f.tag}`, relation: 'Son', gender: 'Male', nationalId: freshNationalId('Male') }, [201])).id;
    log(`fam A5.3: add to A -> 201 ${memberRow(added)}`);
    const src = await makeFamily('مدمجة بفرد غائب', [['ابن', 'Son', 'Male']]);
    const gone = src.by('Son');
    await api('POST', `/api/families/${src.id}/beneficiaries/${gone.id}/status`, admin, { status: 'Left', date: null, reason: 'سافر للخارج', reasonKind: 'Travel' }, [204]);
    await api('POST', `/api/families/${src.id}/merge`, admin, { intoFamilyId: mergeA.id, relations: [{ beneficiaryId: src.head.id, relation: 'Brother' }], ...reason('Other', 'تسجيل مكرر') }, [204]);
    eq(memberRow(gone.id).split(' | ')[0], src.id, 'the departed son stays on the merged family');
    await expectError('POST', `/api/families/${src.id}/beneficiaries/${gone.id}/status`, admin, { status: 'Active', date: null, reason: 'عاد', reasonKind: 'Other' }, 409, 'Family.AlreadyMerged');
    await api('PUT', `/api/families/${src.id}/beneficiaries/${gone.id}`, admin, { fullNameAr: `${gone.fullNameAr} (تصحيح)`, relation: 'Son', gender: 'Male', nationalId: freshNationalId('Male') }, [204]);
    log(`fam A5.3: the departed son edited on merged C -> ${sql1(`select "FullNameAr" || ' | ' || "Status" from ben."Beneficiaries" where "Id"='${gone.id}'`)}`);
    eq(memberRow(gone.id).split(' | ')[3], '3', 'still Left');
  });

  await s.proof('A5.4', 'F3: member DELETE is gated Inventory.Beneficiaries.Delete - InventoryManager 403, Admin 204; catalog unchanged', async () => {
    const fam = await makeFamily('حذف فرد بالصلاحية');
    const mistake = (await api('POST', `/api/families/${fam.id}/beneficiaries`, f.tokens.im, { fullNameAr: `KPROOF-FAM خطأ إدخال ٢ ${f.tag}`, relation: 'Son', gender: 'Male', nationalId: freshNationalId('Male') }, [201])).id;
    await expectError('DELETE', `/api/families/${fam.id}/beneficiaries/${mistake}`, f.tokens.im, undefined, 403);
    eq(sql1(`select count(*) from ben."Beneficiaries" where "Id"='${mistake}'`), '1', 'not deleted');
    await api('DELETE', `/api/families/${fam.id}/beneficiaries/${mistake}`, admin, undefined, [204]);
    eq(sql1(`select count(*) from ben."Beneficiaries" where "Id"='${mistake}'`), '0', 'deleted by Admin');
    const catalog = await api('GET', '/api/permissions/catalog', admin);
    log(`fam A5.4: InventoryManager 403, Admin 204; catalog ${catalog.length}`);
    eq(catalog.length, EXPECTED_CATALOG, 'catalog');
  });

  // ---------------- A6: the Finance members lookup, beneficiaryNumber, the family catalog labels ----------------
  const fin = await financeFixture(f);
  const { accountant, financemanager } = fin.tokens;
  const membersLookup = (familyId) => `/api/finance/lookups/beneficiaries/${familyId}/members`;
  let a6;
  let a6Orphan;

  await s.proof('A6.1', 'The Accountant reads a family\'s ACTIVE members through the Finance lookup: the deceased one is absent, the orphan first, exactly the 5 keys', async () => {
    a6 = await makeFamily('مكفولة بأيتام', [['ابن', 'Son', 'Male']]);
    a6Orphan = (await api('POST', `/api/families/${a6.id}/beneficiaries`, admin, { fullNameAr: `KPROOF-FAM ابنة يتيمة ${f.tag}`, relation: 'Daughter', gender: 'Female', isOrphan: true, nationalId: freshNationalId('Female') }, [201])).id;
    const gone = (await api('POST', `/api/families/${a6.id}/beneficiaries`, admin, { fullNameAr: `KPROOF-FAM متوفى ${f.tag}`, relation: 'Son', gender: 'Male', nationalId: freshNationalId('Male') }, [201])).id;
    await api('POST', `/api/families/${a6.id}/beneficiaries/${gone}/status`, admin, { status: 'Deceased', date: null, reason: 'وفاة الابن', reasonKind: 'Death' }, [204]);
    const rows = await api('GET', membersLookup(a6.id), accountant);
    log(`fam A6.1: ${JSON.stringify(rows)}`);
    eq(rows.length, 3, 'head, son and the orphan daughter - not the deceased son');
    ok(!rows.some((r) => r.id === gone), 'the deceased member is absent');
    eq(rows[0].id, a6Orphan, 'the orphan first');
    const rest = rows.slice(1).map((r) => r.number);
    eq(JSON.stringify(rest), JSON.stringify([...rest].sort()), 'then by number');
    for (const r of rows) eq(Object.keys(r).sort().join(','), 'fullNameAr,id,isOrphan,number,relationAr', 'exactly the 5 keys');
    eq(rows[0].relationAr, 'ابنة', 'relationAr');
  });

  await s.proof('A6.2', 'The FinanceManager reads the same rows', async () => {
    const a = await api('GET', membersLookup(a6.id), accountant);
    const b = await api('GET', membersLookup(a6.id), financemanager);
    eq(JSON.stringify(b), JSON.stringify(a), 'same rows');
  });

  await s.proof('A6.3', 'The same Accountant still gets 403 on /api/families/{id}/beneficiaries (no widening)', async () => {
    a6 ??= await makeFamily('مكفولة بأيتام', [['ابن', 'Son', 'Male']]); // A6.1 (its creator) is retired - SPN-REMOVE
    await expectError('GET', `/api/families/${a6.id}/beneficiaries`, accountant, undefined, 403);
  });

  await s.proof('A6.4', 'Without Finance.Sponsorships.Manage: the Storekeeper and a Sponsorships.View-only user both 403', async () => {
    await expectError('GET', membersLookup(a6.id), sk, undefined, 403);
    const viewer = await newUser(admin, 'fama6view');
    await grantPermission(admin, viewer, 'Finance.Sponsorships.View');
    const viewerToken = await userToken(admin, viewer);
    await api('GET', '/api/finance/sponsorships?size=1', viewerToken);
    log('fam A6.4: the View-only user lists sponsorships (200) but not members');
    await expectError('GET', membersLookup(a6.id), viewerToken, undefined, 403);
  });

  await s.proof('A6.5', 'A merged family and an inactive family -> []', async () => {
    const merged = await api('GET', membersLookup(mergeB.id), accountant);
    const off = await makeFamily('غير نشطة للبحث');
    await api('PUT', `/api/families/${off.id}/active`, admin, { isActive: false }, [204]);
    const inactive = await api('GET', membersLookup(off.id), accountant);
    log(`fam A6.5: merged ${JSON.stringify(merged)}; inactive ${JSON.stringify(inactive)}`);
    eq(merged.length, 0, 'merged -> []');
    eq(inactive.length, 0, 'inactive -> []');
  });

  await s.proof('A6.6', 'An unknown family -> 404 Finance.BeneficiaryNotFound (the sponsorship create\'s code)', async () => {
    await expectError('GET', membersLookup('00000000-0000-0000-0000-00000000a6a6'), accountant, undefined, 404, 'Finance.BeneficiaryNotFound');
    await expectError('POST', '/api/finance/sponsorships', admin, sponsorshipBody('00000000-0000-0000-0000-00000000a6a6', null, 'مجهولة'), 404, 'Finance.BeneficiaryNotFound');
  });

  let a6Sponsorship;
  await s.proof('A6.9', 'The Accountant creates a sponsorship with the beneficiaryId from A6.1 -> 201; the detail carries member and beneficiaryNumber', async () => {
    a6Sponsorship = (await api('POST', '/api/finance/sponsorships', accountant, sponsorshipBody(a6.id, a6Orphan, 'يتيمة عبر المالية'), [201])).id;
    const d = await api('GET', `/api/finance/sponsorships/${a6Sponsorship}`, accountant);
    log(`fam A6.9: member ${JSON.stringify(d.member)}; familyNumber ${d.familyNumber}`);
    eq(d.member?.id, a6Orphan, 'member');
    eq(d.familyNumber, sql1(`select "FamilyNumber" from ben."Families" where "Id"='${a6.id}'`), 'familyNumber (FC A1: ex beneficiaryNumber)');
  });

  await s.proof('A6.7', 'GET /api/finance/sponsorships row and GET /{id} both carry beneficiaryNumber = the family\'s BEN_ number', async () => {
    const number = sql1(`select "FamilyNumber" from ben."Families" where "Id"='${a6.id}'`);
    const row = (await api('GET', `/api/finance/sponsorships?familyId=${a6.id}&size=50`, accountant)).items.find((x) => x.id === a6Sponsorship);
    const d = await api('GET', `/api/finance/sponsorships/${a6Sponsorship}`, accountant);
    log(`fam A6.7: list ${row?.familyNumber} | detail ${d.familyNumber} | db ${number}`);
    ok(/^BEN_\d+$/.test(number), 'a BEN_ number');
    eq(row?.familyNumber, number, 'list row');
    eq(d.familyNumber, number, 'detail');
    ok(Object.keys(row).indexOf('familyNumber') > Object.keys(row).indexOf('member'), 'appended after member');
  });

  await s.proof('A6.8', `Catalog ${EXPECTED_CATALOG}; the family labels (strings unchanged)`, async () => {
    const catalog = await api('GET', '/api/permissions/catalog', admin);
    const fam = catalog.filter((p) => p.permission.startsWith('Inventory.Beneficiaries.')).map((p) => `${p.permission} [${p.entity}] «${p.labelAr}»`);
    log(`fam A6.8: catalog ${catalog.length}\n  ${fam.join('\n  ')}`);
    eq(catalog.length, EXPECTED_CATALOG, 'catalog count');
    const label = (perm) => catalog.find((p) => p.permission === perm)?.labelAr;
    eq(label('Inventory.Beneficiaries.View'), 'عرض المستفيدين وأفرادهم', 'View (RD2 label)');
    eq(label('Inventory.Beneficiaries.Create'), 'إضافة مستفيد', 'Create');
    eq(label('Inventory.Beneficiaries.Update'), 'تعديل بيانات المستفيد وأفراده', 'Update (FC A1 label)');
    eq(label('Inventory.Beneficiaries.ChangeStatus'), 'تغيير حالة المستفيد', 'ChangeStatus');
    eq(label('Inventory.Beneficiaries.Delete'), 'حذف مستفيد غير نشط', 'Delete');
    eq(label('Inventory.Beneficiaries.Attachments.View'), 'عرض مرفقات المستفيد', 'Attachments.View');
    eq(label('Inventory.Beneficiaries.Attachments.Manage'), 'إدارة مرفقات المستفيد', 'Attachments.Manage');
    ok(label('Inventory.Beneficiaries.Members.Health').includes('للأفراد'), 'Members.Health: the person wording (RD2 «الفرد»)');
    // RD2 (A5): «المستفيد» is the household now, «الفرد» the person - no family label calls a person «المستفيدين».
    ok(!catalog.some((p) => p.permission.startsWith('Inventory.Beneficiaries.') && /رب الأسرة|الأسر\b|أسرة/.test(p.labelAr)), 'RD2: no «الأسرة / رب الأسرة» left in the family labels');
    eq(label('Finance.Loans.Manage'), 'تسجيل القروض والمستفيدين وطلب الصرف', 'the loans label (borrowers) is kept');
  });

  return s.results;
}
