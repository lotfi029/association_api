// INV3 P4 proofs - one lending item («كرسي متحرك») through its whole life on the V3 engine (plan P4, 12 steps). After every
// step: /lending/reconcile is empty (D18), the lending item page's KPIs match the unit column, and the timeline shows the
// step's event. Then the extra checks: SI/SA of the item refused, the dashboard = the page.
import { api, sql1, eq, ok, suite, log, roleUser, userToken } from '../proofs/lib.mjs';
import { expectError, families, group, plainItem, roleOnlyUser, supplier, tag, unit } from './inv3lib.mjs';

const API_URL = process.env.AMS_API_URL ?? 'http://localhost:5280';
const R = { ob: 'opening-balances', pr: 'purchase-receipts', si: 'stock-issues', st: 'stock-transfers', sa: 'stock-adjustments' };
const doc = (k, id = '') => `/api/inventory/${R[k]}${id ? `/${id}` : ''}`;
const line = (itemId, qty, extra = {}) => ({
  itemId, uomId: null, qty, rate: null, countedQty: null, returnAgainstLineId: null, purchaseOrderLineId: null,
  serialNumbers: null, autoNumber: false, unitIds: null, notes: null, ...extra,
});
const today = () => sql1(`select (now() at time zone 'Africa/Cairo')::date`);
const plus = (d) => sql1(`select ((now() at time zone 'Africa/Cairo')::date + ${d})::text`);
const header = (h) => ({
  postingDate: today(), sourceWarehouseId: null, targetWarehouseId: null, receiptKind: null, supplierId: null, issueTo: null,
  familyId: null, beneficiaryId: null, purchaseOrderId: null, reason: null, referenceNumber: null, notes: 'KPROOF INV3 P4', ...h,
});
const PNG = Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a, 0, 0, 0, 0x0d, 0x49, 0x48, 0x44, 0x52, 0, 0, 0, 1, 0, 0, 0, 1]);

