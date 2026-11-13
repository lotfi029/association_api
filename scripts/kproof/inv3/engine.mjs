// INV3 P3 proofs - the stock engine and the five documents (WORKFLOWS §17 acceptance run, then the failure paths).
// Every number is read back from psql (inv.StockBalances / inv.StockLedgerEntries), not from the API's own echo.
import { api, sql1, eq, ok, suite, log } from '../proofs/lib.mjs';
import { expectError, group, plainItem, tag, unit } from './inv3lib.mjs';

const R = { ob: 'opening-balances', pr: 'purchase-receipts', si: 'stock-issues', st: 'stock-transfers', sa: 'stock-adjustments' };
const doc = (k, id = '') => `/api/inventory/${R[k]}${id ? `/${id}` : ''}`;
const line = (itemId, qty, extra = {}) => ({
  itemId, uomId: null, qty, rate: null, countedQty: null, returnAgainstLineId: null, purchaseOrderLineId: null,
  serialNumbers: null, autoNumber: false, unitIds: null, notes: null, ...extra,
});
const header = (h) => ({
  postingDate: today(), sourceWarehouseId: null, targetWarehouseId: null, receiptKind: null, supplierId: null, issueTo: null,
  familyId: null, beneficiaryId: null, purchaseOrderId: null, reason: null, referenceNumber: null, notes: 'KPROOF INV3', ...h,
});
const today = () => sql1(`select (now() at time zone 'Africa/Cairo')::date`);
const bal = (item, wh) => sql1(`select coalesce((select "ActualQty"::numeric(18,3) || ' / ' || "StockValue"::numeric(18,2) || ' @ ' || "ValuationRate"::numeric(18,6) from inv."StockBalances" where "ItemId"='${item}' and "WarehouseId"='${wh}'), '— / — @ —')`);
const qv = (item, wh) => bal(item, wh).replace(/ @ .*/, '');

