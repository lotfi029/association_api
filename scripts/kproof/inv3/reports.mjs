// INV3 P5 proofs - reports, dashboard, export gate, settings bounds, the submit events, the low-stock job and the goods
// contribution reader. One self-contained scenario: OB yesterday (100 @ 20), then today PR Donation 50 @ 22, SI to a family
// 30, a return of 5 against that SI, and a PR return of 10 against the donation.
import { api, request, sql1, eq, ok, suite, log, freshNationalId, roleUser, userToken, waitFor } from '../proofs/lib.mjs';
import { employeeRefs, grantPermission } from '../proofs/finlib.mjs';
import { expectError, families, group, plainItem, tag, unit } from './inv3lib.mjs';

const API_URL = process.env.AMS_API_URL ?? 'http://localhost:5280';
const R = { ob: 'opening-balances', pr: 'purchase-receipts', si: 'stock-issues' };
const doc = (k, id = '') => `/api/inventory/${R[k]}${id ? `/${id}` : ''}`;
const line = (itemId, qty, extra = {}) => ({
  itemId, uomId: null, qty, rate: null, countedQty: null, returnAgainstLineId: null, purchaseOrderLineId: null,
  serialNumbers: null, autoNumber: false, unitIds: null, notes: null, ...extra,
});
const day = (n) => sql1(`select ((now() at time zone 'Africa/Cairo')::date + ${n})::text`);
const header = (h) => ({
  postingDate: day(0), sourceWarehouseId: null, targetWarehouseId: null, receiptKind: null, supplierId: null, issueTo: null,
  familyId: null, beneficiaryId: null, purchaseOrderId: null, reason: null, referenceNumber: null, notes: 'KPROOF INV3 P5', ...h,
});