export default async function lending(admin) {
  const s = suite('inv3-lending');
  const t = tag();
  const piece = await unit(admin, 'قطعة', 'pc', false);
  const g = await group(admin, 'أجهزة تعويضية');
  const wh = async (code, name) => (await api('POST', '/api/inventory/warehouses', admin, { code: `${code}-${t}`, nameAr: `${name} ${t}`, warehouseType: 'Main', categoryId: '0193a000-0000-7000-8000-00000000c001', address: null, notes: 'KPROOF INV3' })).id;
  const main = await wh('KP4-M', 'KPROOF مخزن رئيسي');
  const branch = await wh('KP4-B', 'KPROOF فرع');
  const donor = await supplier(admin, false);
  const fams = (await families(admin, 6)).slice(3, 6);
  const [f1, f2, f3] = fams;
  const im = roleUser('InventoryManager');
  const imToken = await userToken(admin, im);
  const chair = await plainItem(admin, `KPROOF كرسي متحرك ${t}`, g, piece, `KP4-WC-${t}`);
  log(`  fixture: chair ${chair}, Main ${main}, Branch ${branch}, families ${fams.join(' ')}, approver ${im.userName}`);

  const bal = (w) => sql1(`select coalesce((select "ActualQty"::numeric(18,0)::text from inv."StockBalances" where "ItemId"='${chair}' and "WarehouseId"='${w}'), '0')`);
  const statuses = () => sql1(`select coalesce(string_agg(s || ' ' || n, ', ' order by s), '-') from (select "Status"::int s, count(*) n from inv."LendableUnits" where "ItemId"='${chair}' and "Status" <> 6 group by 1) x`);
  const lastEvent = () => sql1(`select e."EventType"::int from inv."LendableUnitEvents" e join inv."LendableUnits" u on u."Id"=e."UnitId" where u."ItemId"='${chair}' order by e."OccurredAtUtc" desc, e."Id" desc limit 1`);
  const check = async (label, expect) => {
    const recon = await api('GET', '/api/inventory/lending/reconcile', admin);
    const ov = await api('GET', `/api/inventory/items/${chair}/lending/overview`, admin);
    const ev = await api('GET', `/api/inventory/items/${chair}/lending/events?page=0&pageSize=1`, admin);
    const k = ov.kpis;
    log(`  [${label}] balance Main ${bal(main)} Branch ${bal(branch)}; psql units (status count) ${statuses()}; reconcile ${JSON.stringify(recon)};`
      + ` page KPIs total ${k.total} avail ${k.available} onLoan ${k.onLoan} maint ${k.underMaintenance} pendRet ${k.pendingRetirement} retired ${k.retired} lost ${k.lost};`
      + ` timeline newest ${ev[0]?.event.eventType} (${ev[0]?.unitNumber})`);
    eq(recon.length, 0, `${label}: reconcile empty`);
    for (const [key, v] of Object.entries(expect)) eq(String(key === 'main' ? bal(main) : key === 'branch' ? bal(branch) : k[key]), String(v), `${label}: ${key}`);
    eq(String(ev[0]?.event.eventType ? 1 : 0), String(lastEvent() ? 1 : 0), `${label}: timeline has the newest event`);
    return ov;
  };
  const submit = async (k, h, lines) => {
    const c = await api('POST', doc(k), admin, { header: header(h), lines });
    await api('POST', `${doc(k, c.id)}/submit`, admin, {});
    return c;
  };
  const units = (where) => sql1(`select string_agg("Id"::text, ',' order by "UnitNumber") from inv."LendableUnits" where "ItemId"='${chair}' and ${where}`).split(',');
  const newLending = (familyId, unitIds, periodType, expected) => api('POST', '/api/inventory/lendings', admin, {
    familyId, beneficiaryId: null, warehouseId: main, purpose: 'KPROOF', periodType, lentOn: null,
    expectedReturnDate: expected, receiverName: 'KPROOF', receiverNationalId: null, receiverPhone: null, isHistorical: false, notes: null, unitIds,
  });
  const pledge = async (lendingId, token = admin) => {
    const form = new FormData();
    form.append('file', new Blob([PNG]), 'تعهد.png');
    const res = await fetch(`${API_URL}/api/inventory/lendings/${lendingId}/attachments?kind=Pledge`, { method: 'POST', headers: { Authorization: `Bearer ${token}` }, body: form });
    ok(res.status === 200, `pledge upload ${res.status}`);
  };
  const items = async (lendingId) => (await api('GET', `/api/inventory/lendings/${lendingId}`, admin)).items;
  let L1, L2;

  await s.proof('P4.1', 'item flagged lendable; after stock exists the flag is locked (Item.LendableLocked)', async () => {
    await api('PUT', `/api/inventory/items/${chair}/lendable`, admin, { isLendable: true, defaultLoanDays: 30 });
    eq(sql1(`select "IsLendable"::text || ' ' || "DefaultLoanDays" from inv."Items" where "Id"='${chair}'`), 'true 30', 'flag');
  });

  await s.proof('P4.2', 'OB Main: 2 units with serials → balance 2, 2 Available; the flag is now locked', async () => {
    const ob = await submit('ob', { targetWarehouseId: main }, [line(chair, 2, { rate: 1200, serialNumbers: [`WC-${t}-1`, `WC-${t}-2`] })]);
    log(`  ${ob.number}`);
    await check('2', { main: 2, total: 2, available: 2 });
    await expectError('PUT', `/api/inventory/items/${chair}/lendable`, admin, { isLendable: false, defaultLoanDays: null }, 409, 'Item.LendableLocked');
  });

  await s.proof('P4.3', 'PR Donation: 3 units → balance 5, 5 Available', async () => {
    const pr = await submit('pr', { targetWarehouseId: main, receiptKind: 'Donation', supplierId: donor }, [line(chair, 3, { rate: 1500, autoNumber: true })]);
    log(`  ${pr.number}`);
    await check('3', { main: 5, total: 5, available: 5 });
  });

  await s.proof('P4.4', 'lending to F1: 2 units, Fixed 30 days, pledge attached → hand over → balance 3, 2 OnLoan', async () => {
    L1 = await newLending(f1, units('"Status" = 1').slice(0, 2), 'Fixed', plus(30));
    await pledge(L1.id);
    await api('PUT', `/api/inventory/lendings/${L1.id}/handover`, admin, { lentOn: null });
    log(`  ${L1.number} handed over; ledger: ${sql1(`select count(*) || ' rows ' || sum("ActualQty")::numeric(18,0) from inv."StockLedgerEntries" where "VoucherId"='${L1.id}' and "VoucherType"=6`)}`);
    await check('4', { main: 3, onLoan: 2, available: 3 });
  });

  await s.proof('P4.5', 'extend the period by 15 days → the period change is logged', async () => {
    await api('PUT', `/api/inventory/lendings/${L1.id}/period`, admin, { changeType: 'Extend', newDate: plus(45), reason: 'KPROOF تمديد' });
    const changes = sql1(`select count(*) || ' ' || max("NewDate")::text from inv."LendingPeriodChanges" where "LendingId"='${L1.id}'`);
    log(`  psql period changes: ${changes}`);
    eq(changes, `1 ${plus(45)}`, 'period change row');
    await check('5', { main: 3, onLoan: 2 });
  });

  await s.proof('P4.6', 'return: unit 1 ToStock (Fair), unit 2 ToMaintenance → balance 5, 4 Available, 1 Maintenance', async () => {
    const [a, b] = await items(L1.id);
    await api('POST', `/api/inventory/lendings/${L1.id}/returns`, admin, {
      returnedOn: today(), returnedByName: 'KPROOF', warehouseId: main, notes: null,
      lines: [{ lendingItemId: a.id, conditionIn: 'Fair', outcome: 'ToStock', note: null }, { lendingItemId: b.id, conditionIn: 'Poor', outcome: 'ToMaintenance', note: null }],
    });
    await check('6', { main: 5, available: 4, underMaintenance: 1 });
  });

  await s.proof('P4.7', 'maintenance out → Available → 5 Available', async () => {
    const [m] = units('"Status" = 3');
    await api('PUT', `/api/inventory/lendable-units/${m}/maintenance`, admin, { underMaintenance: false, note: 'KPROOF أُصلح' });
    await check('7', { main: 5, available: 5, underMaintenance: 0 });
  });

  await s.proof('P4.8', 'ST Main → Branch with 1 picked unit → Main 4, Branch 1, the unit Moved', async () => {
    const [pick] = units('"Status" = 1');
    await submit('st', { sourceWarehouseId: main, targetWarehouseId: branch }, [line(chair, 1, { unitIds: [pick] })]);
    log(`  moved event: ${sql1(`select "EventType"::int from inv."LendableUnitEvents" where "UnitId"='${pick}' order by "OccurredAtUtc" desc limit 1`)}`);
    await check('8', { main: 4, branch: 1, available: 5 });
  });

  await s.proof('P4.9', 'lending to F2: 1 unit → hand over → return Lost → balance 3, 1 Lost', async () => {
    L2 = await newLending(f2, units(`"Status" = 1 and "WarehouseId" = '${main}'`).slice(0, 1), 'Open', null);
    await pledge(L2.id);
    await api('PUT', `/api/inventory/lendings/${L2.id}/handover`, admin, { lentOn: null });
    await check('9a', { main: 3, onLoan: 1 });
    const [x] = await items(L2.id);
    const r = await api('POST', `/api/inventory/lendings/${L2.id}/returns`, admin, {
      returnedOn: today(), returnedByName: 'KPROOF', warehouseId: main, notes: null, lines: [{ lendingItemId: x.id, conditionIn: 'Damaged', outcome: 'Lost', note: 'KPROOF فُقد' }],
    });
    log(`  return ${r.number}: retirement request ${r.retirementRequestId}; lost writes no ledger row: ${sql1(`select count(*) from inv."StockLedgerEntries" where "VoucherId"='${r.id}'`)}`);
    await check('9b', { main: 3, lost: 1, pendingRetirement: 1 });
    await api('PUT', `/api/inventory/retirement-requests/${r.retirementRequestId}/approve`, imToken, { note: 'KPROOF', disposalMethod: null }, [200, 204]);
    await check('9c', { main: 3, retired: 1, lost: 0 });
  });

  await s.proof('P4.10', 'found the lost unit back into Main → balance 4, Available', async () => {
    const [lostUnit] = units('"Status" = 5');
    await api('POST', `/api/inventory/lendable-units/${lostUnit}/found`, admin, { warehouseId: main, condition: 'Good', note: 'KPROOF عُثر عليه' }, [200, 204]);
    log(`  found ledger: ${sql1(`select "VoucherType" || ' ' || "ActualQty"::numeric(18,0) from inv."StockLedgerEntries" where "VoucherId"='${lostUnit}'`)}`);
    await check('10', { main: 4, available: 5, retired: 0 });
  });

  await s.proof('P4.11', 'retirement of 1 unit (Damaged): the requester finishes it in one step (NOAPP), and only once → balance 3, 1 Retired', async () => {
    const [u] = units(`"Status" = 1 and "WarehouseId" = '${main}'`);
    const rq = await api('POST', '/api/inventory/retirement-requests', admin, { warehouseId: main, reason: 'Damaged', details: 'KPROOF', disposalMethod: null, unitIds: [u], lines: null });
    const id = rq.id ?? rq;
    await check('11a', { main: 4, pendingRetirement: 1 });
    await api('PUT', `/api/inventory/retirement-requests/${id}/approve`, admin, { note: 'KPROOF', disposalMethod: null }, [200, 204]);
    await expectError('PUT', `/api/inventory/retirement-requests/${id}/approve`, imToken, { note: null, disposalMethod: null }, 409, 'Retirement.NotPending');
    await check('11b', { main: 3, retired: 1 });
  });

  await s.proof('P4.12', 'opening loan: 1 unit already with F3 → balance unchanged (3), 1 more OnLoan, no ledger row', async () => {
    const before = sql1(`select count(*) from inv."StockLedgerEntries" where "ItemId"='${chair}'`);
    const op = await api('POST', '/api/inventory/lendings/opening', admin, {
      familyId: f3, beneficiaryId: null, warehouseId: main, productId: chair, supplierId: null, count: 1, serialNumbers: [`WC-${t}-OPEN`],
      condition: 'Good', unitValue: 1000, purpose: 'KPROOF', periodType: 'Open', lentOn: plus(-60), expectedReturnDate: null, receiverName: 'KPROOF',
      receiverNationalId: null, receiverPhone: null, notes: null,
    });
    log(`  ${op.number}; ledger rows of the item before ${before}, after ${sql1(`select count(*) from inv."StockLedgerEntries" where "ItemId"='${chair}'`)}`);
    eq(sql1(`select count(*) from inv."StockLedgerEntries" where "ItemId"='${chair}'`), before, 'no ledger row');
    await check('12', { main: 3, onLoan: 1 });
  });

  await s.proof('P4.13', 'SI and SA of the item refused; the dashboard (productId) = the page', async () => {
    const si = await api('POST', doc('si'), admin, { header: header({ sourceWarehouseId: main, issueTo: 'Internal', reason: 'KPROOF' }), lines: [line(chair, 1)] });
    await expectError('POST', `${doc('si', si.id)}/submit`, admin, {}, 400, 'Issue.ItemIsLendable');
    const sa = await api('POST', doc('sa'), admin, { header: header({ targetWarehouseId: main, reason: 'KPROOF' }), lines: [line(chair, 0, { countedQty: 2 })] });
    await expectError('POST', `${doc('sa', sa.id)}/submit`, admin, {}, 400, 'Adjustment.ItemIsLendable');
    const dash = await api('GET', `/api/inventory/lendings/dashboard?productId=${chair}`, admin);
    const ov = await api('GET', `/api/inventory/items/${chair}/lending/overview`, admin);
    log(`  dashboard available ${dash.available} onLoan ${dash.onLoan} maint ${dash.underMaintenance} openEnded ${dash.openEnded}; page ${ov.kpis.available}/${ov.kpis.onLoan}/${ov.kpis.underMaintenance}/${ov.kpis.openEnded}`);
    eq(`${dash.available}/${dash.onLoan}/${dash.underMaintenance}/${dash.openEnded}`, `${ov.kpis.available}/${ov.kpis.onLoan}/${ov.kpis.underMaintenance}/${ov.kpis.openEnded}`, 'dashboard = page');
    const alias = await api('GET', `/api/inventory/lendings/products/${chair}/history`, admin);
    eq(JSON.stringify(alias.kpis), JSON.stringify(ov.kpis), 'old history route = overview');
    log(`  page header: ${JSON.stringify(ov.header)}; donors ${JSON.stringify(ov.donors.map((d) => [d.supplierNameAr, d.units]))}; retirements ${ov.retirements.length}`);
  });

  await s.proof('P4.14', 'register (plan §2b): a thin call that creates and submits an OB with the serials; response { ids }', async () => {
    const cane = await plainItem(admin, `KPROOF عكاز ${t}`, g, piece, `KP4-CANE-${t}`);
    await api('PUT', `/api/inventory/items/${cane}/lendable`, admin, { isLendable: true, defaultLoanDays: 60 });
    const r = await api('POST', '/api/inventory/lendable-units/register', admin, {
      productId: cane, warehouseId: main, count: 2, condition: 'Fair', serialNumbers: [`CANE-${t}-1`, `CANE-${t}-2`], notes: null, acquiredOn: null, unitValue: 300,
    });
    const ob = sql1(`select d."Number" || ' ' || d."Status" from inv."StockDocuments" d join inv."StockDocumentItems" l on l."DocumentId"=d."Id" where l."ItemId"='${cane}'`);
    log(`  ids ${r.ids.length}; created ${ob}; units ${sql1(`select string_agg("SerialNumber" || '/' || "Condition", ',' order by "SerialNumber") from inv."LendableUnits" where "ItemId"='${cane}'`)}; balance ${sql1(`select "ActualQty"::numeric(18,0) || ' / ' || "StockValue" from inv."StockBalances" where "ItemId"='${cane}'`)}`);
    eq(r.ids.length, 2, 'two unit ids');
    ok(/^OB-\d{4}-\d{4} 2$/.test(ob), 'a submitted OB');
    eq((await api('GET', '/api/inventory/lending/reconcile', admin)).length, 0, 'reconcile');
  });

  // ---- association_docs#243: «المطلوب الآن» as one list, and what its rows and a loan's page say ----
  // Loans of a warehouse of its own, so the counts are exact. An opening loan may start, and end, before today.
  let desk, bed, member;
  const loans = {};
  const opened = async (key, extra) => {
    const r = await api('POST', '/api/inventory/lendings/opening', admin, {
      familyId: f1, beneficiaryId: null, warehouseId: desk, productId: bed, supplierId: null, count: 1, serialNumbers: null, condition: 'Good',
      unitValue: null, purpose: 'KPROOF', periodType: 'Fixed', lentOn: plus(-200), expectedReturnDate: null, receiverName: `KPROOF مستلم ${key}`,
      receiverNationalId: null, receiverPhone: '01000000243', notes: null, ...extra,
    });
    loans[key] = r.id;
  };
  const lent = (token, query) => api('GET', `/api/inventory/lendings?warehouseId=${desk}&${query}`, token);
  const names = (rows) => rows.map((r) => Object.keys(loans).find((k) => loans[k] === r.id) ?? r.id);
  const giveBack = (id, lineId) => api('POST', `/api/inventory/lendings/${id}/returns`, admin, {
    returnedOn: today(), returnedByName: 'KPROOF', warehouseId: desk, notes: null, lines: [{ lendingItemId: lineId, conditionIn: 'Good', outcome: 'ToStock', note: null }],
  });

  await s.proof('LN.1', '?due=now: late (the most late first), due soon, open for long, and nothing else; paged by the server', async () => {
    desk = await wh('KP4-N', 'KPROOF مخزن المطلوب الآن');
    bed = await plainItem(admin, `KPROOF سرير ${t}`, g, piece, `KP4-BED-${t}`);
    await api('PUT', `/api/inventory/items/${bed}/lendable`, admin, { isLendable: true, defaultLoanDays: 30 });
    member = sql1(`select "Id" from ben."Beneficiaries" where "FamilyId"='${f1}' and "Status"=1 order by "BeneficiaryNumber" limit 1`);
    ok(member, 'the family has an active member');
    await opened('long', { periodType: 'Open' });
    await opened('soon', { expectedReturnDate: plus(3) });
    await opened('late', { expectedReturnDate: plus(-5), count: 2, beneficiaryId: member });
    await opened('later', { expectedReturnDate: plus(-1) });
    await opened('fine', { expectedReturnDate: plus(60) });
    await opened('fresh', { periodType: 'Open', lentOn: plus(-1) });
    const rows = names(await lent(admin, 'due=now'));
    log(`  ${rows.join(' ')}`);
    eq(rows.join(' '), 'late later soon long', 'the order');
    eq(names(await lent(admin, 'due=now&page=1&pageSize=3')).join(' '), 'long', 'the second page of three');
    await expectError('GET', '/api/inventory/lendings?due=tomorrow', admin, undefined, 400);
  });

  await s.proof('LN.2', 'a row and the loan itself name the family, the member and the devices still out; no names without Beneficiaries.View', async () => {
    const family = sql1(`select "NameAr" from ben."Families" where "Id"='${f1}'`);
    const person = sql1(`select "FullNameAr" from ben."Beneficiaries" where "Id"='${member}'`);
    for (const role of ['InventoryManager', 'Storekeeper', 'Auditor']) {
      const token = await userToken(admin, await roleOnlyUser(admin, role, `lend-${role.toLowerCase()}`));
      const [late, later] = await lent(token, 'due=now');
      eq(late.familyNameAr, family, `${role}: the family`);
      eq(late.memberNameAr, person, `${role}: the member`);
      eq(late.receiverPhone, '01000000243', `${role}: the phone of the receiver`);
      eq(JSON.stringify(late.devices), JSON.stringify([{ nameAr: `KPROOF سرير ${t}`, count: 2 }]), `${role}: the devices`);
      eq(later.memberNameAr ?? null, null, `${role}: a loan that names no member`);
      const { lending } = await api('GET', `/api/inventory/lendings/${loans.late}`, token);
      eq(`${lending.familyNameAr}/${lending.memberNameAr}`, `${family}/${person}`, `${role}: the loan itself`);
    }
    const name = `KproofLendOnly${t}`;
    const { id } = await api('POST', '/api/roles', admin, { name, nameAr: `KPROOF إعارة فقط ${t}`, description: 'KPROOF #243' }, [201]);
    await api('PUT', `/api/roles/${id}/permissions`, admin, { permissions: ['Inventory.Lending.View'] });
    const only = await userToken(admin, await roleOnlyUser(admin, name, `lend-only-${t.toLowerCase()}`));
    const [late] = await lent(only, 'due=now');
    eq([late.familyNumber, late.familyNameAr, late.familyPhone, late.memberNameAr].join('|'), '|||', 'Lending.View alone: no names');
    eq(late.receiverPhone, '01000000243', 'Lending.View alone: the receiver is the loan\'s own');
  });

  await s.proof('LN.3', 'the dashboard counts the same loans; ?open=true is what the families still hold; the state says «الأسرة»', async () => {
    const d = await api('GET', `/api/inventory/lendings/dashboard?warehouseId=${desk}`, admin);
    eq(`${d.overdueLoans}/${d.dueSoonLoans}/${d.openFollowUpLoans}`, '2/1/1', 'late / due soon / open for long, in loans');
    eq(`${d.overdue}/${d.onLoan}`, '3/7', 'the devices of the late loans, and all that are out');
    await giveBack(loans.late, (await items(loans.late))[0].id);
    await giveBack(loans.fine, (await items(loans.fine))[0].id);
    const [late] = await lent(admin, 'due=now');
    eq(`${late.id === loans.late} ${late.status} ${late.devices[0].count}`, 'true PartiallyReturned 1', 'one device back: still late, with one device');
    const open = await lent(admin, 'open=true');
    eq(names(open).sort().join(' '), 'fresh late later long soon', 'with the families');
    eq(open.find((r) => r.id === loans.soon).statusAr, 'لدى الأسرة', 'the state');
    const done = await api('GET', `/api/inventory/lendings/${loans.fine}`, admin);
    eq(`${done.lending.status} ${done.lending.devices.length}`, 'Returned 0', 'a finished loan has nothing out');
  });

  // ---- association_docs#245: a device and a retirement request each say everything their row, window and page show ----
  // Devices of the same warehouse of its own; everything is read through the call, as the roles that work with them.
  const RETIRE = '/api/inventory/retirement-requests';
  const device = (id, token = admin) => api('GET', `/api/inventory/lendable-units/${id}`, token);
  const retireThese = async (unitIds, extra = {}) => (await api('POST', RETIRE, admin, {
    warehouseId: desk, reason: 'Damaged', details: 'KPROOF انكسر الإطار', disposalMethod: null, unitIds, lines: null, ...extra,
  }, [201])).id;
  const only = async () => userToken(admin, await roleOnlyUser(admin, `KproofLendOnly${t}`, `lend-only-${t.toLowerCase()}`));
  let lentDevice, spare, broken;

  await s.proof('DV.1', 'a device on loan names its family and member, in the list, by itself and in its history; no names without Beneficiaries.View', async () => {
    lentDevice = (await items(loans.late)).find((i) => i.isOpen).unitId;
    const family = sql1(`select "NameAr" from ben."Families" where "Id"='${f1}'`);
    const person = sql1(`select "FullNameAr" from ben."Beneficiaries" where "Id"='${member}'`);
    for (const role of ['InventoryManager', 'Storekeeper', 'Auditor']) {
      const token = await userToken(admin, await roleOnlyUser(admin, role, `lend-${role.toLowerCase()}`));
      const row = (await api('GET', `/api/inventory/lendable-units?productId=${bed}&status=OnLoan`, token)).find((u) => u.id === lentDevice);
      eq(`${row.holder.familyNameAr}/${row.holder.memberNameAr}`, `${family}/${person}`, `${role}: the list`);
      const { unit: one } = await device(lentDevice, token);
      eq(`${one.holder.familyNameAr}/${one.holder.memberNameAr}`, `${family}/${person}`, `${role}: the device`);
      const events = await api('GET', `/api/inventory/lendable-units/${lentDevice}/history`, token);
      eq(events.find((e) => e.eventType === 'HandedOver').familyNameAr, family, `${role}: the history`);
      eq(events.find((e) => e.eventType === 'HandedOver').eventTypeAr, 'تسليم للأسرة', `${role}: the receiver is the family`);
    }
    const out = await api('GET', `/api/inventory/lendable-units?warehouseId=${desk}&status=OnLoan`, admin);
    ok(out.some((u) => u.id === lentDevice), 'the warehouse that lent it still lists it');
    eq(out.length, (await api('GET', `/api/inventory/lendings/dashboard?warehouseId=${desk}`, admin)).onLoan, 'as many as the dashboard counts');
    const token = await only();
    const { unit: bare } = await device(lentDevice, token);
    eq([bare.holder.familyNumber, bare.holder.familyNameAr, bare.holder.memberNameAr].map((x) => x ?? '').join('|'), '||', 'Lending.View alone: no names on the device');
    const events = await api('GET', `/api/inventory/lendable-units/${lentDevice}/history`, token);
    ok(events.every((e) => (e.familyNameAr ?? null) === null), 'Lending.View alone: no names in the history');
  });

  await s.proof('DV.2', 'a request row says its devices, the first of them by number, and the details; the search finds it by number and by device', async () => {
    const free = await api('GET', `/api/inventory/lendable-units?productId=${bed}&warehouseId=${desk}&status=Available`, admin);
    ok(free.length >= 2, `two devices in the warehouse (${free.length})`);
    [spare, broken] = free;
    const id = await retireThese([spare.id]);
    for (const role of ['InventoryManager', 'Storekeeper']) {
      const token = await userToken(admin, await roleOnlyUser(admin, role, `lend-${role.toLowerCase()}`));
      const [row] = await api('GET', `${RETIRE}?warehouseId=${desk}&status=Pending`, token);
      eq(row.id, id, `${role}: the request`);
      eq(JSON.stringify(row.items), JSON.stringify([{ nameAr: `KPROOF سرير ${t}`, quantity: 1 }]), `${role}: its devices`);
      eq(row.details, 'KPROOF انكسر الإطار', `${role}: the details`);
      eq(row.statusAr, 'بانتظار التكهين', `${role}: the state`);
    }
    const found = async (q) => (await api('GET', `${RETIRE}?warehouseId=${desk}&search=${encodeURIComponent(q)}`, admin)).map((r) => r.id).join();
    const { request } = await api('GET', `${RETIRE}/${id}`, admin);
    eq(await found(request.number), id, 'by the number of the request');
    eq(await found(spare.unitNumber), id, 'by the number of the device');
    eq(await found(`سرير ${t}`), id, 'by the name of the item');
    eq(await found('لا يوجد شيء بهذا الاسم'), '', 'nothing else');
    await expectError('GET', `${RETIRE}?search=${'x'.repeat(101)}`, admin, undefined, 400);
  });

  await s.proof('DV.3', 'a device that waits names its request; the request says each device now, and lets it back when it is cancelled', async () => {
    const [{ id, number }] = await api('GET', `${RETIRE}?warehouseId=${desk}&status=Pending`, admin);
    const waiting = await device(spare.id);
    eq(`${waiting.unit.status} ${waiting.retirementRequestId} ${waiting.retirementNumber}`, `PendingRetirement ${id} ${number}`, 'the device names the request');
    const [line] = (await api('GET', `${RETIRE}/${id}`, admin)).lines;
    eq(`${line.unitStatusAr} ${line.conditionAr}`, 'بانتظار التكهين جيد', 'the device, as it is now');
    const form = new FormData();
    form.append('file', new Blob([PNG]), 'صورة.png');
    const up = await fetch(`${API_URL}${RETIRE}/${id}/attachments?kind=Photo`, { method: 'POST', headers: { Authorization: `Bearer ${admin}` }, body: form });
    eq(up.status, 200, 'a photo goes up');
    const minutes = new FormData();
    minutes.append('file', new Blob([PNG]), 'محضر.png');
    const paper = await fetch(`${API_URL}${RETIRE}/${id}/attachments?kind=Other`, { method: 'POST', headers: { Authorization: `Bearer ${admin}` }, body: minutes });
    eq(paper.status, 200, 'the minutes go up');
    const { attachments } = await api('GET', `${RETIRE}/${id}`, admin);
    eq(attachments.map((a) => `${a.kind} ${a.originalName}`).join(), 'Photo صورة.png,Other محضر.png', 'the request lists its files');
    await api('PUT', `${RETIRE}/${id}/cancel`, admin, undefined, [204]);
    const back = await device(spare.id);
    eq(`${back.unit.status} ${back.retirementRequestId ?? '-'} ${back.canBeFound}`, 'Available - false', 'back as it was, and names no request');
  });

  await s.proof('DV.4', 'a lost device: its request names the loan it came from; only once retired can it be found, and only once', async () => {
    const [line] = (await items(loans.later)).filter((i) => i.isOpen);
    const r = await api('POST', `/api/inventory/lendings/${loans.later}/returns`, admin, {
      returnedOn: today(), returnedByName: 'KPROOF', warehouseId: desk, notes: null, lines: [{ lendingItemId: line.id, conditionIn: 'Damaged', outcome: 'Lost', note: 'KPROOF فُقد' }],
    });
    const lostRequest = r.retirementRequestId;
    const one = await api('GET', `${RETIRE}/${lostRequest}`, admin);
    eq(`${one.sourceLendingId} ${one.sourceLendingNumber}`, `${loans.later} ${sql1(`select "Number" from inv."Lendings" where "Id"='${loans.later}'`)}`, 'the loan it came from');
    eq((await device(line.unitId)).canBeFound, false, 'not before it is retired');
    await api('PUT', `${RETIRE}/${lostRequest}/approve`, imToken, { note: null, disposalMethod: null }, [204]);
    eq((await api('GET', `${RETIRE}/${lostRequest}`, admin)).request.statusAr, 'تم التكهين', 'the state');
    eq((await device(line.unitId)).canBeFound, true, 'retired as lost: it can be found');
    await api('POST', `/api/inventory/lendable-units/${line.unitId}/found`, admin, { warehouseId: desk, condition: 'Good', note: 'KPROOF' }, [204]);
    eq((await device(line.unitId)).canBeFound, false, 'found once');
    const gone = await retireThese([broken.id]);
    await api('PUT', `${RETIRE}/${gone}/approve`, imToken, { note: null, disposalMethod: null }, [204]);
    eq((await device(broken.id)).canBeFound, false, 'a device retired for another reason stays retired');
    eq((await api('GET', '/api/inventory/lending/reconcile', admin)).length, 0, 'reconcile');
  });

  await s.proof('DV.5', 'the register form refuses in the words of a device', async () => {
    const res = await fetch(`${API_URL}/api/inventory/lendable-units/register`, {
      method: 'POST', headers: { Authorization: `Bearer ${admin}`, 'Content-Type': 'application/json' },
      body: JSON.stringify({ productId: bed, warehouseId: desk, count: 501, condition: 'Good', serialNumbers: null, notes: null, acquiredOn: null, unitValue: null }),
    });
    const body = await res.text();
    eq(res.status, 400, 'refused');
    ok(body.includes('عدد الأجهزة من 1 إلى 500.') && !body.includes('وحدات'), body.slice(0, 300));
  });

  // ---- association_docs#244: the three steps of a loan, as the storekeeper who does them (no API change: what the windows rely on) ----
  let keeper, walker, shop, lent3;
  const PLEDGE_SETTING = '/api/inventory/settings/Lending.PledgeRequired';
  const onShelf = () => sql1(`select coalesce((select "ActualQty"::numeric(18,0)::text from inv."StockBalances" where "ItemId"='${walker}' and "WarehouseId"='${shop}'), '0')`);
  const loan = (id) => api('GET', `/api/inventory/lendings/${id}`, keeper);
  const takeBack = (id, lines) => ({
    returnedOn: today(), returnedByName: 'KPROOF', warehouseId: shop, notes: null, lines: lines.map(([lendingItemId, conditionIn, outcome]) => ({ lendingItemId, conditionIn, outcome, note: null })),
  });

  await s.proof('LS.1', 'the setting asks for the pledge: handing over is refused without it and moves nothing; with it the devices leave', async () => {
    keeper = await userToken(admin, await roleOnlyUser(admin, 'Storekeeper', 'lend-storekeeper'));
    shop = await wh('KP4-S', 'KPROOF مخزن خطوات الإعارة');
    walker = await plainItem(admin, `KPROOF مشاية ${t}`, g, piece, `KP4-WALK-${t}`);
    await api('PUT', `/api/inventory/items/${walker}/lendable`, admin, { isLendable: true, defaultLoanDays: 45 });
    const { ids } = await api('POST', '/api/inventory/lendable-units/register', admin, {
      productId: walker, warehouseId: shop, count: 3, condition: 'Good', serialNumbers: null, notes: null, acquiredOn: null, unitValue: 200,
    });
    const before = (await api('GET', '/api/inventory/settings', admin)).find((x) => x.key === 'Lending.PledgeRequired').value;
    await api('PUT', PLEDGE_SETTING, admin, { value: 'true' });
    try {
      const asks = await api('GET', `/api/inventory/lendings/period-default?productIds=${walker}`, keeper);
      eq(`${asks.days} ${asks.pledgeRequired}`, '45 true', 'the window is told the period of the item and that the pledge is needed');
      lent3 = (await api('POST', '/api/inventory/lendings', keeper, {
        familyId: f2, beneficiaryId: null, warehouseId: shop, purpose: 'KPROOF', periodType: 'Fixed', lentOn: today(), expectedReturnDate: plus(45), receiverName: 'KPROOF',
        receiverNationalId: null, receiverPhone: null, isHistorical: false, notes: null, unitIds: ids,
      })).id;
      await expectError('PUT', `/api/inventory/lendings/${lent3}/handover`, keeper, { lentOn: today() }, 400, 'Lending.PledgeRequired');
      eq(`${(await loan(lent3)).lending.status} ${onShelf()}`, 'Draft 3', 'still a draft, all on the shelf');
      await pledge(lent3, keeper);
      await api('PUT', `/api/inventory/lendings/${lent3}/handover`, keeper, { lentOn: today() });
      eq(`${(await loan(lent3)).lending.status} ${onShelf()}`, 'Active 0', 'with the family');
    } finally {
      await api('PUT', PLEDGE_SETTING, admin, { value: before });
    }
  });

  await s.proof('LS.2', 'extend: 30 days after the old date with the reason the window fills; no reason, or a date that is not later, is refused', async () => {
    const url = `/api/inventory/lendings/${lent3}/period`;
    await expectError('PUT', url, keeper, { changeType: 'Extend', newDate: plus(75), reason: '' }, 400);
    await expectError('PUT', url, keeper, { changeType: 'Extend', newDate: plus(45), reason: 'تمديد الإعارة' }, 409, 'Lending.InvalidPeriodChange');
    await api('PUT', url, keeper, { changeType: 'Extend', newDate: plus(75), reason: 'تمديد الإعارة' });
    const { lending: l, periodChanges } = await loan(lent3);
    eq(`${l.expectedReturnDate} ${periodChanges.length} ${periodChanges[0].reason}`, `${plus(75)} 1 تمديد الإعارة`, 'the new date and its history');
  });

  await s.proof('LS.3', 'some devices back, the rest stay out; «للتكهين» and «مفقود» open one retirement request by themselves', async () => {
    const [a, b, c] = (await loan(lent3)).items;
    const url = `/api/inventory/lendings/${lent3}/returns`;
    const first = await api('POST', url, keeper, takeBack(lent3, [[a.id, 'Fair', 'ToStock']]));
    eq(`${first.lendingStatus} ${first.retirementRequestId ?? null}`, 'PartiallyReturned null', 'one back, no request');
    const part = await loan(lent3);
    eq(`${part.lending.openUnitCount} ${part.items.find((i) => i.id === a.id).conditionIn} ${onShelf()}`, '2 Fair 1', 'two stay out, one on the shelf in its new condition');
    await expectError('POST', url, keeper, takeBack(lent3, [[a.id, 'Good', 'ToStock']]), 409, 'LendingReturn.LineNotOpen');
    const last = await api('POST', url, keeper, takeBack(lent3, [[b.id, 'Damaged', 'ToRetirement'], [c.id, 'Good', 'Lost']]));
    ok(last.retirementRequestId && last.retirementNumber, 'the answer names the request');
    const rq = await api('GET', `/api/inventory/retirement-requests/${last.retirementRequestId}`, keeper);
    log(`  ${last.number} -> ${last.retirementNumber} ${rq.request.status}, ${rq.lines.length} lines`);
    eq(`${last.lendingStatus} ${rq.request.status} ${rq.lines.length} ${rq.request.sourceReturnId === last.id}`, 'Returned Pending 2 true', 'the loan is over, one request holds both');
    // The lost one is in no warehouse; the one to retire stands on the shelf until it is decided.
    eq(onShelf(), '2', 'the shelf');
    eq((await api('GET', '/api/inventory/lending/reconcile', admin)).filter((r) => r.itemId === walker).length, 0, 'the balance is its devices');
  });

  await s.proof('LS.4', '«قرض قائم» by the storekeeper moves no stock, and takes its signed pledge after it is written', async () => {
    const rows = () => sql1(`select count(*) from inv."StockLedgerEntries" where "ItemId"='${walker}'`);
    const before = `${rows()} ${onShelf()}`;
    const made = await api('POST', '/api/inventory/lendings/opening', keeper, {
      familyId: f3, beneficiaryId: null, warehouseId: shop, productId: walker, supplierId: null, count: 2, serialNumbers: [`WALK-${t}-1`, `WALK-${t}-2`], condition: 'Good', unitValue: null,
      purpose: 'KPROOF', periodType: 'Open', lentOn: plus(-90), expectedReturnDate: null, receiverName: 'KPROOF', receiverNationalId: '29001011234567', receiverPhone: null, notes: 'KPROOF',
    });
    eq(`${rows()} ${onShelf()}`, before, 'no movement and no balance changed');
    await pledge(made.id, keeper);
    const d = await loan(made.id);
    eq(`${d.lending.status} ${d.lending.isOpening} ${d.items.length} ${!!d.pledgeAttachmentId}`, 'Active true 2 true', 'with the family, with its paper');
  });

  return s.results;
}
