// FIX-6 regression (docs/KITCHEN-API-FIX4-FIX5-REVIEW.md N2, n1-n6, with the plan-review revisions W2, W6-W8): planned
// servings per whole batch (N2), the share split's overshoot (n1), the lock rule (n2/W2), unit values at 4 dp (n3), the
// batch-money validator (n4), a produced line's unit value (n5) and the lot-expires-before-the-plan warning (n6/W7/W8).
// N1 (the FIX2Costing backfill) is proved on a scratch database with scripts/kproof/sql/fix6_n1_case.sql, not here.
// Every figure asserted is hand-computed in the comments (and in PROGRESS).
//
// AMS_API_LOG: the path of the running API's console log (stdout redirected to a file). Proofs 7 and 8 read it; without it
// they fail and say so.
import { spawnSync } from 'node:child_process';
import { existsSync, readFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { api, dayOffset, eq, fail, log, ok, ORDER, sql, sql1, suite, waitFor } from './lib.mjs';

const HERE = dirname(fileURLToPath(import.meta.url));
const API_LOG = process.env.AMS_API_LOG;
const apiLog = () => {
  if (!API_LOG || !existsSync(API_LOG)) fail('AMS_API_LOG is not set to the running API\'s log file');
  return readFileSync(API_LOG, 'utf8');
};

export default async function fix6(f) {
  const s = suite('fix6');
  const { km } = f.tokens;
  const { donor } = f.ids;
  const mealCost = (orderId, expected = [200]) => api('GET', `/api/production-orders/${orderId}/meal-cost`, km, undefined, expected);
  const setMoney = (orderId, amount, note, expected = [200]) => api('PUT', `/api/production-orders/${orderId}/batch-money`, km, { amount, note }, expected);
  const line = (mc, productId) => mc.lines.find((l) => l.productId === productId) ?? {};
  let P4;

  await s.proof(0, 'W2: every readiness-refreshing handler (and Produce) takes KitchenReadinessLock first - check-readiness-lock.mjs', async () => {
    const r = spawnSync(process.execPath, [join(HERE, '..', 'check-readiness-lock.mjs')], { encoding: 'utf8' });
    log(`fix6 0: ${r.stdout.trim().split('\n').at(-1)}`);
    ok(r.status === 0, `lock check failed: ${r.stderr.trim()}`);
  });

  await s.proof(2, 'N2: yield 59, 100 servings → servings 118, requested 100; flour 11.8 @ 8 = 94.40 ÷ 118 = 0.80 per meal, the same after produce', async () => {
    const FL = await f.product('دقيق FIX6');
    await f.storeReceipt([[FL, 20, 8]]);
    await f.toKitchen([[FL, 20]]);
    const M = await f.meal('دفعات FIX6', [[FL, 5.9]], { yieldServings: 59 });
    const o = await f.manualOrder(M, 100); // ceil(100 ÷ 59) = 2 batches → lines 11.8, 118 servings made
    const planned = await mealCost(o);
    log(`fix6 2 planned: ${JSON.stringify({ basis: planned.basis, servings: planned.servings, requested: planned.requestedServings, computed: planned.computedBatchMoney, perMeal: planned.computedMoneyPerMeal })}`);
    eq(planned.basis, 'Planned', 'basis'); eq(planned.servings, 118, '2 batches × 59'); eq(planned.requestedServings, 100, 'requested');
    eq(line(planned, FL).batchQuantity, 11.8, 'flour 2 × 5.9'); eq(planned.computedBatchMoney, 94.4, '11.8 × 8'); eq(planned.computedMoneyPerMeal, 0.8, '94.40 ÷ 118');
    await f.produce(o);
    const produced = await mealCost(o);
    log(`fix6 2 produced: ${JSON.stringify({ basis: produced.basis, servings: produced.servings, requested: produced.requestedServings, computed: produced.computedBatchMoney, perMeal: produced.computedMoneyPerMeal })}`);
    eq(produced.basis, 'Produced', 'basis'); eq(produced.servings, 118, 'produced'); eq(produced.requestedServings, 100, 'requested');
    eq(produced.computedMoneyPerMeal, planned.computedMoneyPerMeal, 'per meal unchanged by produce (consumption = plan)');
  });

  await s.proof(3, 'n1: 7 plan orders need 1 each, the store holds 6.996 → PO for 0.004 → release 200, 7 shares ≥ 0 adding to 0.004', async () => {
    const X = await f.product('كسور FIX6'); // the fixture's unit allows fractions (W6)
    await f.storeReceipt([[X, 6.996, 2]]);
    const M = await f.meal('حصص FIX6', [[X, 1]], { yieldServings: 10 });
    const p = await f.plan(Array.from({ length: 7 }, () => [M, 10])); // 7 orders × 1 batch × 1 = 7 needed
    const rel = await f.release(p); // before FIX-6: Split took the 0.002 overshoot off one 0.001 share → Create threw → 500
    ok(rel.purchaseOrderId, 'a purchase order for the missing 0.004');
    const shares = sql(`select "MissingQty" from kit."ProductionOrderPurchaseShares" where "PurchaseOrderId"='${rel.purchaseOrderId}' and "ProductId"='${X}' order by "MissingQty" desc`).split('\n').filter(Boolean).map(Number);
    log(`fix6 3: shares ${JSON.stringify(shares)}`);
    eq(shares.length, 7, 'one share per order'); ok(shares.every((x) => x >= 0), 'no negative share');
    eq(Math.round(shares.reduce((a, b) => a + b, 0) * 1000) / 1000, 0.004, 'shares add up to the missing 0.004');
  });

  // Receipts take unit values at 2 dp only, so a per-unit 0.0045 can't come from a receipt; the planned unit value is the
  // weighted average of the kitchen's valued lots, which does reach 4 dp: 1 @ 0.01 + 3 @ 0.02 = 0.07 ÷ 4 = 0.0175 (was 0.02).
  await s.proof(4, 'n3: lots 1 @ 0.01 + 3 @ 0.02 → planned unitValue 0.0175 (4 dp, not 0.02); batch money 4 × 0.0175 = 0.07', async () => {
    const G = await f.product('غرام FIX6');
    await f.storeReceipt([[G, 1, 0.01]]);
    await f.storeReceipt([[G, 3, 0.02]]);
    await f.toKitchen([[G, 4]]);
    P4 = await f.manualOrder(await f.meal('غرامات FIX6', [[G, 4]], { yieldServings: 10 }), 10);
    const mc = await mealCost(P4);
    log(`fix6 4: ${JSON.stringify(line(mc, G))}`);
    eq(line(mc, G).unitValue, 0.0175, 'unit value at 4 dp'); eq(line(mc, G).batchMoney, 0.07, '4 × 0.0175');
  });

  await s.proof(5, 'n4: batch money 1e17 → 400; 12.345 → 400 (numeric(18,2)); 12.34 → 200', async () => {
    const big = await setMoney(P4, 1e17, 'KPROOF FIX-6', [400]);
    const scale = await setMoney(P4, 12.345, 'KPROOF FIX-6', [400]);
    log(`fix6 5: 1e17 → 400 ${JSON.stringify(big?.errors ?? big?.title)}; 12.345 → 400 ${JSON.stringify(scale?.errors ?? scale?.title)}`);
    eq((await setMoney(P4, 12.34, 'KPROOF FIX-6')).batchMoney, 12.34, 'two decimals accepted');
    await setMoney(P4, null, null);
  });

  await s.proof(6, 'n5: a produced line of a valued lot (5 @ 3, its vendor then inactive → no E4) + an unvalued donor lot (5, no estimate) → «بلا سعر», unitValue null, money 15', async () => {
    const Q = await f.product('مختلط FIX6');
    const V = (await api('POST', '/api/suppliers', f.tokens.admin, { nameAr: `KPROOF-مورد FIX6 ${f.tag}`, nameEn: null, supplierType: 'Vendor', phone: null, email: null, address: null, contactPerson: null, taxNumber: null, notes: 'KPROOF FIX-6' })).id;
    await f.storeReceipt([[Q, 5, 3]], { supplierId: V });
    await f.storeReceipt([[Q, 5, null]], { supplierId: donor });
    await f.toKitchen([[Q, 10]]);
    await api('PUT', `/api/suppliers/${V}/active`, f.tokens.admin, { isActive: false }, [204]); // E4 reads active suppliers only → no estimate
    const o = await f.manualOrder(await f.meal('مختلط FIX6', [[Q, 10]], { yieldServings: 10 }), 10);
    await f.produce(o);
    const mc = await mealCost(o);
    log(`fix6 6: ${JSON.stringify(line(mc, Q))}`);
    eq(line(mc, Q).valueSource, 'None', '«بلا سعر»'); eq(line(mc, Q).unitValue, null, 'no unit value for an unpriced line');
    eq(line(mc, Q).batchMoney, 15, 'the priced rows only: 5 × 3'); eq(line(mc, Q).batchQuantity, 10, 'all 10 consumed');
  });

  await s.proof(7, 'n2 (best effort): 5 parallel produce + receive pairs on one product → no 500, no deadlock in the API log', async () => {
    const Z = await f.product('تزامن FIX6');
    await f.storeReceipt([[Z, 200, 1]]);
    await f.toKitchen([[Z, 50]]);
    const M = await f.meal('تزامن FIX6', [[Z, 1]], { yieldServings: 10 });
    const orders = [];
    const deliveries = [];
    for (let i = 0; i < 5; i++) {
      orders.push(await f.manualOrder(M, 10));
      deliveries.push(await f.issue(await f.manualRequest([[Z, 5]])));
    }
    const before = API_LOG && existsSync(API_LOG) ? apiLog().length : 0;
    const call = async (label, fn) => { try { await fn(); return `${label} ok`; } catch (e) { return `${label} ${e.message.slice(0, 80)}`; } };
    const results = await Promise.all(orders.flatMap((o, i) => [
      call(`produce${i}`, () => f.produce(o, [204, 409])),
      call(`receive${i}`, () => api('PUT', `/api/kitchen-deliveries/${deliveries[i]}/receive`, km, { lines: null, discrepancyReason: null }, [204, 409])),
    ]));
    log(`fix6 7: ${results.join('; ')}`);
    ok(results.every((r) => r.endsWith(' ok')), 'every call 204 or 409 (no 500)');
    const tail = apiLog().slice(before);
    const deadlocks = (tail.match(/40P01|deadlock detected/g) ?? []).length;
    log(`fix6 7: deadlocks in the API log since the burst: ${deadlocks}`);
    eq(deadlocks, 0, 'no deadlock');
  });

  await s.proof(8, 'n6/W7/W8: a plan dated D+5 gets an issued lot expiring D+2 → stays AwaitingMaterials; the warning is in the API log once, not again on the next pass', async () => {
    const T = await f.product('صلاحية FIX6', { tracked: true });
    await f.storeReceipt([[T, 10, 4, `KPF6-A-${f.tag}`, dayOffset(2)]]); // Inventory issues this one first (earliest expiry as of today)
    await f.storeReceipt([[T, 10, 4, `KPF6-B-${f.tag}`, dayOffset(30)]]);
    const p = await f.plan([[await f.meal('صلاحية FIX6', [[T, 1]], { yieldServings: 10 }), 100]], { planDate: dayOffset(5) });
    const rel = await f.release(p); // the store covers it on D+5 with the B lot → an Initial request for 10
    ok(rel.materialRequestId, 'an Initial request');
    const order = rel.orderIds[0];
    const number = sql1(`select "Number" from kit."ProductionOrders" where "Id"='${order}'`);
    const delivery = await f.issue(rel.materialRequestId);
    eq(sql1(`select string_agg("BatchNumber", ',') from kit."KitchenDeliveryLines" where "DeliveryId"='${delivery}'`), `KPF6-A-${f.tag}`, 'the D+2 lot was sent');
    await f.receive(delivery);
    eq(f.status(order), ORDER.AwaitingMaterials, 'not Ready: the lot expires before the plan date');
    const pattern = `Readiness: order ${number} `;
    await waitFor(() => apiLog().includes(pattern), 'the warning in the API log', 15000);
    const count = () => apiLog().split(pattern).length - 1;
    eq(count(), 1, 'logged once');
    const other = await f.manualOrder(await f.meal('تمرير FIX6', [[T, 1]], { yieldServings: 10 }), 10);
    await api('PUT', `/api/production-orders/${other}/cancel`, km, undefined, [204]); // another readiness pass for the kitchen
    eq(count(), 1, 'deduplicated on the next pass');
    const lineText = apiLog().split('\n').find((l) => l.includes(pattern));
    log(`fix6 8: ${lineText?.trim().slice(0, 220)}`);
  });

  return s.results;
}