export default async function reports(admin) {
  const s = suite('inv3-reports');
  const t = tag();
  const piece = await unit(admin, 'قطعة', 'pc', false);
  const g = await group(admin, `KPROOF مجموعة تقارير ${t}`);
  const main = (await api('POST', '/api/inventory/warehouses', admin, { code: `KP5-M-${t}`, nameAr: `KPROOF مخزن تقارير ${t}`, warehouseType: 'Main', categoryId: '0193a000-0000-7000-8000-00000000c001', address: null, notes: 'KPROOF INV3' })).id;
  const donor = (await api('POST', '/api/suppliers', admin, { nameAr: `KPROOF متبرع تقارير ${t}`, supplierType: 'DonorIndividual', phone: null, email: null, address: null, contactPerson: null, taxNumber: null, notes: null })).id;
  const family = (await families(admin, 8))[7];
  const item = await plainItem(admin, `KPROOF أرز تقارير ${t}`, g, piece, `KP5-RICE-${t}`);
  // the family is a shared fixture: today's report may already hold an earlier run's issues - measure the change.
  const famQty = async () => (await api('GET', `/api/inventory/reports/issues-by-family?familyId=${family}&from=${day(0)}&to=${day(0)}`, admin)).find((r) => r.familyId === family)?.qty ?? 0;
  const famBefore = await famQty();
  const submit = async (k, h, lines) => {
    const c = await api('POST', doc(k), admin, { header: header(h), lines });
    await api('POST', `${doc(k, c.id)}/submit`, admin, {});
    return c;
  };
  const ob = await submit('ob', { targetWarehouseId: main, postingDate: day(-1) }, [line(item, 100, { rate: 20 })]);
  const pr = await submit('pr', { targetWarehouseId: main, receiptKind: 'Donation', supplierId: donor }, [line(item, 50, { rate: 22 })]);
  const si = await submit('si', { sourceWarehouseId: main, issueTo: 'Family', familyId: family }, [line(item, 30)]);
  const siRet = await api('POST', `${doc('si', si.id)}/return`, admin, {});
  const sid = await api('GET', doc('si', siRet.id), admin);
  await api('PUT', `${doc('si', siRet.id)}/lines`, admin, { lines: [line(item, 5, { returnAgainstLineId: sid.lines[0].returnAgainstLineId })] });
  await api('POST', `${doc('si', siRet.id)}/submit`, admin, {});
  const prRet = await api('POST', `${doc('pr', pr.id)}/return`, admin, {});
  const prd = await api('GET', doc('pr', prRet.id), admin);
  await api('PUT', `${doc('pr', prRet.id)}/lines`, admin, { lines: [line(item, 10, { returnAgainstLineId: prd.lines[0].returnAgainstLineId })] });
  await api('POST', `${doc('pr', prRet.id)}/submit`, admin, {});
  const balance = sql1(`select "ActualQty"::numeric(18,3) || ' / ' || "StockValue" from inv."StockBalances" where "ItemId"='${item}' and "WarehouseId"='${main}'`);
  log(`  scenario: ${ob.number} (yesterday) ${pr.number} ${si.number} ${siRet.number} ${prRet.number}; psql balance ${balance}`);

  await s.proof('P5.1', 'stock-ledger: from today has the opening row (yesterday\'s OB) and today\'s rows; the last QtyAfter = the balance', async () => {
    const r = await api('GET', `/api/inventory/reports/stock-ledger?itemId=${item}&from=${day(0)}`, admin);
    log(`  opening ${r.openingQty} / ${r.openingValue}; rows ${r.totalCount}: ${r.rows.map((x) => `${x.voucherTypeAr} ${x.voucherNo} ${x.qty} → ${x.qtyAfter}/${x.valueAfter}`).join(' | ')}`);
    eq(`${r.openingQty}/${r.openingValue}`, '100/2000', 'opening = the OB');
    eq(r.totalCount, 4, 'today\'s four rows');
    eq(`${r.rows.at(-1).qtyAfter} / ${r.rows.at(-1).valueAfter}`, balance.replace(/\.000 /, ' ').replace(/^(\d+) /, '$1 '), 'last row = balance');
  });

  await s.proof('P5.2', 'stock-balance: asOf yesterday sums the ledger (100 / 2000); today reads the balances; groupBy group / warehouse', async () => {
    const y = await api('GET', `/api/inventory/reports/stock-balance?warehouseId=${main}&asOf=${day(-1)}`, admin);
    const n = await api('GET', `/api/inventory/reports/stock-balance?warehouseId=${main}`, admin);
    const gg = await api('GET', `/api/inventory/reports/stock-balance?groupId=${g}&groupBy=group`, admin);
    const gw = await api('GET', `/api/inventory/reports/stock-balance?warehouseId=${main}&groupBy=warehouse`, admin);
    log(`  asOf ${y.asOf}: ${JSON.stringify(y.rows.map((r) => [r.code, r.qty, r.value]))}; today: ${JSON.stringify(n.rows.map((r) => [r.code, r.qty, r.value, r.rate]))}`);
    log(`  by group: ${JSON.stringify(gg.rows.map((r) => [r.nameAr, r.qty, r.value]))}; by warehouse: ${JSON.stringify(gw.rows.map((r) => [r.nameAr, r.qty, r.value]))}`);
    eq(`${y.rows[0].qty}/${y.rows[0].value}`, '100/2000', 'as of yesterday');
    eq(`${n.rows[0].qty} / ${n.rows[0].value}`, balance.replace('.000', ''), 'today = StockBalances');
    eq(`${gg.rows[0].qty}/${gg.rows[0].value}`, `${n.rows[0].qty}/${n.rows[0].value}`, 'group total');
    eq(`${gw.rows[0].qty}/${gw.rows[0].value}`, `${n.rows[0].qty}/${n.rows[0].value}`, 'warehouse total');
  });

  await s.proof('P5.3', 'reorder level 200: belowMinimum and low-stock list it; the dashboard counts it; the low-stock job stamps it once', async () => {
    await api('PUT', `/api/inventory/items/${item}/reorder-levels`, admin, { warehouseId: main, minQty: 200 });
    const below = await api('GET', `/api/inventory/reports/stock-balance?warehouseId=${main}&belowMinimum=true`, admin);
    const low = await api('GET', `/api/inventory/reports/low-stock?warehouseId=${main}`, admin);
    log(`  belowMinimum rows ${below.rows.length} (min ${below.rows[0]?.minQty}); low-stock ${JSON.stringify(low.map((r) => [r.itemCode, r.qty, r.minQty, r.shortfall]))}`);
    eq(low.length, 1, 'one low-stock row');
    eq(low[0].shortfall, 200 - low[0].qty, 'shortfall');
    const dash = await api('GET', `/api/inventory/dashboard?warehouseId=${main}`, admin);
    log(`  dashboard: ${JSON.stringify(dash)}`);
    eq(dash.belowMinimum, 1, 'dashboard below minimum');
    // the job ticks every minute and runs when the live interval has passed - 0 makes the next tick run.
    await api('PUT', '/api/inventory/settings/Inventory.LowStockCheckIntervalMinutes', admin, { value: '0' }, [200, 204]);
    let stamp;
    try {
      stamp = await waitFor(() => sql1(`select "LowStockNotifiedAt" is not null from inv."ItemReorderLevels" where "ItemId"='${item}' and "WarehouseId"='${main}'`) === 't', 'the low-stock job', 150000);
      await new Promise((r) => setTimeout(r, 65000)); // one more tick: the stamp stops a second event
    } finally {
      await api('PUT', '/api/inventory/settings/Inventory.LowStockCheckIntervalMinutes', admin, { value: '60' }, [200, 204]);
    }
    const events = sql1(`select count(*) from shared.outbox_messages where type like 'Inventory.Contracts.Events.StockBelowMinimum%' and content->>'productId' = '${item}'`);
    log(`  job stamped: ${stamp}; StockBelowMinimum outbox rows for the item: ${events}`);
    eq(events, '1', 'one event per crossing');
  });

  await s.proof('P5.4', 'issues-by-family net of the return (30 − 5); receipts-by-supplier net of the PR return (50 − 10), kind Donation', async () => {
    const iss = await api('GET', `/api/inventory/reports/issues-by-family?familyId=${family}&from=${day(0)}&to=${day(0)}`, admin);
    const rec = await api('GET', `/api/inventory/reports/receipts-by-supplier?supplierId=${donor}&kind=Donation`, admin);
    log(`  issues: ${JSON.stringify(iss.map((r) => [r.familyNumber, r.documents, r.qty, r.value]))}; receipts: ${JSON.stringify(rec.map((r) => [r.supplierNameAr, r.kindAr, r.documents, r.qty, r.value]))}`);
    eq((iss.find((r) => r.familyId === family)?.qty ?? 0) - famBefore, 25, 'net issued 25 (this run)');
    eq(rec[0].qty, 40, 'net received 40');
    eq(rec[0].value, 880, '40 × 22 (the return goes out at its original rate)');
    const purchase = await api('GET', `/api/inventory/reports/receipts-by-supplier?supplierId=${donor}&kind=Purchase`, admin);
    eq(purchase.length, 0, 'no purchase rows for a donor');
  });

  await s.proof('P5.5', 'CSV export: admin gets text/csv with Arabic headers; a Reports.View-only user gets 403 Report.ExportNotPermitted; bad format 400', async () => {
    const res = await fetch(`${API_URL}/api/inventory/reports/stock-ledger?itemId=${item}&format=csv`, { headers: { Authorization: `Bearer ${admin}` } });
    const text = await res.text();
    log(`  ${res.status} ${res.headers.get('content-type')}; first line «${text.split('\n')[0]}»; ${text.split('\n').length} lines`);
    ok(res.status === 200 && (res.headers.get('content-type') ?? '').includes('text/csv'), 'csv');
    ok(text.includes('نوع الحركة'), 'Arabic header');
    const sk = roleUser('Storekeeper');
    await grantPermission(admin, sk, 'Inventory.Reports.View');
    const skToken = await userToken(admin, sk);
    await expectError('GET', `/api/inventory/reports/low-stock?format=csv`, skToken, undefined, 403, 'Report.ExportNotPermitted');
    await expectError('GET', `/api/inventory/reports/low-stock?format=xml`, admin, undefined, 400, 'Report.FormatInvalid');
    // association_docs#250: one word for the level, in both files.
    const titles = async (report) => (await (await fetch(`${API_URL}/api/inventory/reports/${report}?warehouseId=${main}&format=csv`, { headers: { Authorization: `Bearer ${admin}` } })).text()).split('\n')[0];
    for (const report of ['low-stock', 'stock-balance']) {
      const line = await titles(report);
      ok(line.includes('حد الطلب') && !line.includes('الحد الأدنى'), `${report}: «حد الطلب» in «${line}»`);
    }
  });

  await s.proof('P5.6', 'events: StockDocumentSubmitted per submit, GoodsDonationReceived for the donation (value 1100) - in the submit\'s own save', async () => {
    const rows = sql1(`select string_agg(split_part(split_part(type, ',', 1), '.', 4) || ':' || coalesce(content->>'documentNumber', ''), ' | ' order by occurred_utc)
      from shared.outbox_messages where content->>'documentId' in ('${ob.id}','${pr.id}','${si.id}','${siRet.id}','${prRet.id}')`);
    log(`  outbox: ${rows}`);
    eq(rows.split(' | ').filter((x) => x.startsWith('StockDocumentSubmitted')).length, 5, 'five StockDocumentSubmitted');
    const don = sql1(`select content->>'value' from shared.outbox_messages where type like 'Inventory.Contracts.Events.GoodsDonationReceived%' and content->>'documentId' = '${pr.id}'`);
    eq(don, '1100.00', 'GoodsDonationReceived value');
  });

  // P5.7 (IGoodsContributionReader) was proved once through a temporary route, removed before commit (B3/N2 precedent) -
  // the reader has no consumer yet. Quoted in PROGRESS ## INV3-P5.

  await s.proof('P5.8', 'settings: ExpiryWarningDays and the approval limit of a count are gone (not listed, update 404); an interval is bounded', async () => {
    const list = JSON.stringify(await api('GET', '/api/inventory/settings', admin));
    for (const gone of ['Inventory.ExpiryWarningDays', 'Inventory.AdjustmentApprovalThreshold']) {
      ok(!list.includes(gone), `${gone} is not listed`);
      await expectError('PUT', `/api/inventory/settings/${gone}`, admin, { value: '10' }, 404, 'Setting.NotFound');
    }
    await expectError('PUT', '/api/inventory/settings/Inventory.LowStockCheckIntervalMinutes', admin, { value: '20000' }, 400, 'Setting.InvalidValue');
  });

  await sorting(s, admin, { g, piece, day, submit });
  return s.results;
}

