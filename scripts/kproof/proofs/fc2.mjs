// FC A2 (FAMILY-MODULE-ONE-SESSION-PROMPT A2; review F8/F9/F11): the case-study data and money. The migration procedure
// (dump, snapshot md5, EXCEPT both ways, Up/Down/Up on ams_scratch with the seed ids compared) is quoted in PROGRESS ## A2.
//
// 2.1  FamilyCaseDataV1: the 14 new tables, the family totals columns; F9 seeds by their fixed ids (27 governorates each
//      with its national-id code, 7 income / 6 expense / 8 document types, 100 need-category nodes, 6 roots).
// 2.2  Lookups: a centre under a governorate, a village under the centre; a duplicate name 409; deactivate; the picker lists
//      active rows only; a caller without Beneficiaries.Settings.Manage gets 403.
// 2.3  Address: register with governorate/centre/village (names on the read); a village of another centre 400; the
//      canonical create without a governorate 400 (D6); the FAM alias create needs none and its PUT keeps the address.
// 2.4  Money: incomes + expenses -> net and per person (the sample family: 3000 / 3500 / -500 / -100); MonthlyIncome =
//      TotalIncome (D4); a person of another family 400; a duplicate line 400; an inactive type newly used 409.
// 2.5  Housing and research: PUT/GET with Arabic labels; an unknown value 400; floors 51 400.
// 2.6  F8: 10 parallel income PUTs + 5 parallel member adds on one family -> no 5xx, and the stored totals equal a fresh SUM.
// 2.8  ERD rule 6: a Left person's lines are kept but excluded from the totals; back to Active counts again.
// 2.7  Filters and sort: governorateId, noStandardAddress, netIncomeMax, researcherOpinion, sort=netIncome.
import { api, eq, familyHead, log, ok, request, sql, sql1, suite, familyBody, familyUpdateBody, legacyFamily } from './lib.mjs';
import { expectError } from './finlib.mjs';
import { newUser } from './rvlib.mjs';
import { ensureMoney, ensurePeople } from '../../fc/seed-sample-family.mjs';

