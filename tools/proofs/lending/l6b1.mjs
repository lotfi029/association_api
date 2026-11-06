// LR L6 + B1 + L7 gates (plan §12, owner review R1/R6/R11). L6: lend to a one-time need line → line «تم»; a replayed
// event → still one FamilyEvent; move a member with an open loan → 409; death → 200 + warning + timeline row (R1); merge →
// open lendings follow the survivor (R6), a Draft blocks the merge; deactivate → allowed. B1: summary = SQL, member filter,
// a Beneficiaries-View-only user gets rows with canManage=false and no values, facet = SQL, CSV gated by Export (R11). L7:
// dashboard = SQL, donor units = SQL.
import { api, expectError, log, sql, sql1, today, dayOffset } from './lrlib.mjs';
import { eq, ok, roleUser, suite, userToken, waitFor } from '../../../scripts/kproof/proofs/lib.mjs';
import { uploadPledge, download } from './upload.mjs';

const ROOT = '0f1c0205-0000-7000-8000-000003000000'; // «أجهزة» (not sensitive)
const CATEGORY = '0f1c0205-0000-7000-8000-000003010000';

export default async function l6b1(w) {
  const s = suite('l6b1');
  const { ids, tokens: t } = w;
  const free = async (product) => (await w.units(product)).filter((u) => u.status === 'Available');
  const lend = async (body, units) => {
    const d = await w.draft({ ...body, unitIds: units.map((u) => u.id) });
    await uploadPledge(t.sk, d.id);
    await api('PUT', `/api/inventory/lendings/${d.id}/handover`, t.sk, {}, [204]);
    return d;
  };
  const processed = (lendingId, type) => waitFor(
    () => sql1(`select 1 from shared.outbox_messages where type like 'Inventory.Contracts.Events.${type}%' and content::text like '%${lendingId}%' and processed_utc is not null`),
    `${type} processed`);
  const famEvents = (familyId, kind) => sql1(`select count(*) from ben."FamilyEvents" where "FamilyId"='${familyId}' and "Kind"=${kind}`);

  await s.proof('6.1', 'lend against a one-time need line → the line becomes «تم» (Fulfilled); one «الإعارة» family event', async () => {
    await w.receipt(ids.w1, ids.d1, [[ids.wheelchair, 2, 2500]]);
    const line = await api('POST', `/api/families/${ids.famA}/need-lines`, t.admin, {
      rootId: ROOT, beneficiaryId: null, categoryId: CATEGORY, description: 'KPROOF كرسي متحرك', quantity: 1, unit: null, unitCost: 2500,
      frequency: 'OneTime', startDate: today(), neededBy: null, providerOrPlace: null, priority: 'Normal', status: 'Open', notes: null,
    }, [200, 201]);
    const lineId = line.lineId;
    const [u] = await free(ids.wheelchair);
    const d = await lend({ familyId: ids.famA, beneficiaryId: ids.memberA, needLineId: lineId }, [u]);
    await processed(d.id, 'LendingHandedOver');
    eq(sql1(`select "Status" from ben."NeedLines" where "Id"='${lineId}'`), '4', 'need line Fulfilled (4)');
    eq(sql1(`select count(*) from ben."FamilyEvents" where "FamilyId"='${ids.famA}' and "Kind"=8 and "Payload"::text like '%${d.id}%'`), '1', 'one handover event');
    log(`  timeline: «${sql1(`select "ReasonText" from ben."FamilyEvents" where "FamilyId"='${ids.famA}' and "Kind"=8 and "Payload"::text like '%${d.id}%'`)}»`);
    w.needLending = d;
  });

  await s.proof('6.2', 'a replayed LendingHandedOver (processed_utc reset) → still one family event (inbox dedupe)', async () => {
    const id = w.needLending.id;
    const before = sql1(`select count(*) from ben."FamilyEvents" where "Payload"::text like '%${id}%'`);
    sql(`update shared.outbox_messages set processed_utc = null where type like 'Inventory.Contracts.Events.LendingHandedOver%' and content::text like '%${id}%'`);
    await processed(id, 'LendingHandedOver');
    eq(sql1(`select count(*) from ben."FamilyEvents" where "Payload"::text like '%${id}%'`), before, `family events ${before} → ${before}`);
  });

  await s.proof('6.3', 'move the member holding a lent unit to another household → 409 Family.HasOpenLendings (R1)', async () => {
    await expectError('POST', `/api/families/${ids.famA}/members/move`, t.admin, {
      beneficiaryIds: [ids.memberA], target: { existingFamilyId: ids.famB, newFamily: null },
      relations: [{ beneficiaryId: ids.memberA, relation: 'Brother', relationOther: null }], sourceNewHeadId: null, sourceRelations: null,
      reasonKind: 'Other', reasonText: 'KPROOF نقل',
    }, 409, 'Family.HasOpenLendings');
  });

  await s.proof('6.4', 'merge: a Draft lending blocks it; then open lendings follow the survivor (R6) with a row on both households', async () => {
    await w.receipt(ids.w1, ids.d2, [[ids.crutch, 2, 300]]);
    const [c] = await free(ids.crutch);
    const open = await lend({ familyId: ids.famC }, [c]);
    const draft = await w.draft({ familyId: ids.famC });
    const head = sql1(`select "Id" from ben."Beneficiaries" where "FamilyId"='${ids.famC}' limit 1`);
    const merge = { intoFamilyId: ids.famB, relations: [{ beneficiaryId: head, relation: 'Brother', relationOther: null }], reasonKind: 'Other', reasonText: 'KPROOF دمج' };
    const body = await expectError('POST', `/api/families/${ids.famC}/merge`, t.admin, merge, 409, 'Family.MergePendingDocuments');
    ok(JSON.stringify(body).includes('draftLending'), 'the blocker names draftLending');
    await api('PUT', `/api/inventory/lendings/${draft.id}/cancel`, t.sk, { reason: 'KPROOF' }, [204]);
    await api('POST', `/api/families/${ids.famC}/merge`, t.admin, merge, [204]);
    await waitFor(() => sql1(`select 1 from inv."Lendings" where "Id"='${open.id}' and "FamilyId"='${ids.famB}'`), 'lending moved');
    eq(sql1(`select "MergedFromFamilyId" from inv."Lendings" where "Id"='${open.id}'`), ids.famC, 'MergedFromFamilyId = the merged household');
    await processed(open.id, 'LendingMovedByMerge');
    eq(`${famEvents(ids.famB, 13)}/${famEvents(ids.famC, 13)}`, '1/1', 'a LendingMovedByMerge row on both households');
    const famBRows = await api('GET', `/api/families/${ids.famB}/lendings?state=open`, t.admin);
    ok(famBRows.some((r) => r.lendingId === open.id), 'the survivor shows the moved loan');
  });

  await s.proof('6.5', 'death of the member holding a unit → 200 { warnings } + MemberDiedWithLending row (R1, never blocked)', async () => {
    const r = await api('POST', `/api/families/${ids.famA}/beneficiaries/${ids.memberA}/status`, t.admin,
      { status: 'Deceased', date: today(), reason: 'KPROOF وفاة', reasonKind: 'Death' }, [200]);
    ok(r.warnings?.length === 1 && r.warnings[0].includes('عهدة'), `warning «${r.warnings?.[0]}»`);
    eq(famEvents(ids.famA, 12), '1', 'one MemberDiedWithLending row');
  });

  await s.proof('6.6', 'suspend a household with open loans → 204 (warning comes from /lendings/summary, never a block)', async () => {
    const sum = await api('GET', `/api/families/${ids.famB}/lendings/summary`, t.admin);
    ok(sum.openUnits > 0, `famB holds ${sum.openUnits} open unit(s)`);
    await api('POST', `/api/families/${ids.famB}/status`, t.admin, { status: 'Suspended', reason: 'KPROOF إيقاف' }, [204]);
    await api('POST', `/api/families/${ids.famB}/status`, t.admin, { status: 'Active', reason: null }, [204]);
  });

  await s.proof('B1.1', 'household summary = SQL (open units, ever lent); member filter returns only that member', async () => {
    const sum = await api('GET', `/api/families/${ids.famA}/lendings/summary`, t.admin);
    const sqlOpen = sql1(`select count(*) from inv."LendingItems" i join inv."Lendings" l on l."Id"=i."LendingId" where l."FamilyId"='${ids.famA}' and i."HandedOverAtUtc" is not null and i."ClosedAtUtc" is null`);
    const sqlEver = sql1(`select count(*) from inv."LendingItems" i join inv."Lendings" l on l."Id"=i."LendingId" where l."FamilyId"='${ids.famA}' and i."HandedOverAtUtc" is not null`);
    eq(`${sum.openUnits}/${sum.totalUnitsEverLent}`, `${sqlOpen}/${sqlEver}`, 'open / ever lent');
    const mine = await api('GET', `/api/families/${ids.famA}/lendings?memberId=${ids.memberA}`, t.admin);
    ok(mine.length > 0 && mine.every((r) => r.beneficiaryId === ids.memberA), 'member rows only');
    const viaMember = await api('GET', `/api/families/${ids.famA}/beneficiaries/${ids.memberA}/lendings?state=open`, t.admin);
    ok(viaMember.every((r) => r.beneficiaryId === ids.memberA && r.state === 'open'), 'the member route');
  });

  await s.proof('B1.2', 'a Beneficiaries.View-only user: rows readable, canManage=false, no unit value; CSV needs Export → 403', async () => {
    const viewer = roleUser('Employee');
    await api('POST', `/api/employees/${viewer.id}/permissions/grant`, t.admin, { permission: 'Inventory.Beneficiaries.View', reason: 'KPROOF LR B1', expiresAt: null }, [200, 204]);
    const vt = await userToken(t.admin, viewer);
    const rows = await api('GET', `/api/families/${ids.famA}/lendings`, vt);
    ok(rows.length > 0 && rows.every((r) => r.canManage === false), 'rows, canManage false');
    ok(!JSON.stringify(rows).match(/unitValue/i), 'no unit value field');
    await expectError('GET', `/api/inventory/lendable-units`, vt, undefined, 403);
    await expectError('GET', `/api/families/${ids.famA}/lendings/export.csv`, vt, undefined, 403);
    const csv = await download(t.admin, `/api/families/${ids.famA}/lendings/export.csv`);
    eq(csv.status, 200, 'CSV with Export');
    const pdf = await download(vt, `/api/families/${ids.famA}/lendings/statement`);
    eq(`${pdf.status}/${pdf.body.subarray(0, 4)}`, '200/%PDF', '«كشف عهد المستفيد» PDF');
    w.viewerToken = vt;
  });

  await s.proof('B1.3', 'list facet lending=has/overdue/open-ended = SQL; a row shows its open units', async () => {
    const facets = await api('GET', '/api/families/facets?includeInactive=true', t.admin);
    const has = sql1(`select count(distinct l."FamilyId") from inv."LendingItems" i join inv."Lendings" l on l."Id"=i."LendingId" join ben."Families" f on f."Id"=l."FamilyId" where i."HandedOverAtUtc" is not null and i."ClosedAtUtc" is null`);
    eq(String(facets.facets.lending.has), has, 'has = SQL');
    const openEnded = sql1(`select count(distinct l."FamilyId") from inv."LendingItems" i join inv."Lendings" l on l."Id"=i."LendingId" where i."HandedOverAtUtc" is not null and i."ClosedAtUtc" is null and l."PeriodType"=2`);
    eq(String(facets.facets.lending['open-ended']), openEnded, 'open-ended = SQL');
    const list = await api('GET', `/api/families?includeInactive=true&lending=has&pageSize=200&page=0`, t.admin);
    ok(list.some((f) => f.id === ids.famA && f.openLendingUnits > 0), 'famA listed with openLendingUnits');
    await expectError('GET', '/api/families?lending=bogus', t.admin, undefined, 400);
  });

  await s.proof('L7.1', 'dashboard KPIs = SQL; donor «أجهزة معارة» = SQL; product lending history lists every loan', async () => {
    const dash = await api('GET', '/api/inventory/lendings/dashboard', t.admin);
    eq(String(dash.onLoan), sql1(`select count(*) from inv."LendableUnits" where "Status"=2`), 'onLoan = SQL');
    eq(String(dash.available), sql1(`select count(*) from inv."LendableUnits" where "Status"=1`), 'available = SQL');
    const donor = await api('GET', `/api/inventory/lendings/suppliers/${ids.d1}/units`, t.admin);
    eq(String(donor.units), sql1(`select count(*) from inv."LendableUnits" where "SupplierId"='${ids.d1}' and "Status"<>6`), 'donor units = SQL');
    const hist = await api('GET', `/api/inventory/lendings/products/${ids.crutch}/history?page=0&pageSize=200`, t.admin);
    eq(String(hist.length), sql1(`select count(*) from inv."LendingItems" i join inv."LendableUnits" u on u."Id"=i."UnitId" where u."ProductId"='${ids.crutch}' and i."HandedOverAtUtc" is not null`), 'product history rows = SQL');
  });

  return s.results;
}
