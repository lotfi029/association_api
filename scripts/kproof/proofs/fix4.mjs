// FIX-4 regression (docs/KITCHEN-API-FIX-REVIEW.md, items M1-M3, m3, m8): stuck Draft receipts (M1), the expiry cut-off
// at the plan date (M2), zero PO shares (M3), the ApprovedPlan close-check blocker (m3) and the suite's target guard (m8).
// Review proofs 5 and 6 (donor phones, quote accept) are superseded by FIX-5, which removes quotes.
import { spawnSync } from 'node:child_process';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { api, dayOffset, eq, ok, ORDER, sql, sql1, suite, today, waitFor } from './lib.mjs';

const HERE = dirname(fileURLToPath(import.meta.url));

export default async function fix4(f) {
  const s = suite('fix4');
  const { admin, km } = f.tokens;
  const { season } = f.ids;

  await s.proof(1, 'M1: Draft receipt on a PO → close-short 409 HasDraftReceipts → cancel the Draft → close-short 204 → the store link is free', async () => {
    // Its own kitchen and store, so the link lock is only about this proof's documents.
    const own = (await api('POST', '/api/kitchens', admin, { nameAr: `KPROOF-مطبخ M1 ${f.tag}`, location: null })).id;
    const storeBody = (kitchenId) => ({ code: `KPR-M1-${f.tag}`, nameAr: `KPROOF-مخزن M1 ${f.tag}`, warehouseType: 'Main', address: null, notes: null, kitchenId });
    const W = (await api('POST', '/api/inventory/warehouses', admin, storeBody(own))).id;
    const S = (await api('POST', '/api/kitchen/seasons', admin, { kitchenId: own, nameAr: `KPROOF-موسم M1 ${f.tag}`, startDate: today(), endDate: dayOffset(10) })).id;
    await api('POST', `/api/kitchen/seasons/${S}/activate`, admin, undefined, [204]);
    await waitFor(() => sql1(`select 1 from inv."Warehouses" where "Id"='${W}' and "IsActive"`), 'store active');
    const P = await f.product('M1');
    const po = (await api('POST', '/api/inventory/purchase-orders', admin, { warehouseId: W, supplierId: f.ids.vendor, notes: 'KPROOF M1' })).id;
    await api('POST', `/api/inventory/purchase-orders/${po}/lines`, admin, { productId: P, quantity: 10, notes: null });
    await api('PUT', `/api/inventory/purchase-orders/${po}/send`, admin, undefined, [204]);
    await f.receipt(W, [[P, 4, 5]], { purchaseOrderId: po });
    const draft = await f.receipt(W, [[P, 6, 5]], { purchaseOrderId: po, confirm: false });
    eq((await api('POST', `/api/inventory/purchase-orders/${po}/close-short`, admin, { reason: 'KPROOF' }, [409])).title, 'PurchaseOrder.HasDraftReceipts', 'close-short refused');
    await api('DELETE', `/api/inventory/stock-entries/${draft}`, admin, undefined, [204]); // INV2-S4: a Draft entry is deleted (S2a-9)
    eq(sql1(`select "IsActive" from inv."StockEntries" where "Id"='${draft}'`), 'f', 'Draft deleted (soft)');
    eq(Number(sql1(`select coalesce(sum("Quantity"),0) from inv."Stock" where "WarehouseId"='${W}' and "ProductId"='${P}'`)), 4, 'no stock movement');
    eq(Number(sql1(`select "ReceivedQuantity" from inv."PurchaseOrderLines" where "PurchaseOrderId"='${po}'`)), 4, 'no PO-count movement');
    await api('POST', `/api/inventory/purchase-orders/${po}/close-short`, admin, { reason: 'KPROOF' }, [204]);
    eq(sql1(`select "Status" from inv."PurchaseOrders" where "Id"='${po}'`), '6', 'ClosedShort');
    // Only the 4 received units still hold the link; count them out, then the link can change.
    // INV2-S4: the old adjustment is a stock count.
    const adj = (await api('POST', '/api/inventory/stock-counts', admin, { warehouseId: W, countDate: today(), isOpening: false, reason: 'Periodic', reasonText: 'KPROOF M1', notes: null })).id;
    const row = sql1(`select "Id" from inv."StockCountItems" where "CountId"='${adj}' and "ProductId"='${P}'`);
    await api('PUT', `/api/inventory/stock-counts/${adj}`, admin, { countDate: today(), reason: 'Periodic', reasonText: 'KPROOF M1', notes: null, lines: [{ itemId: row, countedQuantity: 0 }], removeItemIds: null }, [204]);
    await api('POST', `/api/inventory/stock-counts/${adj}/submit`, admin, undefined, [200]);
    await api('PUT', `/api/inventory/warehouses/${W}`, admin, storeBody(null), [204]);
    eq(sql1(`select coalesce("KitchenId"::text,'null') from inv."Warehouses" where "Id"='${W}'`), 'null', 'link released');
  });

  await s.proof(2, 'M2: plan dated D+5, a kitchen lot expiring D+2 → release requests the full need; not Ready until received', async () => {
    const E = await f.product('M2');
    await f.storeReceipt([[E, 10, 5]]);
    await f.toKitchen([[E, 10]]);
    sql(`update kit."KitchenStock" set "ExpiryDate"='${dayOffset(2)}' where "KitchenId"='${f.ids.kitchen}' and "ProductId"='${E}'`); // KPROOF lot
    await f.storeReceipt([[E, 30, 6]]);
    const p = await f.plan([[await f.meal('M2', [[E, 1]]), 100]], { planDate: dayOffset(5) });
    await api('PUT', `/api/production-plans/${p}/approve`, km, undefined, [204]);
    eq((await api('GET', `/api/production-plans/${p}/requirements`, km))[0].availableQty, 0, 'the D+2 lot is not available on D+5');
    const rel = await f.release(p);
    eq(sql1(`select string_agg("RequestedQty"::text, ',') from kit."MaterialRequestLines" where "RequestId"='${rel.materialRequestId}'`), '10.000', 'requests all 10');
    eq(f.status(rel.orderIds[0]), ORDER.AwaitingMaterials, 'not Ready before the issue');
    await f.issueAndReceive(rel.materialRequestId);
    await f.waitStatus(rel.orderIds[0], ORDER.Ready);
  });

  await s.proof(3, 'M3: 3 orders on one PO, 2 need the missing product → rows 40 + 80 + 0 = 120 = the plan total; the third share 0, WholePurchaseOrder false', async () => {
    const C = await f.product('M3 ناقص');
    const D = await f.product('M3 متوفر');
    await f.receipt(f.ids.main, [[C, 1, 4]]); // E4: last receipt 4
    await f.storeReceipt([[D, 100, 1]]);
    const [MA, MB, MC] = [await f.meal('M3 أ', [[C, 1]]), await f.meal('M3 ب', [[C, 2]]), await f.meal('M3 ج', [[D, 1]])];
    const p = await f.plan([[MA, 100], [MB, 100], [MC, 100]]);
    const rel = await f.release(p);
    await waitFor(() => sql1(`select 1 from inv."PurchaseOrders" where "Id"='${rel.purchaseOrderId}'`), 'PO');
    const third = sql1(`select "Id" from kit."ProductionOrders" where "MealId"='${MC}'`);
    eq(sql1(`select "MissingQty" from kit."ProductionOrderPurchaseShares" where "ProductionOrderId"='${third}'`), '0.000', 'a 0 share row for the third order');
    const rep = await api('GET', `/api/kitchen/reports/production-plan/${p}`, km);
    const row = (mealId) => rep.orders.find((o) => o.orderId === sql1(`select "Id" from kit."ProductionOrders" where "MealId"='${mealId}'`));
    eq(`${row(MA).moneyEstimated}+${row(MB).moneyEstimated}+${row(MC).moneyEstimated}`, '40+80+0', 'per-order shares');
    eq(row(MC).wholePurchaseOrder, false, 'third order WholePurchaseOrder');
    eq(rep.moneyEstimated, 120, 'plan total = the PO once (30 × 4)');
    eq((await api('GET', `/api/kitchen/reports/production/${third}`, km)).money.estimatedTotal, 0, 'the third order R1 money');
  });

  await s.proof(4, 'm3: the season close check lists an Approved plan with action Close', async () => {
    const p = await f.plan([[await f.meal('m3', [[await f.product('m3'), 1]]), 10]]);
    await api('PUT', `/api/production-plans/${p}/approve`, km, undefined, [204]);
    const b = (await api('GET', `/api/kitchen/seasons/${season}/close-check`, km)).blockers.find((x) => x.documentId === p);
    eq(b?.kind, 'ApprovedPlan', 'blocker kind');
    eq(b?.action, 'Close', 'blocker action');
    await api('PUT', `/api/production-plans/${p}/close`, km, undefined, [200]);
    ok(!(await api('GET', `/api/kitchen/seasons/${season}/close-check`, km)).blockers.some((x) => x.documentId === p), 'gone once closed');
  });

  await s.proof(7, 'm8: the suite refuses when AMS_KPROOF_CONFIRM is missing or wrong, or the database is not ams_modular*', async () => {
    const run = (extra) => {
      const env = Object.fromEntries(Object.entries(process.env).filter(([k]) => !k.startsWith('AMS_ADMIN_') && !k.startsWith('AMS_KPROOF_')));
      // AMS_API_URL points at a closed port, so an API call would fail loudly rather than reach the real API.
      return spawnSync(process.execPath, [join(HERE, 'run.mjs'), 'fix4'], { env: { ...env, AMS_API_URL: 'http://127.0.0.1:9', ...extra }, encoding: 'utf8' });
    };
    for (const [label, extra, expect] of [
      ['missing confirm', {}, 'set AMS_KPROOF_CONFIRM=ams_modular'],
      ['wrong confirm', { AMS_KPROOF_CONFIRM: 'ams_modular_other' }, 'set AMS_KPROOF_CONFIRM=ams_modular'],
      ['not a dev db', { AMS_KPROOF_DB: 'production', AMS_KPROOF_CONFIRM: 'production' }, 'is not an ams_modular dev/copy database'],
    ]) {
      const r = run(extra);
      ok(r.status !== 0, `${label}: exit code ${r.status}`);
      ok(r.stderr.includes('kproof target guard') && r.stderr.includes(expect), `${label}: guard message`);
      ok(!r.stdout.includes('fixture') && !/ECONNREFUSED|fetch failed/.test(r.stderr), `${label}: no fixture, no API call`);
    }
  });

  return s.results;
}
