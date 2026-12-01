// SPN family integration (the sponsorship engine): family and person actions see the engine's rows. Standalone: `node spn4.mjs`.
//
//   1  a person with a live need of his own can't die or leave (409 FamilyMember.HasLiveSponsorship)
//   2  a need line a live sponsorship need points at can't be closed (409 NeedLine.HasLiveUsage) or deleted (409 NeedLine.Linked)
//   3  a person with a live need can't be moved out (409 Family.HasOpenSponsorshipNeeds); a family with a live need can't be
//      merged away (409, the "spnLiveNeed" blocker)
//   4  a family that becomes inactive ends its live needs and their assignments on that day - nothing deleted; the family
//      can't be deleted while engine rows name it (409 Beneficiary.InUse «الكفالات»)
//   5  once the need ended, the line closes and the person's status changes
import { pathToFileURL } from 'node:url';
import { adminToken, api, eq, fail, familyBody, familyHead, freshNationalId, log, ok, sql1, suite, userToken } from './lib.mjs';
import { expectError } from './finlib.mjs';
import { secondApprover } from './spn1.mjs';

const APPLIANCES = '0f1c0205-0000-7000-8000-000003000000';
const node = (r, i = 0, j = 0) => `0f1c0205-0000-7000-8000-0000${r.toString(16).padStart(2, '0')}${i.toString(16).padStart(2, '0')}${j.toString(16).padStart(2, '0')}00`;

