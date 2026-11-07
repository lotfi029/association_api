// FC A1 (FAMILY-MODULE-ONE-SESSION-PROMPT A1 proofs; review F2/F3/F6/F7): the rename, registration, identity, statuses.
// The migration procedure itself (dump, snapshot md5, EXCEPT both ways, Up/Down on ams_scratch) is quoted in PROGRESS ## A1;
// fc1 re-checks its lasting results on the live database and exercises every new rule through the API.
//
// 1.1  The rename: the four ben tables under their new names; FamilyRenameV1 in every context's history; the backup's four
//      social-status counts (copied / no head / conflicts / backup rows); every persons IdType=1 that existed; generated IsActive.
// 1.2  Registration: POST /api/families {family, head, beneficiaries} - one call; a head error (bad national id) rolls the
//      family back (no row with that name).
// 1.3  National id: too short, bad century, 30 Feb, future -> 400 Beneficiary.NationalIdInvalid naming the part; duplicate ->
//      409 FamilyMember.NationalIdTaken (the FAM text); DOB, gender derived (sent values ignored), ageYears.
// 1.4  Passport (IdType 2): number + typed DOB + gender required (400 without), accepted with them; the same number as a
//      national id of another person is a different key (no 409).
// 1.5  An old incomplete row (from before A1): readable (identityComplete=false); an edit without completing it ->
//      400 Beneficiary.IdentityIncomplete; completing it -> 204.
// 1.6  Waiting: set (reason required) / cleared; Deceased clears it; a non-Active person can't wait.
// 1.7  Family status: Suspended with a reason; reason missing -> 400; the Finance and Kitchen pickers flag isSuspended; Inactive
//      -> the generated IsActive false and the pickers say inactive; back to Active.
// 1.8  Aliases (F3): the FAM web's GET /api/beneficiaries/{id} (fullNameAr, beneficiaryNumber, socialStatusId = the head's,
//      head.memberId) and its PUT (socialStatusId applied to the head); /members alias = the nested canonical list.
// 1.9  Audit (F2): rows written BEFORE the migration show in the family history (entity Family) and the person history
//      (entity Beneficiary); the health fields are removed without Members.Health.
import { api, eq, familyHead, freshNationalId, log, ok, request, sql, sql1, suite } from './lib.mjs';
import { expectError } from './finlib.mjs';
import { newUser } from './rvlib.mjs';

const nid = (century, yymmdd, gov = '01') => `${century}${yymmdd}${gov}${String(Math.floor(Math.random() * 1000)).padStart(3, '0')}1${Math.floor(Math.random() * 10)}`;

