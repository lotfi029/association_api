// INV3 P5 proofs - reports, dashboard, export gate, settings bounds, the submit events, the low-stock job and the goods
// contribution reader. One self-contained scenario: OB yesterday (100 @ 20), then today PR Donation 50 @ 22, SI to a family
// 30, a return of 5 against that SI, and a PR return of 10 against the donation.
import { api, sql1, eq, ok, suite, log, roleUser, userToken, waitFor } from '../proofs/lib.mjs';
import { grantPermission } from '../proofs/finlib.mjs';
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
    eq(dash.donationsThisMonth, 1, 'one donation this month');
    eq(dash.donationsThisMonthValue, 1100, 'donation value 50 × 22');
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

  await s.proof('P5.8', 'settings: ExpiryWarningDays is gone (not listed, update 404); thresholds are bounded', async () => {
    const list = await api('GET', '/api/inventory/settings', admin);
    ok(!JSON.stringify(list).includes('ExpiryWarningDays'), 'not listed');
    await expectError('PUT', '/api/inventory/settings/Inventory.ExpiryWarningDays', admin, { value: '10' }, 404, 'Setting.NotFound');
    await expectError('PUT', '/api/inventory/settings/Inventory.AdjustmentApprovalThreshold', admin, { value: '1000000001' }, 400, 'Setting.InvalidValue');
    await expectError('PUT', '/api/inventory/settings/Inventory.LowStockCheckIntervalMinutes', admin, { value: '20000' }, 400, 'Setting.InvalidValue');
  });

  return s.results;
}