// ---------------------------------------------------------------- issue 119: the seven paged reports sort by a column title (kv2/krp.mjs uses the exported helpers for the kitchen's ten)

/** The API's one rule for sorted text (BuildingBlocks SortText), said again here so the proof does not lean on it: no
 * tashkeel or tatweel, one alef, ؤ and ئ as ء, ى as ي, ة as ت, no case, single spaces, a number by its value; then ordinal. */
const textKey = (v) => String(v).replace(/[\u0640\u064B-\u065F\u0670]/g, '').replace(/[أإآٱ]/g, 'ا').replace(/[ؤئ]/g, 'ء').replace(/ى/g, 'ي').replace(/ة/g, 'ت')
  .toLowerCase().replace(/[٠-٩]/g, (d) => String(d.charCodeAt(0) - 0x660)).replace(/\d+/g, (d) => d.replace(/^0+(?=\d)/, '').padStart(20, '0'))
  .trim().replace(/\s+/g, ' ');
export const missing = (v) => v === null || v === undefined || v === '' || v === '—';
const compare = (a, b) => (typeof a === 'number' ? a - b : textKey(a) < textKey(b) ? -1 : textKey(a) > textKey(b) ? 1 : 0);
/** The order a sort must give: a missing value last either way, equal rows as the default order has them. */
export const sorted = (rows, valueOf, descending) => rows.map((row) => ({ row, v: valueOf(row) })).sort((a, b) =>
  (missing(a.v) || missing(b.v) ? Number(missing(a.v)) - Number(missing(b.v)) : (descending ? -1 : 1) * compare(a.v, b.v))).map((x) => x.row);