export default async function engine(admin) {
  const s = suite('inv3-engine');
  const t = tag();
  const piece = await unit(admin, 'قطعة', 'pc', false);
  const food = await group(admin, 'مواد غذائية');
  const item = await plainItem(admin, `KPROOF زيت ${t}`, food, piece, `KP-OIL-${t}`);
  const main = (await api('POST', '/api/inventory/warehouses', admin, { code: `KP3M-${t}`, nameAr: `KPROOF مخزن رئيسي ${t}`, warehouseType: 'Main', address: null, notes: 'KPROOF INV3' })).id;
  const kitchenA = (await api('POST', '/api/inventory/warehouses', admin, { code: `KP3K-${t}`, nameAr: `KPROOF مخزن المطبخ أ ${t}`, warehouseType: 'Main', address: null, notes: 'KPROOF INV3' })).id;
  await api('PUT', `/api/inventory/warehouses/${kitchenA}/require-receiving`, admin, { requireReceiving: true });
  const donor = sql1(`select "Id" from sup."Suppliers" where "IsActive" and "SupplierType" in (2,3) order by "CreatedAtUtc" limit 1`);
  const family = sql1(`select "Id" from ben."Families" where "IsActive" and "Status" = 1 order by "CreatedAtUtc" limit 1`);
  log(`  fixture: item ${item}, Main ${main}, Kitchen A ${kitchenA} (RequireReceiving), donor ${donor}, family ${family}`);
  let si, st;

  const submit = async (k, h, lines) => {
    const created = await api('POST', doc(k), admin, { header: header(h), lines });
    const done = await api('POST', `${doc(k, created.id)}/submit`, admin, {});
    return { ...created, status: done.status };
  };

  await s.proof('§17.1', 'OB 100 @ 20 → Main 100 / 2,000.00', async () => {
    const ob = await submit('ob', { targetWarehouseId: main }, [line(item, 100, { rate: 20 })]);
    log(`  ${ob.number} ${ob.status}; psql Main: ${bal(item, main)}`);
    ok(/^OB-\d{4}-\d{4}$/.test(ob.number), `number ${ob.number}`);
    eq(qv(item, main), '100.000 / 2000.00', 'Main');
  });

  await s.proof('§17.2', 'PR Donation 50 @ 22 → Main 150 / 3,100.00 (rate 20.6667)', async () => {
    const pr = await submit('pr', { targetWarehouseId: main, receiptKind: 'Donation', supplierId: donor }, [line(item, 50, { rate: 22 })]);
    log(`  ${pr.number} ${pr.status}; psql Main: ${bal(item, main)}`);
    eq(qv(item, main), '150.000 / 3100.00', 'Main');
    eq(sql1(`select round("ValuationRate", 4) from inv."StockBalances" where "ItemId"='${item}' and "WarehouseId"='${main}'`), '20.6667', 'rate');
  });

  await s.proof('§17.3', 'SI Family 30 → Main 120 / 2,480.00', async () => {
    si = await submit('si', { sourceWarehouseId: main, issueTo: 'Family', familyId: family }, [line(item, 30)]);
    log(`  ${si.number} ${si.status}; psql Main: ${bal(item, main)}`);
    eq(qv(item, main), '120.000 / 2480.00', 'Main');
  });

  await s.proof('§17.4', 'ST two-step 20 sent, 18 received → Main 100 / 2,066.67, Kitchen A 18 / 372.00', async () => {
    st = (await api('POST', doc('st'), admin, { header: header({ sourceWarehouseId: main, targetWarehouseId: kitchenA }), lines: [line(item, 20)] }));
    const d1 = await api('POST', `${doc('st', st.id)}/dispatch`, admin, {});
    log(`  ${st.number} dispatched: ${d1.status}; psql Main ${bal(item, main)}, Kitchen A ${bal(item, kitchenA)}`);
    eq(d1.status, 'InTransit', 'status after dispatch');
    const detail = await api('GET', doc('st', st.id), admin);
    await expectError('POST', `${doc('st', st.id)}/receive`, admin, { lines: [{ lineId: detail.lines[0].id, receivedQty: 18 }], shortfallReason: null }, 400, 'Transfer.ShortfallReasonRequired');
    const d2 = await api('POST', `${doc('st', st.id)}/receive`, admin, { lines: [{ lineId: detail.lines[0].id, receivedQty: 18 }], shortfallReason: 'KPROOF كسر أثناء النقل' });
    log(`  received: ${d2.status}; psql Main ${bal(item, main)}, Kitchen A ${bal(item, kitchenA)}`);
    eq(qv(item, main), '100.000 / 2066.67', 'Main');
    eq(qv(item, kitchenA), '18.000 / 372.00', 'Kitchen A');
  });

  await s.proof('§17.5', 'SA Damaged −3 (counted 97) → Main 97 / 2,004.67', async () => {
    const sa = await api('POST', doc('sa'), admin, { header: header({ targetWarehouseId: main, reason: 'KPROOF تالف' }), lines: [] });
    const n = await api('POST', `${doc('sa', sa.id)}/load-lines`, admin, { groupId: null, itemIds: [item] });
    const d = await api('GET', doc('sa', sa.id), admin);
    log(`  ${sa.number}: line(s) loaded (${JSON.stringify(n)}), system ${d.lines[0].systemQty}`);
    await api('PUT', `${doc('sa', sa.id)}/lines`, admin, { lines: [line(item, 0, { countedQty: 97 })] });
    await api('POST', `${doc('sa', sa.id)}/submit`, admin, {});
    log(`  psql Main ${bal(item, main)}`);
    eq(qv(item, main), '97.000 / 2004.67', 'Main');
    eq(qv(item, kitchenA), '18.000 / 372.00', 'Kitchen A unchanged');
  });

  await s.proof('§17.6', 'Cancel SI (step 3) → Main 127 / 2,624.67, rate stays 20.6667', async () => {
    const c = await api('POST', `${doc('si', si.id)}/cancel`, admin, { reason: 'KPROOF إلغاء' });
    log(`  ${si.number} ${c.status}; psql Main ${bal(item, main)}`);
    eq(qv(item, main), '127.000 / 2624.67', 'Main');
    eq(sql1(`select round("ValuationRate", 4) from inv."StockBalances" where "ItemId"='${item}' and "WarehouseId"='${main}'`), '20.6667', 'rate');
    eq(qv(item, kitchenA), '18.000 / 372.00', 'Kitchen A unchanged');
    const rev = sql1(`select count(*) || ' rows, +' || sum("ActualQty")::numeric(18,3) || ' / ' || sum("StockValueDifference")::numeric(18,2) from inv."StockLedgerEntries" where "VoucherId"='${si.id}' and "IsReversal"`);
    log(`  psql reversal rows: ${rev}`);
    eq(rev, '1 rows, +30.000 / 620.00', 'reversal at the original rate');
  });

  await s.proof('P3.7', 'ledger replay = balances (Σ qty and value per key), and the ledger refuses UPDATE / DELETE / TRUNCATE', async () => {
    const drift = sql1(`select count(*) from (select "ItemId","WarehouseId", sum("ActualQty") q, sum("StockValueDifference") v from inv."StockLedgerEntries" group by 1,2) l
      full join inv."StockBalances" b using ("ItemId","WarehouseId") where coalesce(l.q,0) <> coalesce(b."ActualQty",0) or coalesce(l.v,0) <> coalesce(b."StockValue",0)`);
    log(`  psql replay mismatches: ${drift}`);
    eq(drift, '0', 'replay mismatches');
    for (const stmt of [`update inv."StockLedgerEntries" set "ActualQty" = 0 where "VoucherId"='${si.id}'`, `delete from inv."StockLedgerEntries" where "VoucherId"='${si.id}'`, 'truncate inv."StockLedgerEntries" cascade']) {
      let refused = '';
      try { sql1(stmt); } catch (e) { refused = String(e.message || e).split('\n').find((l) => l.includes('insert-only')) ?? String(e); }
      log(`  ${stmt.split(' ')[0]}: ${refused}`);
      ok(refused.includes('insert-only'), `${stmt.split(' ')[0]} refused`);
    }
  });

  await s.proof('P3.8', 'failures: insufficient, fraction, OB history, return over original, has-returns, kitchen issue', async () => {
    // Stock.Insufficient names the item, the warehouse and both quantities; nothing is written.
    const before = sql1(`select count(*) from inv."StockLedgerEntries"`);
    const big = await api('POST', doc('si'), admin, { header: header({ sourceWarehouseId: main, issueTo: 'Internal', reason: 'KPROOF' }), lines: [line(item, 1000)] });
    const e1 = await expectError('POST', `${doc('si', big.id)}/submit`, admin, {}, 409, 'Stock.Insufficient');
    log(`  Insufficient: ${e1.detail}`);
    eq(sql1(`select count(*) from inv."StockLedgerEntries"`), before, 'no ledger row written');
    // FractionNotAllowed: a piece takes whole numbers.
    const frac = await api('POST', doc('si'), admin, { header: header({ sourceWarehouseId: main, issueTo: 'Internal', reason: 'KPROOF' }), lines: [line(item, 1.5)] });
    await expectError('POST', `${doc('si', frac.id)}/submit`, admin, {}, 400, 'Uom.FractionNotAllowed');
    // OpeningBalance.ItemHasHistory
    const ob2 = await api('POST', doc('ob'), admin, { header: header({ targetWarehouseId: main }), lines: [line(item, 5, { rate: 20 })] });
    await expectError('POST', `${doc('ob', ob2.id)}/submit`, admin, {}, 409, 'OpeningBalance.ItemHasHistory');
    // A PR return over what is left, then Doc.HasReturns on the original.
    const pr = await submit('pr', { targetWarehouseId: main, receiptKind: 'Donation', supplierId: donor }, [line(item, 10, { rate: 22 })]);
    const ret = await api('POST', `${doc('pr', pr.id)}/return`, admin, {});
    const rd = await api('GET', doc('pr', ret.id), admin);
    await api('PUT', `${doc('pr', ret.id)}/lines`, admin, { lines: [line(item, 11, { returnAgainstLineId: rd.lines[0].returnAgainstLineId })] });
    await expectError('POST', `${doc('pr', ret.id)}/submit`, admin, {}, 409, 'Return.ExceedsOriginal');
    await api('PUT', `${doc('pr', ret.id)}/lines`, admin, { lines: [line(item, 4, { returnAgainstLineId: rd.lines[0].returnAgainstLineId })] });
    await api('POST', `${doc('pr', ret.id)}/submit`, admin, {});
    await expectError('POST', `${doc('pr', pr.id)}/cancel`, admin, { reason: 'KPROOF' }, 409, 'Doc.HasReturns');
    log(`  return ${ret.number} of 4 submitted; psql Main ${bal(item, main)}`);
    // Issue.KitchenNotAvailable (plan §2: kitchen deferred)
    await expectError('POST', doc('si'), admin, { header: header({ sourceWarehouseId: main, issueTo: 'Kitchen' }), lines: [line(item, 1)] }, 400, 'Issue.KitchenNotAvailable');
  });

  await s.proof('P3.9', 'amend a cancelled document → <number>-1 draft; delete a draft', async () => {
    const a = await api('POST', `${doc('si', si.id)}/amend`, admin, {});
    log(`  amended ${si.number} → ${a.number} ${a.status}`);
    eq(a.number, `${si.number}-1`, 'amend number');
    await expectError('POST', `${doc('si', si.id)}/amend`, admin, {}, 409, 'Doc.AlreadyAmended');
    await api('DELETE', doc('si', a.id), admin);
    eq(sql1(`select "IsActive"::text from inv."StockDocuments" where "Id"='${a.id}'`), 'false', 'draft soft-deleted');
  });

  return s.results;
}