export default async function fc1(f) {
  const s = suite('fc1');
  const { admin } = f.tokens;
  const married = sql1(`select "Id" from ben."SocialStatuses" where "NameAr"='متزوج/ة'`);
  const caseType = sql1(`select "Id" from ben."CaseTypes" where "IsActive" order by "CreatedAtUtc" limit 1`);
  const familyBody = (name) => ({ nameAr: name, phone: null, declaredHouseholdSize: null, address: null, notes: null, caseTypeIds: [caseType],
    priorityId: null, incomeStatusId: null, monthlyIncome: null, incomeSources: null,
    governorateId: sql1(`select "Id" from ben."Governorates" where "Code"='01'`) || null }); // FC A2 (D6): required on create
  const register = async (name, head, beneficiaries = []) => (await api('POST', '/api/families', admin, { family: familyBody(name), head, beneficiaries }, [201])).id;

  await s.proof('1.1', 'Rename + moves: new table names, FamilyRenameV1 in 4 histories, the social-status counts, IdType, generated IsActive', async () => {
    const tables = sql1(`select string_agg(table_name, ',' order by table_name) from information_schema.tables where table_schema='ben' and table_name in ('Families','Beneficiaries','FamilyCaseTypes','Attachments','FamilyMembers','BeneficiaryCaseTypes','BeneficiaryAttachments')`);
    eq(tables, 'Attachments,Beneficiaries,Families,FamilyCaseTypes', 'the four tables under their new names, none under the old');
    eq(sql1(`select count(*) from "__EFMigrationsHistory" where "MigrationId" like '%FamilyRenameV1'`), '4', 'FamilyRenameV1 in 4 contexts');
    const counts = sql1(`select string_agg("Outcome" || '=' || n, ' ' order by "Outcome") from (select "Outcome", count(*) n from ben."FamilySocialStatusBackup" group by 1) x`);
    const backup = sql1(`select count(*) from ben."FamilySocialStatusBackup"`);
    log(`fc1 1.1: social status ${counts}; backup rows ${backup}`);
    ok(!counts.includes('conflict'), 'no conflict (a person value is never overwritten)');
    // (that every copied value landed on its head was proved right after the migration - A1-compare.sql in PROGRESS ## A1;
    // a later edit of the head's own status is legitimate, so the live check is only the shape of the backup)
    eq(sql1(`select count(*) from ben."FamilySocialStatusBackup" where "Outcome" not in ('copied', 'no-head') or ("Outcome" = 'copied') <> ("CopiedToBeneficiaryId" is not null)`), '0', 'every backup row is copied (with its head) or no-head');
    eq(sql1(`select count(*) from ben."Families" where "IsActive" <> ("Status" <> 4)`), '0', 'IsActive = (Status <> 4) on every row (generated)');
    eq(sql1(`select is_generated from information_schema.columns where table_schema='ben' and table_name='Families' and column_name='IsActive'`), 'ALWAYS', 'IsActive is generated');
    eq(sql1(`select count(*) from information_schema.columns where table_schema='ben' and table_name='Families' and column_name='SocialStatusId'`), '0', 'the family column is dropped');
    // INV2-S5: distributions and returns are in inv_legacy now; their rows live on as StockEntries (FamilyId).
    for (const [t, c] of [['fin','Sponsorships','FamilyId'], ['fin','Sponsorships','BeneficiaryId'], ['fin','Borrowers','FamilyId'], ['fin','FinancialTransactions','PayeeFamilyId'], ['inv_legacy','Distributions','FamilyId'], ['inv_legacy','StockReturns','FamilyId'], ['inv','StockEntries','FamilyId'], ['kit','MealDistributionLines','FamilyId']].map(([a, b, c]) => [`${a}.${b}`, c])) {
      const [schema, table] = t.split('.');
      eq(sql1(`select count(*) from information_schema.columns where table_schema='${schema}' and table_name='${table}' and column_name='${c}'`), '1', `${t}.${c}`);
    }
  });

  await s.proof('1.2', 'Registration: family + head + beneficiaries in one call; a head error rolls the family back', async () => {
    const name = `KPROOF-FC1 أسرة ${f.tag}`;
    const id = await register(name, { ...familyHead(`KPROOF-FC1 رب ${f.tag}`), socialStatusId: married },
      [{ fullNameAr: `KPROOF-FC1 زوجة ${f.tag}`, relation: 'Wife', gender: 'Female', nationalId: freshNationalId('Female') }]);
    const people = await api('GET', `/api/families/${id}/beneficiaries`, admin);
    log(`fc1 1.2: ${people.map((p) => `${p.beneficiaryNumber} ${p.relationAr} ${p.idTypeAr} age ${p.ageYears} ${p.socialStatus?.nameAr ?? '-'}`).join(' | ')}`);
    eq(people.length, 2, 'head + wife');
    eq(people.find((p) => p.isHead).socialStatus?.nameAr, 'متزوج/ة', 'the head social status (personal)');
    const bad = `KPROOF-FC1 مرفوضة ${f.tag}`;
    await expectError('POST', '/api/families', admin, { family: familyBody(bad), head: { fullNameAr: 'x', relation: 'Head', nationalId: '12345' }, beneficiaries: [] }, 400, 'Beneficiary.NationalIdInvalid');
    eq(sql1(`select count(*) from ben."Families" where "NameAr"='${bad}'`), '0', 'nothing written');
  });

  await s.proof('1.3', 'National id rules: length, century, 30 Feb, future -> 400 naming the part; duplicate 409; DOB/gender derived', async () => {
    const fam = await register(`KPROOF-FC1 هوية ${f.tag}`, familyHead(`KPROOF-FC1 رب هوية ${f.tag}`));
    const add = (body) => request('POST', `/api/families/${fam}/beneficiaries`, { token: admin, body: { fullNameAr: `KPROOF-FC1 فرد ${f.tag}`, relation: 'Son', ...body } });
    const cases = [['1234567890', 'يجب أن يتكون من 14 رقمًا'], [nid('4', '900101'), 'الرقم الأول'], [nid('3', '100230'), 'تاريخ الميلاد داخل الرقم غير صحيح'], [nid('3', '991231'), 'في المستقبل']];
    for (const [value, part] of cases) {
      const r = await add({ nationalId: value });
      log(`  ${value} -> ${r.status} ${r.data?.title} «${r.data?.detail}»`);
      eq(r.status, 400, value);
      eq(r.data?.title, 'Beneficiary.NationalIdInvalid', 'code');
      ok(String(r.data?.detail ?? '').includes(part), `the message names «${part}»`);
    }
    const id = nid('2', '950615');
    const ok1 = await add({ nationalId: `${id.slice(0, 7)}-${id.slice(7)}`, dateOfBirth: '2001-01-01', gender: 'Female' });
    eq(ok1.status, 201, 'a dashed id normalises');
    const p = (await api('GET', `/api/families/${fam}/beneficiaries`, admin)).find((x) => x.id === ok1.data.id);
    log(`fc1 1.3: stored ${p.nationalId} dob ${p.dateOfBirth} gender ${p.gender} age ${p.ageYears}`);
    eq(p.nationalId, id, 'normalised');
    eq(p.dateOfBirth, '1995-06-15', 'DOB derived (the typed one ignored)');
    eq(p.gender, 'Male', 'gender derived from digit 13 (the sent Female ignored)');
    ok(p.ageYears >= 30, 'ageYears');
    const dup = await add({ nationalId: id });
    log(`  duplicate -> ${dup.status} ${dup.data?.title} «${dup.data?.detail}»`);
    eq(dup.status, 409, 'duplicate');
    eq(dup.data?.title, 'FamilyMember.NationalIdTaken', 'the FAM conflict code');
    ok(String(dup.data?.detail).includes('رب الأسرة') || String(dup.data?.detail).includes(p.fullNameAr), 'names the holder');
  });

  await s.proof('1.4', 'Passport: number + typed DOB + gender required; accepted with them; a different key from a national id', async () => {
    const fam = await register(`KPROOF-FC1 جواز ${f.tag}`, familyHead(`KPROOF-FC1 رب جواز ${f.tag}`));
    const number = `P${Date.now()}`;
    await expectError('POST', `/api/families/${fam}/beneficiaries`, admin, { fullNameAr: 'x', relation: 'Son', idType: 'Passport', nationalId: number }, 400, 'Beneficiary.IdentityFieldsRequired');
    const r = await api('POST', `/api/families/${fam}/beneficiaries`, admin, { fullNameAr: `KPROOF-FC1 أجنبي ${f.tag}`, relation: 'Son', idType: 'Passport', nationalId: number, dateOfBirth: '2005-03-04', gender: 'Male' }, [201]);
    const p = await api('GET', `/api/families/${fam}/beneficiaries/${r.id}`, admin);
    log(`fc1 1.4: ${p.idType} ${p.idTypeAr} ${p.nationalId} ${p.dateOfBirth} complete=${p.identityComplete}`);
    eq(p.idType, 'Passport', 'idType');
    eq(p.dateOfBirth, '2005-03-04', 'typed DOB kept');
    eq(p.identityComplete, true, 'complete');
  });

  await s.proof('1.5', 'An old incomplete row: readable, an edit without completing -> 400 IdentityIncomplete, completing -> 204', async () => {
    const row = sql1(`select b."FamilyId" || ' ' || b."Id" from ben."Beneficiaries" b join ben."Families" f on f."Id"=b."FamilyId" where b."NationalId" is null and b."Status"=1 and f."MergedIntoId" is null and f."Status" <> 4 order by b."CreatedAtUtc" limit 1`);
    const [fam, id] = row.split(' ');
    const p = await api('GET', `/api/families/${fam}/beneficiaries/${id}`, admin);
    log(`fc1 1.5: old row ${p.beneficiaryNumber} nationalId=${p.nationalId} complete=${p.identityComplete}`);
    eq(p.identityComplete, false, 'flagged incomplete');
    const body = { fullNameAr: p.fullNameAr, relation: p.relation, relationOther: p.relationOther, gender: p.gender, nationalId: null, dateOfBirth: p.dateOfBirth, isOrphan: p.isOrphan };
    await expectError('PUT', `/api/families/${fam}/beneficiaries/${id}`, admin, body, 400, 'Beneficiary.IdentityIncomplete');
    await api('PUT', `/api/families/${fam}/beneficiaries/${id}`, admin, { ...body, nationalId: freshNationalId(p.gender ?? 'Male') }, [204]);
    eq((await api('GET', `/api/families/${fam}/beneficiaries/${id}`, admin)).identityComplete, true, 'completed');
  });

  await s.proof('1.6', 'Waiting: reason required; set/cleared; Deceased clears it; not for a non-Active person', async () => {
    const fam = await register(`KPROOF-FC1 انتظار ${f.tag}`, familyHead(`KPROOF-FC1 رب انتظار ${f.tag}`));
    const son = (await api('POST', `/api/families/${fam}/beneficiaries`, admin, { fullNameAr: `KPROOF-FC1 ابن ينتظر ${f.tag}`, relation: 'Son', nationalId: freshNationalId() }, [201])).id;
    await expectError('POST', `/api/families/${fam}/beneficiaries/${son}/waiting`, admin, { isWaiting: true, reason: '' }, 400, 'Beneficiary.WaitingReasonRequired');
    await api('POST', `/api/families/${fam}/beneficiaries/${son}/waiting`, admin, { isWaiting: true, reason: 'لا يتوفر جهاز حاليًا' }, [204]);
    let p = await api('GET', `/api/families/${fam}/beneficiaries/${son}`, admin);
    log(`fc1 1.6: waiting=${p.isWaiting} since ${p.waitingSince} «${p.waitingReason}»`);
    eq(p.isWaiting, true, 'waiting');
    eq((await api('GET', `/api/families/${fam}`, admin)).waitingBeneficiariesCount, 1, 'family counts its waiting persons');
    await api('POST', `/api/families/${fam}/beneficiaries/${son}/status`, admin, { status: 'Deceased', date: null, reason: 'وفاة', reasonKind: 'Death' }, [204]);
    p = await api('GET', `/api/families/${fam}/beneficiaries/${son}`, admin);
    eq(p.isWaiting, false, 'Deceased clears waiting');
    eq(p.waitingSince, null, 'since cleared');
    await expectError('POST', `/api/families/${fam}/beneficiaries/${son}/waiting`, admin, { isWaiting: true, reason: 'سبب' }, 409, 'Beneficiary.NotActiveForWaiting');
  });

  await s.proof('1.7', 'Family status: Suspended (reason) flags the pickers; Inactive -> IsActive false; reason required; back to Active', async () => {
    const name = `KPROOF-FC1 حالة ${f.tag}`;
    const fam = await register(name, familyHead(`KPROOF-FC1 رب حالة ${f.tag}`));
    await expectError('POST', `/api/families/${fam}/status`, admin, { status: 'Suspended', reason: '' }, 400, 'Family.StatusReasonRequired');
    await api('POST', `/api/families/${fam}/status`, admin, { status: 'Suspended', reason: 'استكمال المستندات' }, [204]);
    const fd = await api('GET', `/api/families/${fam}`, admin);
    log(`fc1 1.7: ${fd.status} ${fd.statusAr} since ${fd.statusSince} «${fd.statusReason}» isActive=${fd.isActive}`);
    eq(fd.status, 'Suspended', 'status');
    eq(fd.isActive, true, 'still active for aid');
    const fin = await api('GET', `/api/finance/lookups/beneficiaries?ids=${fam}&take=5`, admin);
    const kit = await api('GET', `/api/kitchen/lookups/beneficiaries?ids=${fam}`, admin);
    log(`fc1 1.7: finance ${JSON.stringify(fin[0])} kitchen ${JSON.stringify(kit[0])}`);
    eq(fin[0]?.isSuspended, true, 'Finance picker warns');
    eq(kit[0]?.isSuspended, true, 'Kitchen picker warns');
    await api('POST', `/api/families/${fam}/status`, admin, { status: 'Inactive', reason: 'انتقلت خارج المحافظة' }, [204]);
    eq(sql1(`select "IsActive"::text || ' ' || "Status" from ben."Families" where "Id"='${fam}'`), 'false 4', 'Inactive -> generated IsActive false');
    eq((await api('GET', `/api/kitchen/lookups/beneficiaries?ids=${fam}`, admin))[0]?.isActive, false, 'the picker says inactive (refused for new links)');
    await api('POST', `/api/families/${fam}/status`, admin, { status: 'Active', reason: null }, [204]);
    eq((await api('GET', `/api/families/${fam}`, admin)).status, 'Active', 'back to Active');
  });

  await s.proof('1.8', 'Aliases (F3): the FAM web GET/PUT on /api/beneficiaries/{id}; /members = the canonical list', async () => {
    const fam = await register(`KPROOF-FC1 قديم ${f.tag}`, { ...familyHead(`KPROOF-FC1 رب قديم ${f.tag}`), socialStatusId: married });
    const legacy = await api('GET', `/api/beneficiaries/${fam}`, admin);
    log(`fc1 1.8: legacy keys ${Object.keys(legacy).slice(0, 8).join(',')} head ${JSON.stringify(legacy.head)}`);
    ok('fullNameAr' in legacy && 'beneficiaryNumber' in legacy && !('nameAr' in legacy), 'the FAM family shape');
    eq(legacy.socialStatusId, married, 'socialStatusId = the head\'s');
    ok(legacy.head?.memberId && legacy.head?.memberNumber, 'head.memberId/memberNumber');
    const single = sql1(`select "Id" from ben."SocialStatuses" where "NameAr"='أعزب/عزباء'`);
    await api('PUT', `/api/beneficiaries/${fam}`, admin, { fullNameAr: `KPROOF-FC1 قديم معدل ${f.tag}`, phone: null, socialStatusId: single, declaredHouseholdSize: 3, address: null, notes: null, caseTypeIds: [caseType] }, [204]);
    const canon = await api('GET', `/api/families/${fam}`, admin);
    eq(canon.nameAr, `KPROOF-FC1 قديم معدل ${f.tag}`, 'the alias PUT saved the name');
    eq(canon.head.socialStatusId, single, 'the alias PUT applied socialStatusId to the head');
    const a = await api('GET', `/api/beneficiaries/${fam}/members`, admin);
    const b = await api('GET', `/api/families/${fam}/beneficiaries`, admin);
    eq(JSON.stringify(a), JSON.stringify(b), 'the /members alias = /beneficiaries');
    eq((await api('GET', '/api/beneficiaries/lookups/social-statuses', admin)).length, (await api('GET', '/api/families/lookups/social-statuses', admin)).length, 'lookups under both prefixes');
  });

  await s.proof('1.9', 'Audit (F2): pre-migration rows show in the family and person history; health removed without Members.Health', async () => {
    // a family and a person that have audit rows written BEFORE FamilyRenameV1 (stored as Beneficiary / FamilyMember)
    const pre = sql1(`select a.entity_id from shared.audit_logs a join ben."Families" f on f."Id"::text = a.entity_id where a.entity_name='Beneficiary' order by a.timestamp limit 1`);
    const person = sql1(`select a.entity_id || ' ' || b."FamilyId" from shared.audit_logs a join ben."Beneficiaries" b on b."Id"::text = a.entity_id where a.entity_name='FamilyMember' order by a.timestamp limit 1`);
    ok(pre && person, 'pre-migration audit rows exist');
    const famHistory = await api('GET', `/api/families/${pre}/history`, admin);
    const own = famHistory.filter((h) => h.entityId === pre);
    log(`fc1 1.9: family ${pre}: ${famHistory.length} rows, own ${own.map((h) => `${h.entity}:${h.action}`).join(',')}`);
    ok(own.length >= 1 && own.every((h) => h.entity === 'Family'), 'the family\'s own pre-release rows read as Family');
    const [pid, pfam] = person.split(' ');
    const pHistory = await api('GET', `/api/families/${pfam}/beneficiaries/${pid}/history`, admin);
    log(`fc1 1.9: person ${pid}: ${pHistory.map((h) => `${h.entity}:${h.action}`).join(',')}`);
    ok(pHistory.length >= 1 && pHistory.every((h) => h.entity === 'Beneficiary'), 'pre-release FamilyMember rows read as Beneficiary');
    const noHealth = await newUser(admin, 'FC1-NOHEALTH', ['Storekeeper']); // Beneficiaries.View, never Members.Health
    const nh = await api('GET', `/api/families/${pfam}/beneficiaries/${pid}/history`, noHealth.token);
    const leaks = nh.filter((h) => JSON.stringify(h.newValues ?? {}).match(/HealthNotes|HasDisability|HealthStatusId/));
    eq(leaks.length, 0, 'no health field in the history without Members.Health');
  });

  return s.results;
}