export default async function spn4(f) {
  const s = suite('spn4');
  const admin = f.tokens.admin;
  const tag = `SPF${Date.now().toString(36).toUpperCase()}`;
  const today = sql1(`select (now() at time zone 'Africa/Cairo')::date`);
  const monthly = sql1(`select "Id" from spn."DurationTypes" where "Unit" = 3 and "Every" = 1 and "IsActive" limit 1`) || fail('no monthly duration type');
  const other = await userToken(admin, await secondApprover(admin, tag));
  const social = sql1('select "Id" from ben."SocialStatuses" where "IsActive" order by "CreatedAtUtc" limit 1');
  const caseType = sql1('select "Id" from ben."CaseTypes" where "IsActive" order by "CreatedAtUtc" limit 1');
  const family = async (i) => {
    const name = `KPROOF-SPF أسرة ${tag}-${i}`;
    const id = (await api('POST', '/api/families', admin, familyBody({ fullNameAr: name, head: familyHead(name), socialStatusId: social, caseTypeIds: [caseType] }), [201])).id;
    const head = sql1(`select "Id" from ben."Beneficiaries" where "FamilyId"='${id}' and "IsHead"`);
    return { id, head };
  };
  const reason = { reasonKind: 'Other', reasonText: 'KPROOF-SPF إعادة هيكلة' };

  // Fixture: family F (head + son), a family need line, an approved cash need on the son linked to that line, assigned in
  // a Direct sponsorship. Family G is a merge / move target.
  const F = await family(1); const G = await family(2);
  const son = (await api('POST', `/api/families/${F.id}/beneficiaries`, admin, { fullNameAr: `KPROOF-SPF ابن ${tag}`, relation: 'Son', gender: 'Male', nationalId: freshNationalId('Male') }, [201])).id;
  const line = (await api('POST', `/api/families/${F.id}/need-lines`, admin, { rootId: APPLIANCES, categoryId: node(3, 1) }, [201])).lineId;
  const supplierId = (await api('POST', '/api/suppliers', admin, {
    nameAr: `KPROOF-كافل ${tag}`, supplierType: 'DonorIndividual', phone: '0103' + String(Math.floor(Math.random() * 9e6) + 1e6),
    email: null, address: null, contactPerson: null, taxNumber: null, notes: 'KPROOF spn4' }, [201])).id;
  const sps = (await api('POST', '/api/spn/sponsorships', admin, {
    type: 'Direct',
    sponsorship: { nameAr: `KPROOF-كفالة أسرة ${tag}`, fundId: null, createFund: true, targetFamilies: null, startDate: today, endDate: null, notes: null },
    sponsor: { supplierId, share: 'Full', paysIn: 'Cash', durationTypeId: null, amount: null, startDate: today, endDate: null, notes: null },
  }, [201])).id;
  const need = (await api('POST', `/api/spn/families/${F.id}/needs`, admin, {
    need: { beneficiaryId: son, needLineId: line, titleAr: `KPROOF مصروف ${tag}`, kind: 'Repeating', nature: 'Cash',
      durationTypeId: monthly, dueDate: today, endDate: null, itemId: null, warehouseId: null, priceSource: 'Manual', notes: null },
    cost: { quantity: null, unitPrice: null, amount: 250 }, cashAlternative: null }, [201])).id;
  await api('POST', `/api/spn/needs/${need}/submit`, admin, undefined, [200]);
  await api('POST', `/api/spn/needs/${need}/approve`, other, { approve: true, note: null }, [204]);
  await api('POST', `/api/spn/sponsorships/${sps}/activate`, admin, undefined, [204]);
  const assignment = (await api('POST', `/api/spn/sponsorships/${sps}/assignments`, admin, { needId: need, memberId: null, fromDate: today }, [201])).id;
  const number = sql1(`select "Number" from spn."Needs" where "Id"='${need}'`);
  log(`  fixture: family ${F.id}, son ${son}, line ${line}, need ${number}, assignment ${assignment}`);

  await s.proof('1', 'a person with a live need can\'t die or leave', async () => {
    const e = await expectError('POST', `/api/families/${F.id}/beneficiaries/${son}/status`, admin,
      { status: 'Deceased', date: null, reason: 'KPROOF وفاة', reasonKind: 'Death' }, 409, 'FamilyMember.HasLiveSponsorship');
    ok(JSON.stringify(e).includes(number), `the refusal names ${number}`);
    await expectError('POST', `/api/families/${F.id}/beneficiaries/${son}/status`, admin,
      { status: 'Left', date: null, reason: 'KPROOF سفر', reasonKind: 'Travel' }, 409, 'FamilyMember.HasLiveSponsorship');
  });

  await s.proof('2', 'a linked need line can\'t be closed or deleted', async () => {
    await expectError('POST', `/api/need-lines/${line}/status`, admin, { status: 'Cancelled', note: 'KPROOF' }, 409, 'NeedLine.HasLiveUsage');
    await expectError('DELETE', `/api/need-lines/${line}`, admin, undefined, 409, 'NeedLine.Linked');
  });

  await s.proof('3', 'move and merge are blocked by a live need', async () => {
    const e = await expectError('POST', `/api/families/${F.id}/members/move`, admin, {
      beneficiaryIds: [son], target: { existingFamilyId: G.id, newFamily: null },
      relations: [{ beneficiaryId: son, relation: 'Other', relationOther: 'قريب' }], sourceNewHeadId: null, sourceRelations: null, ...reason }, 409, 'Family.HasOpenSponsorshipNeeds');
    ok(JSON.stringify(e).includes('KPROOF-SPF ابن'), 'the refusal names the person');
    const blockers = await api('GET', `/api/families/${F.id}/restructure-blockers`, admin);
    const live = blockers.find((b) => b.code === 'spnLiveNeed');
    eq(live?.count, 1, 'one live need blocks a merge');
    const r = await expectError('POST', `/api/families/${F.id}/merge`, admin, {
      intoFamilyId: G.id, relations: [{ beneficiaryId: F.head, relation: 'Brother' }, { beneficiaryId: son, relation: 'Other', relationOther: 'ابن أخ' }], ...reason }, 409);
    ok(['Family.MergePendingDocuments', 'Family.MergeOpenLoan'].includes(r.title), `merge refused (${r.title})`);
  });

  await s.proof('4', 'an inactive family ends its live needs; a family with engine rows can\'t be deleted', async () => {
    await api('PUT', `/api/families/${F.id}/active`, admin, { isActive: false }, [204]);
    eq(sql1(`select "Status" from spn."Needs" where "Id"='${need}'`), '5', 'the need ended');
    eq(sql1(`select "Status" from spn."Assignments" where "Id"='${assignment}'`), '2', 'the assignment ended');
    eq(sql1(`select count(*) from spn."Needs" where "Id"='${need}'`), '1', 'nothing deleted');
    eq(sql1(`select count(*) from spn."Events" where "SubjectId" in ('${need}','${assignment}') and "Kind"='ended'`), '2', 'both ends recorded');
    const e = await expectError('DELETE', `/api/families/${F.id}`, admin, undefined, 409, 'Beneficiary.InUse');
    ok(JSON.stringify(e).includes('الكفالات'), 'the refusal names the sponsorship engine');
  });

  await s.proof('5', 'once the need ended, the line closes and the person\'s status changes', async () => {
    await api('POST', `/api/need-lines/${line}/status`, admin, { status: 'Cancelled', note: 'KPROOF' }, [204]);
    await api('POST', `/api/families/${F.id}/beneficiaries/${son}/status`, admin, { status: 'Left', date: null, reason: 'KPROOF سفر', reasonKind: 'Travel' }, [204]);
  });

  return s.results;
}

if (import.meta.url === pathToFileURL(process.argv[1]).href) {
  const admin = await adminToken();
  const results = await spn4({ tokens: { admin } });
  const failed = results.filter((r) => !r.pass);
  console.log(`spn4: ${results.length - failed.length}/${results.length} passed`);
  for (const r of failed) console.log(`  FAIL ${r.id} ${r.title}: ${r.error}`);
  process.exit(failed.length ? 1 : 0);
}