export default async function fc2(f) {
  const s = suite('fc2');
  const { admin } = f.tokens;
  const gov = (code) => sql1(`select "Id" from ben."Governorates" where "Code"='${code}'`);
  const caseType = sql1(`select "Id" from ben."CaseTypes" where "IsActive" order by "CreatedAtUtc" limit 1`);
  const family = (name, extra = {}) => ({ nameAr: name, phone: null, declaredHouseholdSize: null, address: null, notes: null, caseTypeIds: [caseType],
    priorityId: null, incomeStatusId: null, monthlyIncome: null, incomeSources: null, governorateId: gov('21'), ...extra });
  const register = async (name, extra = {}, people = []) =>
    (await api('POST', '/api/families', admin, { family: family(name, extra), head: familyHead(`${name} رب`), beneficiaries: people }, [201])).id;
  const typeOf = (table, name) => sql1(`select "Id" from ben."${table}" where "NameAr"='${name}'`);

  await s.proof('2.1', 'FamilyCaseDataV1: 14 tables, totals columns, F9 seeds by fixed id', async () => {
    const tables = ['Governorates', 'Centers', 'Villages', 'IncomeTypes', 'ExpenseTypes', 'DocumentTypes', 'FamilyIncomes', 'FamilyExpenses',
      'FamilyHousing', 'FamilyResearch', 'NeedCategories', 'Needs', 'NeedDocuments']; // NWF: NeedLines dropped (13 left)
    eq(sql1(`select count(*) from information_schema.tables where table_schema='ben' and table_name in (${tables.map((t) => `'${t}'`).join(',')})`), '13', 'the 13 tables still there (NWF dropped NeedLines)');
    eq(sql1(`select count(*) from "__EFMigrationsHistory" where "MigrationId" like '%FamilyCaseDataV1'`), '1', 'FamilyCaseDataV1 applied');
    eq(sql1(`select count(*) from information_schema.columns where table_schema='ben' and table_name='Families' and column_name in ('GovernorateId','CenterId','VillageId','BenefitsFromFoodBank','HasRationCard','MembersCount','TotalIncome','TotalExpenses','NetIncome','IncomePerCapita','TotalNeedsCount','OpenNeedsCount','OpenFinanceAmount')`), '13', 'the 13 family columns (NWF: the line figures became OpenFinanceAmount)');
    eq(sql1(`select count(*) from ben."Governorates" where "Id"::text like '0f1c0201-%' and "Code" ~ '^[0-9]{2}$'`), '27', '27 seeded governorates, each with its code');
    eq(sql1(`select count(distinct "Code") from ben."Governorates" where "Id"::text like '0f1c0201-%'`), '27', 'codes unique');
    eq(sql1(`select string_agg(n::text, '/') from (select count(*) n from ben."IncomeTypes" where "Id"::text like '0f1c0202-%' union all select count(*) from ben."ExpenseTypes" where "Id"::text like '0f1c0203-%' union all select count(*) from ben."DocumentTypes" where "Id"::text like '0f1c0204-%') x`), '7/6/8', 'income/expense/document seeds');
    eq(sql1(`select count(*) from ben."NeedCategories" where "Id"::text like '0f1c0205-%'`), '100', '100 need-category nodes');
    eq(sql1(`select string_agg("NameAr" || ':' || "Target" || ':' || "IsSensitive", ' ' order by "SortOrder") from ben."NeedCategories" where "Level"=1 and "Id"::text like '0f1c0205-%'`),
      'طبي:2:true زواج:2:false أجهزة:1:false نجارة:1:false أثاث:1:false صيانة:1:false', 'the 6 roots: target and sensitivity');
    eq(sql1(`select "MinAge" || ':' || jsonb_array_length("SocialStatusFilter") from ben."NeedCategories" where "Id"='0f1c0205-0000-7000-8000-000002000000'`), '16:1', 'زواج: from 16, single only');
    eq(sql1(`select count(*) from ben."Families" f where f."MembersCount" <> (select count(*) from ben."Beneficiaries" b where b."FamilyId"=f."Id" and b."Status"=1)`), '0', 'MembersCount backfilled = active people on every family');
  });

  await s.proof('2.2', 'Lookups: centre/village chain, duplicate 409, deactivate, picker active only, 403 without Beneficiaries.Settings.Manage', async () => {
    const giza = gov('21');
    const c = (await api('POST', '/api/centers', admin, { nameAr: `KPROOF-FC2 مركز ${f.tag}`, parentId: giza, sortOrder: 5 }, [201])).id;
    await expectError('POST', '/api/centers', admin, { nameAr: `KPROOF-FC2 مركز ${f.tag}`, parentId: giza }, 409, 'CaseLookup.NameTaken');
    await expectError('POST', '/api/villages', admin, { nameAr: `KPROOF-FC2 قرية ${f.tag}` }, 400, 'CaseLookup.ParentRequired');
    const v = (await api('POST', '/api/villages', admin, { nameAr: `KPROOF-FC2 قرية ${f.tag}`, parentId: c }, [201])).id;
    const v2 = (await api('POST', '/api/villages', admin, { nameAr: `KPROOF-FC2 قرية ب ${f.tag}`, parentId: c }, [201])).id;
    const list = await api('GET', `/api/villages?centerId=${c}`, admin);
    eq(list.map((x) => x.nameAr).sort().join('|'), [`KPROOF-FC2 قرية ${f.tag}`, `KPROOF-FC2 قرية ب ${f.tag}`].sort().join('|'), 'villages of the centre');
    await api('PUT', `/api/villages/${v2}`, admin, { nameAr: `KPROOF-FC2 قرية ب ${f.tag}`, sortOrder: 0, isActive: false }, [204]);
    // The place search: any level, with the levels above it; a switched-off place, or one under it, is not offered.
    const places = async (text) => (await api('GET', `/api/families/lookups/places?search=${encodeURIComponent(text)}`, admin)).map((x) => [x.villageAr, x.centerAr].filter(Boolean).join(' < '));
    eq((await places(`قرية ${f.tag}`)).join('|'), `KPROOF-FC2 قرية ${f.tag} < KPROOF-FC2 مركز ${f.tag}`, 'the active village, with its centre');
    eq((await places(f.tag)).join('|'), [`KPROOF-FC2 قرية ${f.tag} < KPROOF-FC2 مركز ${f.tag}`, `KPROOF-FC2 مركز ${f.tag}`].join('|'), 'villages first, then the centre; not the inactive village');
    eq((await api('GET', `/api/families/lookups/places?search=${encodeURIComponent('الجيزة')}`, admin)).filter((x) => x.governorateId === giza && x.centerId == null).length, 1, 'a governorate alone');
    eq((await places('%')).length + (await places(' ')).length, 0, 'no wildcard, and nothing for no text');
    await expectError('GET', '/api/families/lookups/places?search=x', null, undefined, 401);
    await api('PUT', `/api/centers/${c}`, admin, { nameAr: `KPROOF-FC2 مركز ${f.tag}`, sortOrder: 5, isActive: false }, [204]);
    eq((await places(f.tag)).length, 0, 'an inactive centre hides its villages too');
    await api('PUT', `/api/centers/${c}`, admin, { nameAr: `KPROOF-FC2 مركز ${f.tag}`, sortOrder: 5, isActive: true }, [204]);
    const picker = await api('GET', `/api/families/lookups/case/villages?parentId=${c}`, admin);
    eq(picker.map((x) => x.id).join(), v, 'the picker lists the active village only');
    eq(sql1(`select "IsActive" from ben."Villages" where "Id"='${v2}'`), 'f', 'deactivated, not deleted');
    const plain = await newUser(admin, 'FC2-NOSET', []);
    const r = await request('POST', '/api/income-types', { token: plain.token, body: { nameAr: 'x' } });
    eq(r.status, 403, 'POST /api/income-types without Beneficiaries.Settings.Manage');
    f.fc2 = { center: c, village: v, giza };
  });

  await s.proof('2.3', 'Address: names on the read; a village of another centre 400; D6 governorate required (canonical only); alias PUT keeps it', async () => {
    const { center, village, giza } = f.fc2;
    const id = await register(`KPROOF-FC2 أسرة عنوان ${f.tag}`, { centerId: center, villageId: village, address: 'KPROOF شارع 1', benefitsFromFoodBank: true, hasRationCard: false });
    const d = await api('GET', `/api/families/${id}`, admin);
    eq(`${d.standardAddress.governorateAr}|${d.standardAddress.centerAr}|${d.standardAddress.villageAr}|${d.standardAddress.detail}`,
      `الجيزة|KPROOF-FC2 مركز ${f.tag}|KPROOF-FC2 قرية ${f.tag}|KPROOF شارع 1`, 'the address with its names');
    eq(`${d.benefitsFromFoodBank}/${d.hasRationCard}`, 'true/false', 'the two flags');
    await expectError('POST', '/api/families', admin, { family: family(`KPROOF-FC2 خطأ ${f.tag}`, { governorateId: gov('01'), centerId: center }), head: familyHead('KPROOF-FC2 رب خطأ') }, 400, 'Family.AddressChainInvalid');
    await expectError('POST', '/api/families', admin, { family: family(`KPROOF-FC2 بلا محافظة ${f.tag}`, { governorateId: null }), head: familyHead('KPROOF-FC2 رب بلا') }, 400, 'Family.GovernorateRequired');
    eq(sql1(`select count(*) from ben."Families" where "NameAr" like 'KPROOF-FC2 خطأ%' or "NameAr" like 'KPROOF-FC2 بلا محافظة%'`), '0', 'nothing written by the refused creates');
    const legacy = (await api('POST', '/api/families', admin, familyBody({ fullNameAr: `KPROOF-FC2 قديمة ${f.tag}`, caseTypeIds: [caseType], head: familyHead('KPROOF-FC2 رب قديم') }), [201])).id;
    eq(sql1(`select "GovernorateId" is null from ben."Families" where "Id"='${legacy}'`), 't', 'the FAM alias create needs no governorate');
    const old = legacyFamily(await api('GET', `/api/families/${id}`, admin));
    await api('PUT', `/api/families/${id}`, admin, familyUpdateBody(id, { fullNameAr: old.fullNameAr, phone: null, socialStatusId: null, caseTypeIds: [caseType] }), [204]);
    eq(sql1(`select "GovernorateId"='${giza}' and "VillageId"='${village}' and "BenefitsFromFoodBank" from ben."Families" where "Id"='${id}'`), 't', 'the alias PUT keeps the address and flags');
    f.fc2.addressed = id;
  });

  await s.proof('2.4', 'Money: the sample family 3000/3500/-500/-100; D4; person of another family 400; duplicate 400; inactive type 409', async () => {
    const sample = await ensurePeople(admin);
    const totals = await ensureMoney(admin, sample);
    eq(`${totals.totalIncome}|${totals.totalExpenses}|${totals.netIncome}|${totals.incomePerCapita}|${totals.membersCount}`, '3000|3500|-500|-100|5', 'the sample family');
    eq(sql1(`select "MonthlyIncome" = "TotalIncome" from ben."Families" where "Id"='${sample}'`), 't', 'D4: MonthlyIncome = TotalIncome');
    const read = await api('GET', `/api/families/${sample}/incomes`, admin);
    eq(`${read.total}|${read.lines.length}`, '3000|2', 'GET incomes: 2 lines, total 3000');
    ok(read.lines.every((l) => l.typeAr && !l.isRestricted), 'type names, nothing restricted');
    const stranger = sql1(`select "Id" from ben."Beneficiaries" where "FamilyId"<>'${sample}' limit 1`);
    const work = typeOf('IncomeTypes', 'عمل الأب (الزوج)');
    await expectError('PUT', `/api/families/${sample}/incomes`, admin, { lines: [{ beneficiaryId: stranger, typeId: work, amount: 10 }] }, 400, 'FamilyMoney.BeneficiaryNotInFamily');
    await expectError('PUT', `/api/families/${sample}/incomes`, admin, { lines: [{ typeId: work, amount: 10 }, { typeId: work, amount: 20 }] }, 400, 'FamilyMoney.LineDuplicate');
    const t = (await api('POST', '/api/income-types', admin, { nameAr: `KPROOF-FC2 نوع ${f.tag}` }, [201])).id;
    await api('PUT', `/api/income-types/${t}`, admin, { nameAr: `KPROOF-FC2 نوع ${f.tag}`, isActive: false }, [204]);
    await expectError('PUT', `/api/families/${f.fc2.addressed}/incomes`, admin, { lines: [{ typeId: t, amount: 10 }] }, 409, 'FamilyMoney.TypeInactive');
    eq(sql1(`select "TotalIncome" from ben."Families" where "Id"='${sample}'`), '3000.00', 'the refused PUTs changed nothing');
  });

  await s.proof('2.5', 'Housing and research: round trip with Arabic labels; unknown value 400; floors 51 400', async () => {
    const id = f.fc2.addressed;
    await api('PUT', `/api/families/${id}/housing`, admin, { dwellingType: 'Apartment', tenure: 'StateLand', floorsCount: 3, roomsCount: 2, bathroom: 'Private',
      roof: 'Concrete', walls: 'Block', flooring: 'Ceramic', paint: 'Full', overallCondition: 'Good', notes: 'KPROOF' }, [204]);
    const h = await api('GET', `/api/families/${id}/housing`, admin);
    eq(`${h.dwellingTypeAr}|${h.tenureAr}|${h.overallConditionAr}|${h.floorsCount}`, 'شقة|أملاك دولة|جيد|3', 'housing labels');
    await expectError('PUT', `/api/families/${id}/housing`, admin, { dwellingType: 'Castle' }, 400, 'FamilyCaseData.ValueInvalid');
    await expectError('PUT', `/api/families/${id}/housing`, admin, { floorsCount: 51 }, 400);
    await api('PUT', `/api/families/${id}/research`, admin, { researcherName: 'KPROOF باحث', researchDate: null, researcherOpinion: 'NeedsCompletion', aidInKind: false, aidCash: true }, [204]);
    const r = await api('GET', `/api/families/${id}/research`, admin);
    eq(`${r.researcherOpinionAr}|${r.aidCash}`, 'تحتاج استكمال|true', 'research');
    const d = await api('GET', `/api/families/${id}`, admin);
    eq(d.researcherOpinionAr, 'تحتاج استكمال', 'the opinion on the family read');
  });

  await s.proof('2.6', 'F8: 10 parallel income PUTs + 5 parallel member adds -> no 5xx; stored totals = a fresh SUM', async () => {
    const id = await register(`KPROOF-FC2 توازي ${f.tag}`);
    const work = typeOf('IncomeTypes', 'عمل الأب (الزوج)');
    const kids = typeOf('IncomeTypes', 'عمل الأبناء');
    const calls = [
      ...Array.from({ length: 10 }, (_, i) => request('PUT', `/api/families/${id}/incomes`, { token: admin, body: { lines: [{ typeId: work, amount: 100 + i }, { typeId: kids, amount: 7 * i }] } })),
      ...Array.from({ length: 5 }, (_, i) => request('POST', `/api/families/${id}/beneficiaries`, { token: admin, body: familyHead(`KPROOF-FC2 ابن ${i} ${f.tag}`, { relation: 'Son' }) })),
    ];
    const res = await Promise.all(calls);
    const statuses = res.map((r) => r.status);
    log(`fc2 2.6: statuses ${statuses.join(',')}`);
    ok(statuses.every((x) => x < 500), 'no 5xx');
    eq(statuses.filter((x) => x === 201).length, 5, 'the 5 member adds succeeded');
    eq(sql1(`select f."TotalIncome" = coalesce((select sum("Amount") from ben."FamilyIncomes" where "FamilyId"=f."Id"),0)
      and f."MembersCount" = (select count(*) from ben."Beneficiaries" where "FamilyId"=f."Id" and "Status"=1)
      and f."NetIncome" = f."TotalIncome" - f."TotalExpenses"
      and f."IncomePerCapita" = round(f."NetIncome" / f."MembersCount", 2) from ben."Families" f where f."Id"='${id}'`), 't', 'stored totals = fresh SUM / COUNT');
    eq(sql1(`select "MembersCount" from ben."Families" where "Id"='${id}'`), '6', 'head + 5 sons');
  });

  await s.proof('2.8', 'ERD rule 6 (Z fix): a Left person\'s income line is kept but not counted; back to Active counts again', async () => {
    const id = await register(`KPROOF-FC2 مغادر ${f.tag}`);
    const son = (await api('POST', `/api/families/${id}/beneficiaries`, admin, familyHead(`KPROOF-FC2 ابن مغادر ${f.tag}`, { relation: 'Son' }), [201])).id;
    const work = typeOf('IncomeTypes', 'عمل الأب (الزوج)');
    const kids = typeOf('IncomeTypes', 'عمل الأبناء');
    await api('PUT', `/api/families/${id}/incomes`, admin, { lines: [{ typeId: work, amount: 1000 }, { beneficiaryId: son, typeId: kids, amount: 600 }] }, [200]);
    let t = await api('GET', `/api/families/${id}`, admin);
    eq(`${t.totals.totalIncome}|${t.totals.membersCount}`, '1600|2', 'both lines count while the son is Active');
    await api('POST', `/api/families/${id}/beneficiaries/${son}/status`, admin, { status: 'Left', date: null, reason: 'KPROOF غادر الأسرة', reasonKind: 'Other' }, [204]);
    t = await api('GET', `/api/families/${id}`, admin);
    eq(`${t.totals.totalIncome}|${t.totals.membersCount}|${t.totals.incomePerCapita}`, '1000|1|1000', 'Left: his 600 is excluded, members 1');
    const read = await api('GET', `/api/families/${id}/incomes`, admin);
    eq(read.lines.length, 2, 'the line is kept (history)');
    await api('POST', `/api/families/${id}/beneficiaries/${son}/status`, admin, { status: 'Active', date: null, reason: 'KPROOF عاد', reasonKind: 'Other' }, [204]);
    t = await api('GET', `/api/families/${id}`, admin);
    eq(`${t.totals.totalIncome}|${t.totals.membersCount}`, '1600|2', 'back to Active: counted again');
  });

  await s.proof('2.7', 'Filters: governorate, no standard address, net income max, researcher opinion, sort=netIncome', async () => {
    const byGov = await api('GET', `/api/families?governorateId=${f.fc2.giza}&pageSize=500&page=0`, admin);
    ok(byGov.some((x) => x.id === f.fc2.addressed) && byGov.every((x) => x.standardAddress.governorateId === f.fc2.giza), 'governorate filter');
    const noAddr = await api('GET', '/api/families?noStandardAddress=true&page=0&pageSize=50', admin);
    ok(noAddr.length > 0 && noAddr.every((x) => x.standardAddress.governorateId === null), 'no standard address');
    const neg = await api('GET', '/api/families?netIncomeMax=-1&page=0&pageSize=200', admin);
    const sample = sql1(`select "Id" from ben."Families" where "NameAr"='KPROOF-FC أسرة العينة'`);
    ok(neg.some((x) => x.id === sample) && neg.every((x) => x.totals.netIncome <= -1), 'net income max');
    const op = await api('GET', '/api/families?researcherOpinion=NeedsCompletion&page=0&pageSize=200', admin);
    ok(op.some((x) => x.id === f.fc2.addressed) && op.every((x) => x.researcherOpinion === 'NeedsCompletion'), 'researcher opinion');
    const sorted = await api('GET', '/api/families?sort=netIncome&page=0&pageSize=50', admin);
    ok(sorted.every((x, i) => i === 0 || sorted[i - 1].totals.netIncome <= x.totals.netIncome), 'sorted by net income');
    await expectError('GET', '/api/families?researcherOpinion=Maybe', admin, undefined, 400);
  });

  return s.results;
}
