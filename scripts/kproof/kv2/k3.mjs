// KV2-K3 proofs - IKitchenStockPosting through the Development-only /api/kitchen/dev/stock route. The shared-transaction
// mechanism itself was proved in K0; here: every contract method against real V3 balances, and back to the start by cancels.
import { suite } from '../proofs/lib.mjs';
import { api, bal, devStock, eq, expectError, log, ok, sql1, today, v3, world } from './kv2lib.mjs';

export default async function k3(admin) {
  const s = suite('kv2-k3');
  const w = await world(admin);
  const { chicken } = w.items;
  const start = { main: bal(chicken, w.main), store: bal(chicken, w.store) };
  const docs = {};

  await s.proof('K3.1', 'transfer request: an ST Draft main → store, stamped with the kitchen + season; nothing moves', async () => {
    const r = await devStock(admin, { op: 'transfer-request', kitchenId: w.kitchenId, warehouseId: w.main, documentId: null, lines: [{ id: chicken, qty: 300 }], reason: null });
    docs.st = r.documentId;
    const row = sql1(`select "DocType"||'|'||"Status"||'|'||"KitchenId"||'|'||"SeasonId"||'|'||"ExternalRefType" from inv."StockDocuments" where "Id"='${r.documentId}'`);
    log(`  ${r.number} ${r.status}; psql ${row}`);
    eq(row, `4|1|${w.kitchenId}|${w.season}|KitchenDev.transfer-request`, 'ST draft row');
    eq(bal(chicken, w.main), start.main, 'main unchanged');
  });

  await s.proof('K3.2', 'Inventory dispatches (its own route); the kitchen receives 295 of 300 with a reason → store 295 @ 120', async () => {
    const d = await api('POST', `/api/inventory/stock-transfers/${docs.st}/dispatch`, admin, {});
    eq(d.status, 'InTransit', 'after dispatch');
    const lineId = sql1(`select "Id" from inv."StockDocumentItems" where "DocumentId"='${docs.st}'`);
    await expectError('POST', '/api/kitchen/dev/stock', admin,
      { op: 'receive', kitchenId: w.kitchenId, warehouseId: null, documentId: docs.st, lines: [{ id: lineId, qty: 295 }], reason: null },
      400, 'Transfer.ShortfallReasonRequired');
    const r = await devStock(admin, { op: 'receive', kitchenId: w.kitchenId, warehouseId: null, documentId: docs.st, lines: [{ id: lineId, qty: 295 }], reason: 'KPROOF نقص 5 كجم' });
    log(`  received ${r.status}: line ${JSON.stringify(r.lines[0])}; psql main ${bal(chicken, w.main)}, store ${bal(chicken, w.store)}`);
    eq(bal(chicken, w.main), '500.000 / 60000.00', 'main');
    eq(bal(chicken, w.store), '295.000 / 35400.00', 'store');
    eq(`${r.lines[0].qty}|${r.lines[0].rate}|${r.lines[0].value}|${r.lines[0].sentQty}`, '295|120|35400|300', 'received line (transit loss 5 × 120 = 600 stays on the line)');
  });

  await s.proof('K3.3', 'consumption: an SI from the store, IssueTo = Kitchen, reason «استهلاك إنتاج», rate 120 → store 245', async () => {
    const r = await devStock(admin, { op: 'consume', kitchenId: w.kitchenId, warehouseId: null, documentId: null, lines: [{ id: chicken, qty: 50 }], reason: null });
    docs.si = r.documentId;
    const row = sql1(`select "DocType"||'|'||"Status"||'|'||"IssueTo"||'|'||"Reason" from inv."StockDocuments" where "Id"='${r.documentId}'`);
    log(`  ${r.number}: ${row}; line ${JSON.stringify(r.lines[0])}; store ${bal(chicken, w.store)}`);
    eq(row, '3|2|2|استهلاك إنتاج', 'SI row');
    eq(`${r.lines[0].rate}|${r.lines[0].value}`, '120|6000', 'rate and value');
    eq(bal(chicken, w.store), '245.000 / 29400.00', 'store');
  });

  await s.proof('K3.4', 'waste: an SA on the store (counted = system − 5), no approval held → store 240', async () => {
    const r = await devStock(admin, { op: 'waste', kitchenId: w.kitchenId, warehouseId: null, documentId: null, lines: [{ id: chicken, qty: 5 }], reason: 'KPROOF هالك تشغيلة' });
    docs.sa = r.documentId;
    const row = sql1(`select "DocType"||'|'||"Status" from inv."StockDocuments" where "Id"='${r.documentId}'`);
    log(`  ${r.number}: ${row}; line ${JSON.stringify(r.lines[0])}; store ${bal(chicken, w.store)}`);
    eq(row, '5|2', 'SA submitted');
    eq(`${r.lines[0].qty}|${r.lines[0].value}`, '5|600', 'waste line');
    eq(bal(chicken, w.store), '240.000 / 28800.00', 'store');
    await expectError('POST', '/api/kitchen/dev/stock', admin,
      { op: 'waste', kitchenId: w.kitchenId, warehouseId: null, documentId: null, lines: [{ id: chicken, qty: 9999 }], reason: 'KPROOF' }, 409, 'KitchenStock.Insufficient');
  });

  await s.proof('K3.5', 'return: an ST store → main (main needs no receiving → submitted) → store 220, main 520', async () => {
    const r = await devStock(admin, { op: 'return', kitchenId: w.kitchenId, warehouseId: w.main, documentId: null, lines: [{ id: chicken, qty: 20 }], reason: null });
    docs.ret = r.documentId;
    log(`  ${r.number} ${r.status}; store ${bal(chicken, w.store)}, main ${bal(chicken, w.main)}`);
    eq(r.status, 'Submitted', 'status');
    eq(bal(chicken, w.store), '220.000 / 26400.00', 'store');
    eq(bal(chicken, w.main), '520.000 / 62400.00', 'main');
  });

  await s.proof('K3.6', 'cancel each (return, waste, consumption, received transfer) → balances and values back to the start; reversal rows only', async () => {
    const ledgerBefore = sql1(`select count(*) from inv."StockLedgerEntries"`);
    for (const k of ['ret', 'sa', 'si', 'st']) {
      await devStock(admin, { op: 'cancel', kitchenId: w.kitchenId, warehouseId: null, documentId: docs[k], lines: null, reason: 'KPROOF إلغاء KV2' });
    }
    const reversals = sql1(`select count(*) from inv."StockLedgerEntries" where "IsReversal" and "VoucherId" in ('${docs.ret}','${docs.sa}','${docs.si}','${docs.st}')`);
    const statuses = sql1(`select string_agg("Status"::text, ',' order by "Number") from inv."StockDocuments" where "Id" in ('${docs.ret}','${docs.sa}','${docs.si}','${docs.st}')`);
    log(`  ledger rows ${ledgerBefore} → ${sql1(`select count(*) from inv."StockLedgerEntries"`)} (${reversals} reversals); statuses ${statuses}; main ${bal(chicken, w.main)}, store ${bal(chicken, w.store)}`);
    eq(bal(chicken, w.main), start.main, 'main back to start');
    eq(bal(chicken, w.store), start.store, 'store back to start');
    eq(statuses, '4,4,4,4', 'all cancelled');
    ok(Number(reversals) >= 6, `reversal rows ${reversals}`);
  });

  await s.proof('K3.7', 'the user route still refuses IssueTo = Kitchen (V2: only the contract issues to a kitchen)', async () => {
    await expectError('POST', '/api/inventory/stock-issues', admin, {
      header: v3.header({ sourceWarehouseId: w.store, issueTo: 'Kitchen' }), lines: [v3.line(chicken, 1)],
    }, 400, 'Issue.KitchenNotAvailable');
    log(`  POST /api/inventory/stock-issues IssueTo=Kitchen → 400 Issue.KitchenNotAvailable (today ${today()})`);
  });

  await s.proof('K3.8', 'a draft transfer request is soft-deleted on cancel (no ledger row)', async () => {
    const r = await devStock(admin, { op: 'transfer-request', kitchenId: w.kitchenId, warehouseId: w.main, documentId: null, lines: [{ id: chicken, qty: 1 }], reason: null });
    await devStock(admin, { op: 'cancel', kitchenId: w.kitchenId, warehouseId: null, documentId: r.documentId, lines: null, reason: 'KPROOF' });
    eq(sql1(`select "Status"||'|'||"IsActive" from inv."StockDocuments" where "Id"='${r.documentId}'`), '1|false', 'draft soft-deleted');
    eq(sql1(`select count(*) from inv."StockLedgerEntries" where "VoucherId"='${r.documentId}'`), '0', 'no ledger rows');
  });

  return s.results;
}
