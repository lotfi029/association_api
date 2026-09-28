// FIX-2 regression (docs/KITCHEN-API-FIX-PLAN.md §4): PO variance on the valued quantity (B1), PO shares (B2), frozen
// per-product estimates (B3), cost visibility (D2, FIX-5 V8: the meal cost too) and CSV formula escaping (B5). B6/B7/B9-B11
// were removed with the costing module in FIX-5.
import { api, eq, ok, sql1, suite, waitFor } from './lib.mjs';
import { API_URL } from '../../lib/ams-client.mjs';

export default async function fix2(f) {
  const s = suite('fix2');
  const { admin, km, cook } = f.tokens;
  const { main, season } = f.ids;
  const r1 = (orderId, token = km) => api('GET', `/api/kitchen/reports/production/${orderId}`, token);
  let produced;
  let sharePlan;

  await s.proof(1, 'B1: PO 10 @ est 12, receive 5 @ 13 → budgeted 120, actual 65, variance +5', async () => {
    const C = await f.product('تباين');
    await f.receipt(main, [[C, 1, 12]]); // E4: last receipt 12
    const rel = await f.release(await f.plan([[await f.meal('تباين', [[C, 1]]), 100]]));
    await f.readyPo(rel.purchaseOrderId);
    await f.storeReceipt([[C, 5, 13]], { purchaseOrderId: rel.purchaseOrderId });
    const m = (await r1(rel.orderIds[0])).money.lines[0];
    eq(m.budgeted, 120, 'budgeted'); eq(m.actualValue, 65, 'actual'); eq(m.variance, 5, 'variance');
  });

  await s.proof(2, 'B2: 3 orders on one PO → rows 40 + 80 + 120 = 240 = the plan total = the PO', async () => {
    const C = await f.product('حصص');
    await f.receipt(main, [[C, 1, 4]]);
    const p = await f.plan([[await f.meal('حصة أ', [[C, 1]]), 100], [await f.meal('حصة ب', [[C, 2]]), 100], [await f.meal('حصة ج', [[C, 3]]), 100]]);
    const rel = await f.release(p);
    sharePlan = p;
    await waitFor(() => sql1(`select 1 from inv."PurchaseOrders" where "Id"='${rel.purchaseOrderId}'`), 'PO');
    const rep = await api('GET', `/api/kitchen/reports/production-plan/${p}`, km);
    // FIX-5: order-independent - release numbers the plan's orders in no fixed line order (a flaky positional check before).
    eq(rep.orders.map((o) => o.moneyEstimated).sort((a, b) => a - b).join('+'), '40+80+120', 'per-order shares');
    eq(rep.moneyEstimated, 240, 'plan total = 60 × 4');
  });

  await s.proof(3, 'B3: the E4 estimate moves after produce → R1 lines and totals unchanged', async () => {
    const D = await f.product('مجمّد');
    await f.receipt(main, [[D, 1, 7]]);
    await f.storeReceipt([[D, 20, null]], { supplierId: f.ids.donor });
    await f.toKitchen([[D, 10]]);
    const o = await f.manualOrder(await f.meal('مجمّد', [[D, 1]]), 100);
    await f.produce(o);
    produced = o;
    const before = await r1(o);
    await f.receipt(main, [[D, 1, 20]]); // E4 now 20
    const after = await r1(o);
    eq(after.cost.lines[0].estimatedUnitCost, 7, 'frozen unit'); eq(after.cost.estimatedFullCost, before.cost.estimatedFullCost, 'full cost');
    eq(after.mealCost.computedBatchMoney, before.mealCost.computedBatchMoney, 'meal cost (FIX-5)');
  });

  // FIX-5: proofs 4-6 (B6 standard at the production date, B7 price uniqueness, B9-B11 donor matching and quote accept)
  // were removed with the costing module; fix5.mjs covers the meal cost that replaced it.

  await s.proof(7, 'D2 + FIX-5 V8: the Cook gets no money or meal cost in R1, the plan rows, R2 or the order detail; the KitchenManager does', async () => {
    const [c, k] = [await r1(produced, cook), await r1(produced, km)];
    ok(c.cost.estimatedFullCost === null && c.mealCost === null && c.cost.lines[0].estimatedValue === null, 'Cook: R1 redacted (mealCost null)');
    ok(k.cost.estimatedFullCost !== null && k.mealCost !== null, 'KitchenManager: R1 full');
    const [cp, kp] = [await api('GET', `/api/kitchen/reports/production-plan/${sharePlan}`, cook), await api('GET', `/api/kitchen/reports/production-plan/${sharePlan}`, km)];
    ok(cp.orders.every((o) => o.batchMoney === null && o.moneyPerMeal === null), 'Cook: plan rows batchMoney/moneyPerMeal null');
    ok(kp.orders.every((o) => o.batchMoney !== null && o.moneyPerMeal !== null), 'KitchenManager: plan rows present');
    const [c2, k2] = [await api('GET', `/api/kitchen/reports/season/${season}`, cook), await api('GET', `/api/kitchen/reports/season/${season}`, km)];
    ok(c2.summary.actualCost === null && c2.summary.estimatedFullCost === null && c2.sponsors.every((b) => b.meals.estimatedFullCost === null), 'Cook: R2 redacted (used batch money)');
    ok(k2.summary.actualCost !== null && k2.summary.estimatedFullCost !== null, 'KitchenManager: R2 full');
    ok((await api('GET', `/api/production-orders/${produced}`, cook)).totalCost === null, 'Cook: order detail redacted');
    ok((await api('GET', `/api/production-orders/${produced}`, km)).totalCost !== null, 'KitchenManager: order detail full');
  });

  await s.proof(8, 'B5: a CSV cell with a donor named =1+1 starts with an apostrophe', async () => {
    const evil = (await api('POST', '/api/suppliers', admin, { nameAr: '=1+1', nameEn: null, supplierType: 'DonorIndividual', phone: null, email: null, address: null, contactPerson: null, taxNumber: null, notes: `KPROOF ${f.tag}` })).id;
    const o = await f.manualOrder(await f.meal('CSV', [[await f.product('CSV'), 1]]), 10);
    await api('PUT', `/api/production-orders/${o}/sponsor`, km, { sponsorSupplierId: evil }, [204]);
    const res = await fetch(`${API_URL}/api/kitchen/reports/production/${o}/csv?section=quantities`, { headers: { Authorization: `Bearer ${km}` } });
    const cell = (await res.text()).replace(/^﻿/, '').split(/\r?\n/)[1].split(',').pop();
    eq(cell, "'=1+1", 'the sponsor cell');
  });

  return s.results;
}