/** An instant as text that orders by time, whatever number of decimals it was written with. */
export const instant = (iso) => { const [at, part = ''] = iso.replace('Z', '').split('.'); return `${at}.${part.padEnd(7, '0')}`; };
export const parseCsv = (text) => text.replace(/^\uFEFF/, '').split('\n').map((l) =>
  [...`,${l}`.matchAll(/,(?:"((?:[^"]|"")*)"|([^,]*))/g)].map((m) => (m[1] === undefined ? m[2] : m[1].replaceAll('""', '"'))));

async function sorting(s, admin, { g, piece, day, submit }) {
  const t = tag();
  const none = { phone: null, email: null, address: null, contactPerson: null, taxNumber: null, notes: null };
  const rowsOf = (data) => (Array.isArray(data) ? data : data.rows);
  const url = (path, query) => `${path}${path.includes('?') ? '&' : '?'}${query}`;
  /** Every row, read page by page. */
  const readAll = async (path, sort, size, token = admin) => {
    const rows = [];
    for (let page = 0; ; page++) {
      const part = rowsOf(await api('GET', url(path, `page=${page}&pageSize=${size}${sort ? `&sort=${sort}` : ''}`), token));
      rows.push(...part);
      if (part.length < size) return rows;
    }
  };
  const csv = async (path, sort) => {
    const res = await fetch(`${API_URL}${url(path, `format=csv${sort ? `&sort=${sort}` : ''}`)}`, { headers: { Authorization: `Bearer ${admin}` } });
    ok(res.status === 200, `csv ${path} ${sort} -> ${res.status}`);
    return parseCsv(await res.text()).slice(1);
  };
  const same = (actual, expected, what) => {
    const at = actual.findIndex((x, i) => x !== expected[i]);
    if (actual.length !== expected.length || at >= 0) ok(false, `${what}: ${actual.length} rows for ${expected.length}, first difference at ${at}: got ${actual[at]}, expected ${expected[at]}`);
  };

  const wh = {}, items = [];
  let lentAt, warehouseName, familyName;

  await s.proof('P5.9', 'sort data: items, warehouses, issues, receipts, lendings and retirement requests whose values differ, tie and are missing', async () => {
    const kilo = await unit(admin, 'كيلو', 'kg', true);
    for (const [k, name] of [['A', 'مخزن ترتيب 10'], ['B', 'مخزن ترتيب 9'], ['L', 'أجهزة ترتيب']]) {
      wh[k] = (await api('POST', '/api/inventory/warehouses', admin, { code: `KP5S-${k}-${t}`, nameAr: `KPROOF ${name} ${t}`, warehouseType: 'Main', categoryId: '0193a000-0000-7000-8000-00000000c001', address: null, notes: 'KPROOF INV3' })).id;
    }
    // the codes run against the names, so the default order (code) is never the order of a name
    for (const [i, [name, uom]] of [['صنف 10', piece], ['صنف 2', kilo], ['إبرة', piece], ['أرز', kilo], ['اسمنت', piece]].entries()) {
      items.push(await plainItem(admin, `KPROOF ${t} ${name}`, g, uom, `KP5S-${i}-${t}`));
    }
    await submit('ob', { targetWarehouseId: wh.A, postingDate: day(-1) }, [line(items[0], 100, { rate: 20 }), line(items[1], 60, { rate: 5 }), line(items[2], 80, { rate: 12.5 }), line(items[3], 40, { rate: 7 }), line(items[4], 8, { rate: 5 })]);
    await submit('ob', { targetWarehouseId: wh.B, postingDate: day(-1) }, [line(items[0], 30, { rate: 20 }), line(items[1], 30, { rate: 5 })]);
    for (const [w, i, minQty] of [['A', 0, 500], ['A', 1, 300], ['A', 2, 1], ['A', 4, 10], ['B', 0, 100]]) {
      await api('PUT', `/api/inventory/items/${items[i]}/reorder-levels`, admin, { warehouseId: wh[w], minQty });
    }
    const fams = await families(admin, 8);
    // the last one takes all of item 4: the balance report lists an item with nothing in stock (so no rate) only when it has moved
    // and is below its minimum here. Its 8 × 5 is also what family 2 gets, so two families tie on quantity and value.
    for (const [f, i, q] of [[1, 0, 3], [2, 1, 8], [3, 2, 1], [1, 3, 2], [4, 4, 8]]) await submit('si', { sourceWarehouseId: wh.A, issueTo: 'Family', familyId: fams[f] }, [line(items[i], q)]);

    const supplierOf = async (nameAr, supplierType) => (await api('POST', '/api/suppliers', admin, { ...none, nameAr: `KPROOF ${nameAr} ${t}`, supplierType })).id;
    const receive = (receiptKind, supplierId, i, q, rate) => submit('pr', { targetWarehouseId: wh.A, receiptKind, supplierId }, [line(items[i], q, { rate })]);
    const twice = await supplierOf('إحسان', 'DonorIndividual');
    for (const q of [5, 6]) await receive('Donation', twice, 0, q, 30);
    await receive('Purchase', await supplierOf('احمد', 'Vendor'), 1, 9, 4);
    // one supplier, two kinds, one value: only the kind tells the two rows apart
    const both = await supplierOf('أمل', 'DonorIndividual');
    await receive('Donation', both, 2, 10, 4);
    await api('PUT', `/api/suppliers/${both}`, admin, { ...none, nameAr: `KPROOF أمل ${t}`, supplierType: 'Vendor' }, [200, 204]);
    await receive('Purchase', both, 2, 10, 4);

    const chair = await plainItem(admin, `KPROOF كرسي ترتيب ${t}`, g, piece, `KP5S-W-${t}`);
    await api('PUT', `/api/inventory/items/${chair}/lendable`, admin, { isLendable: true, defaultLoanDays: 30 });
    const person = { beneficiaryId: null, warehouseId: wh.L, purpose: 'KPROOF', receiverName: 'KPROOF', receiverNationalId: null, receiverPhone: null, notes: null };
    const opening = async (f, count, periodType, lent, expected) => (await api('POST', '/api/inventory/lendings/opening', admin, {
      ...person, familyId: fams[f], productId: chair, supplierId: null, count, serialNumbers: null, condition: 'Good', unitValue: 100, periodType, lentOn: day(lent), expectedReturnDate: expected === null ? null : day(expected),
    })).id;
    const draft = async (f) => (await api('POST', '/api/inventory/lendings', admin, { ...person, familyId: fams[f], periodType: 'Fixed', lentOn: null, expectedReturnDate: day(30), isHistorical: false, unitIds: null })).id;
    const giveBack = async (id, n) => {
      const open = (await api('GET', `/api/inventory/lendings/${id}`, admin)).items.slice(0, n);
      await api('POST', `/api/inventory/lendings/${id}/returns`, admin, { returnedOn: day(0), returnedByName: 'KPROOF', warehouseId: wh.L, notes: null, lines: open.map((i) => ({ lendingItemId: i.id, conditionIn: 'Good', outcome: 'ToStock', note: null })) });
    };
    await opening(3, 2, 'Fixed', -40, -10); // overdue
    await opening(1, 1, 'Fixed', -20, 10);
    await giveBack(await opening(2, 3, 'Open', -30, null), 1); // part returned
    await giveBack(await opening(4, 1, 'Open', -5, null), 1); // returned
    await opening(1, 2, 'Open', -7, null);
    await draft(5);
    await api('PUT', `/api/inventory/lendings/${await draft(2)}/cancel`, admin, { reason: 'KPROOF' });
    lentAt = `/api/inventory/lendings?warehouseId=${wh.L}`;

    const retire = async (w, reason, disposalMethod, lines) => (await api('POST', '/api/inventory/retirement-requests', admin, {
      warehouseId: wh[w], reason, details: 'KPROOF', disposalMethod, unitIds: null, lines: lines.map(([i, quantity]) => ({ productId: items[i], quantity })),
    })).id;
    await retire('A', 'Damaged', 'Scrap', [[0, 1]]);
    await retire('B', 'Obsolete', null, [[0, 2], [1, 1]]);
    await api('PUT', `/api/inventory/retirement-requests/${await retire('A', 'Other', 'Sell', [[1, 3]])}/cancel`, admin, undefined);
    const approver = await userToken(admin, roleUser('InventoryManager'));
    await api('PUT', `/api/inventory/retirement-requests/${await retire('B', 'Expired', 'Scrap', [[1, 1]])}/approve`, approver, { note: 'KPROOF', disposalMethod: null });
    await retire('A', 'Unusable', null, [[2, 1]]);

    warehouseName = JSON.parse(sql1('select json_object_agg("Id", "NameAr") from inv."Warehouses"'));
    familyName = JSON.parse(sql1('select json_object_agg("Id", "NameAr") from ben."Families"'));
  });

  const today = `from=${day(0)}&to=${day(0)}`;
  /** Each report: its rows' unique key, today's order as pairs that must hold, and every key of the web's registry.
   * `gaps`: the keys that must have a row without a value in this data. */
  const reports = () => [
    {
      name: 'stock-balance', path: `/api/inventory/reports/stock-balance?warehouseId=${wh.A}`, id: (r) => `${r.id}/${r.stockUomId}`, gaps: ['rate', 'min', 'below'],
      before: (a, b) => a.code < b.code,
      keys: { name: (r) => r.nameAr, qty: (r) => r.qty, unit: (r) => r.stockUomNameAr, rate: (r) => r.rate, value: (r) => r.value, min: (r) => r.minQty, below: (r) => (r.belowMinimum ? 'تحت الحد' : '—') },
    },
    {
      name: 'low-stock', path: '/api/inventory/reports/low-stock', id: (r) => `${r.itemId}/${r.warehouseId}`, gaps: [], before: (a, b) => a.shortfall >= b.shortfall,
      keys: { item: (r) => r.itemNameAr, warehouse: (r) => r.warehouseNameAr, qty: (r) => r.qty, min: (r) => r.minQty, shortfall: (r) => r.shortfall, state: (r) => (r.qty <= 0 ? 'نفد' : 'تحت الحد') },
    },
    {
      name: 'issues-by-family', path: `/api/inventory/reports/issues-by-family?${today}`, id: (r) => r.familyId, gaps: [], before: (a, b) => a.value > b.value || (a.value === b.value && a.familyNumber < b.familyNumber),
      keys: { family: (r) => r.familyNameAr, documents: (r) => r.documents, qty: (r) => r.qty, value: (r) => r.value },
    },
    {
      name: 'receipts-by-supplier', path: '/api/inventory/reports/receipts-by-supplier', id: (r) => `${r.supplierId}/${r.kind}`, gaps: [],
      before: (a, b) => a.value > b.value || (a.value === b.value && (a.supplierId !== b.supplierId || a.kind < b.kind)),
      keys: { supplier: (r) => r.supplierNameAr, kind: (r) => r.kindAr, documents: (r) => r.documents, qty: (r) => r.qty, value: (r) => r.value },
    },
    {
      name: 'lendings', path: lentAt, id: (r) => r.id, gaps: ['expected', 'end', 'days'], before: (a, b) => a.number > b.number,
      keys: {
        family: (r) => familyName[r.familyId], lentOn: (r) => r.lentOn, period: (r) => r.periodTypeAr, expected: (r) => r.expectedReturnDate, end: (r) => r.actualEndDate, days: (r) => r.daysOut,
        units: (r) => r.openUnitCount * 1000 + r.unitCount, status: (r) => r.statusAr + (r.isOverdue ? ' · متأخرة' : ''),
      },
    },
    {
      name: 'retirement-requests', path: `/api/inventory/retirement-requests?${today}`, id: (r) => r.id, gaps: ['disposal'], before: (a, b) => a.number > b.number,
      keys: {
        warehouse: (r) => warehouseName[r.warehouseId], reason: (r) => r.reasonAr, disposal: (r) => r.disposalMethodAr, lines: (r) => r.lines, value: (r) => r.totalValue,
        requested: (r) => instant(r.requestedAtUtc), status: (r) => r.statusAr,
      },
    },
  ];
  const ledgerAt = `/api/inventory/reports/stock-ledger?warehouseId=${wh.A}`;

  await s.proof('P5.10', 'no sort: today\'s order; every key both ways over several pages: no row lost or repeated, the order right, a missing value last', async () => {
    for (const r of reports()) {
      const all = await readAll(r.path, null, 200);
      ok(all.length >= 4, `${r.name}: ${all.length} rows are too few to prove an order`);
      eq(new Set(all.map(r.id)).size, all.length, `${r.name}: the rows' key is unique`);
      all.slice(1).forEach((b, i) => ok(r.before(all[i], b), `${r.name}: today's order breaks between ${r.id(all[i])} and ${r.id(b)}`));
      const size = Math.min(200, Math.max(2, Math.ceil(all.length / 3)));
      same((await readAll(r.path, null, size)).map(r.id), all.map(r.id), `${r.name} without a sort, paged by ${size}`);
      ok(Object.values(r.keys).some((valueOf) => { const v = all.map(valueOf).filter((x) => !missing(x)); return new Set(v).size < v.length; }), `${r.name}: no two rows hold an equal value, so no tie is proved`);
      for (const [key, valueOf] of Object.entries(r.keys)) {
        const values = all.map(valueOf);
        ok(new Set(values).size > 1, `${r.name} ${key}: one value in every row proves nothing`);
        if (r.gaps.includes(key)) ok(values.some(missing) && !values.every(missing), `${r.name} ${key}: needs rows with and without a value`);
        for (const sort of [key, `-${key}`]) same((await readAll(r.path, sort, size)).map(r.id), sorted(all, valueOf, sort !== key).map(r.id), `${r.name} sort=${sort}`);
      }
      log(`  ${r.name}: ${all.length} rows, pages of ${size}, ${Object.keys(r.keys).length} keys both ways`);
    }
  });

  await s.proof('P5.11', 'Arabic text: hamza and ta marbuta fold, a number sorts by its value (2 before 10), in memory and in SQL', async () => {
    const names = (await readAll(`/api/inventory/reports/stock-balance?warehouseId=${wh.A}`, 'name', 2)).map((r) => r.nameAr.replace(`KPROOF ${t} `, ''));
    log(`  ${names.join(' < ')}`);
    eq(names.join('|'), 'إبرة|أرز|اسمنت|صنف 2|صنف 10', 'names');
    // the requests are ordered in SQL, by the place of the name: each warehouse's rows together, 9 before 10
    const warehouses = async (sort) => (await readAll(`/api/inventory/retirement-requests?from=${day(0)}&to=${day(0)}`, sort, 2)).map((r) => r.warehouseId)
      .filter((id) => id === wh.A || id === wh.B).map((id) => (id === wh.A ? 10 : 9)).join();
    eq(await warehouses('warehouse'), '9,9,10,10,10', 'retirement requests by warehouse');
    eq(await warehouses('-warehouse'), '10,10,10,9,9', 'retirement requests by warehouse, descending');
  });

  await s.proof('P5.12', 'stock-ledger sorts by date only: newest first is the same rows reversed, each with the same balance after it; the CSV puts the opening row last', async () => {
    const all = await readAll(ledgerAt, null, 200);
    ok(all.length >= 6, `${all.length} ledger rows`);
    const row = (r) => `${r.id} ${r.qty} ${r.qtyAfter} ${r.valueAfter}`;
    same((await readAll(ledgerAt, 'date', 3)).map(row), all.map(row), 'sort=date');
    same((await readAll(ledgerAt, '-date', 3)).map(row), all.map(row).reverse(), 'sort=-date');
    const from = `${ledgerAt}&from=${day(0)}`;
    const cell = (r) => `${r[2]} ${r[3]} ${Number(r[10])}`;
    for (const sort of ['date', '-date']) {
      const list = (await readAll(from, sort, 200)).map((r) => `${r.voucherNo} ${r.itemCode} ${Number(r.qtyAfter)}`);
      const file = await csv(from, sort);
      eq(file.findIndex((r) => r[1] === 'رصيد افتتاحي'), sort === 'date' ? 0 : file.length - 1, `${sort}: the opening row's place`);
      same(file.filter((r) => r[1] !== 'رصيد افتتاحي').map(cell), list, `csv sort=${sort}`);
    }
  });

  await s.proof('P5.13', 'the CSV follows the sort: the same order as the list', async () => {
    const byName = Object.fromEntries(reports().map((r) => [r.name, r]));
    for (const [name, sort, ofRow, ofLine] of [
      ['stock-balance', '-qty', (r) => r.code, (l) => l[0]], ['low-stock', '-item', (r) => `${r.itemCode} ${r.warehouseNameAr}`, (l) => `${l[0]} ${l[2]}`],
      ['issues-by-family', 'family', (r) => r.familyNumber, (l) => l[0]], ['receipts-by-supplier', '-supplier', (r) => `${r.supplierNameAr} ${r.kindAr}`, (l) => `${l[0]} ${l[1]}`],
    ]) {
      const { path } = byName[name];
      same((await csv(path, sort)).map(ofLine), (await readAll(path, sort, 200)).map(ofRow), `${name} csv sort=${sort}`);
    }
  });

  await s.proof('P5.14', 'an unknown or empty key is 400 and the Arabic message lists the keys; the ledger refuses every key but date', async () => {
    for (const r of [...reports(), { name: 'stock-ledger', path: ledgerAt, keys: { date: null } }]) {
      const bad = ['bogus', '', '-', `--${Object.keys(r.keys)[0]}`, ...(r.name === 'stock-ledger' ? ['qty', 'voucher'] : [])];
      for (const sort of bad) {
        const res = await request('GET', url(r.path, `sort=${sort}`), { token: admin });
        eq(res.status, 400, `${r.name} sort=«${sort}»`);
        const text = JSON.stringify(res.data);
        ok(text.includes('الترتيب المتاح') && Object.keys(r.keys).every((k) => text.includes(k)), `${r.name}: the message lists the keys: ${text}`);
      }
    }
  });

  await s.proof('P5.15', 'lendings by family for a reader who may not read families: the default order both ways, not the order of the hidden names', async () => {
    const email = 'kproof.inv3sort@local';
    const find = () => sql1(`select "Id", "UserName" from hr."AspNetUsers" where lower("Email") = '${email}' limit 1`);
    let found = find();
    if (!found) {
      const { department } = await employeeRefs(admin);
      await api('POST', '/api/employees', admin, { firstNameAr: 'KPROOF', lastNameAr: 'قارئ الإعارات', nationalId: freshNationalId(), departmentId: department.id, hireDate: '2026-01-01', notes: 'KPROOF inv3: Inventory.Lending.View only, no role', email }, [201]);
      found = find();
    }
    const [id, userName] = found.split(' | ');
    await userToken(admin, { id, userName }); // gives access the first time
    await grantPermission(admin, { id, userName }, 'Inventory.Lending.View');
    const reader = await userToken(admin, { id, userName });
    await expectError('GET', '/api/families?page=0&pageSize=1', reader, undefined, 403);
    const ids = async (sort, token) => (await readAll(lentAt, sort, 3, token)).map((r) => r.id);
    const plain = await ids(null, reader);
    same(await ids('family', reader), plain, 'the reader, sort=family');
    same(await ids('-family', reader), plain, 'the reader, sort=-family');
    ok((await ids('family', admin)).join() !== plain.join(), 'the admin does get the order of the names');
    ok((await ids('days', reader)).join() !== plain.join(), 'the reader still sorts by what they see');
  });
}
