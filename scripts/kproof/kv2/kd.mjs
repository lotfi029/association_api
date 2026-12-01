// KD (the kitchen as an independent department): materials before approval, auto supply at approval, the two-step
// kitchen PO, receiving at the kitchen, price overrides + the cost sheet, the fund and the timeline.
//   node scripts/kproof/kv2/run.mjs kd
import { suite, userToken } from '../proofs/lib.mjs';
import { roleOnlyUser } from '../inv3/inv3lib.mjs';
import { waitFor } from '../proofs/lib.mjs';
import { acceptanceMeals, addDays, api, eq, expectError, log, ok, opening, world } from './kv2lib.mjs';

const near = (a, b) => Math.abs(Number(a) - Number(b)) < 0.001;
const n = (x) => Number(x).toFixed(3);
const BASE = process.env.AMS_API_URL ?? 'http://localhost:5280';

export async function kdRequest(admin, w, m, servings, note) {
  return (await api('POST', '/api/kitchen/production-requests', admin, {
    kitchenId: w.kitchenId, seasonId: null, sponsorSupplierId: null, requestedOn: null, periodFrom: null, periodTo: null, responsibleEmployeeId: null, notes: note,
    lines: [{ mealId: m.riceChicken.id, servings, plannedDate: addDays(1), sponsorSupplierId: null, operationalPlanId: null, recipeVersionId: null }],
  })).id;
}

export default async function kd(admin) {
  const s = suite('kv2-kd');
  const w = await world(admin);
  const m = await acceptanceMeals(admin, w);
  const i = w.items;
  // 4000 servings of rice + chicken: rice 600 (store 80, main 520), chicken 1000 (main 800, buy 200), oil 80 (store 30,
  // main 50), onion 120 (store 100, main 20).
  const q = await kdRequest(admin, w, m, 4000, 'KPROOF KD materials');

  await s.proof('KD.1', 'materials on a Draft request: store first, then warehouses largest first, the rest to buy; priced; money hidden from a Cook', async () => {
    const r = await api('GET', `/api/kitchen/production-requests/${q}/materials`, admin);
    const row = (id) => r.items.find((x) => x.itemId === id);
    for (const x of r.items) log(`  ${x.itemNameAr}: need ${x.needed} store ${x.fromStore} wh ${x.fromWarehouses} buy ${x.toBuy} @${x.unitPrice} (${x.priceSource})`);
    ok(r.hasDraftLines, 'draft lines counted');
    eq(r.storeWarehouseId, w.store, 'the kitchen store');
    const rice = row(i.rice), chicken = row(i.chicken), oil = row(i.oil), onion = row(i.onion);
    ok(near(rice.needed, 600) && near(rice.fromStore, 80) && near(rice.fromWarehouses, 520) && near(rice.toBuy, 0), 'rice split');
    ok(near(chicken.needed, 1000) && near(chicken.fromStore, 0) && near(chicken.fromWarehouses, 800) && near(chicken.toBuy, 200), 'chicken split');
    ok(near(oil.fromStore, 30) && near(oil.fromWarehouses, 50), 'oil split');
    ok(near(onion.fromStore, 100) && near(onion.fromWarehouses, 20), 'onion split');
    ok(chicken.warehouses.length === 1 && chicken.warehouses[0].warehouseId === w.main && near(chicken.warehouses[0].take, 800), 'per-warehouse take');
    eq(`${rice.priceSource} ${rice.unitPrice}`, 'Stock 30', 'stock rate');
    ok(near(chicken.toBuyValue, 200 * 120), 'value to buy');
    ok(near(r.totalValue, r.items.reduce((a, x) => a + Number(x.value ?? 0), 0)), 'total = sum of values');
    const cook = await roleOnlyUser(admin, 'Cook', 'kdcook');
    await api('POST', `/api/kitchens/${w.kitchenId}/staff`, admin, { employeeId: cook.id }, [204, 409]);
    const t = await userToken(admin, cook);
    const c = await api('GET', `/api/kitchen/production-requests/${q}/materials`, t);
    ok(c.totalValue === null && c.toBuyValue === null && c.items.every((x) => x.unitPrice === null && x.value === null && x.toBuyValue === null), 'Cook: no money');
    ok(near(c.items.find((x) => x.itemId === i.chicken).toBuy, 200), 'Cook: quantities kept');
    const other = await roleOnlyUser(admin, 'Cook', 'kdcook2');
    const out = await fetch(`${process.env.AMS_API_URL ?? 'http://localhost:5280'}/api/kitchen/production-requests/${q}/materials`, { headers: { Authorization: `Bearer ${await userToken(admin, other)}` } });
    eq(out.status, 404, 'Cook of another kitchen');
  });

  // KD-2: a second main warehouse holds 300 chicken. Request 4600 rice-chicken (rice 690, chicken 1150, oil 92, onion 138) and
  // 1000 lentil soup (lentils 80, onion 20, oil 10). Store first (rice 80, oil 30, onion 100 to the first line), then the
  // warehouses largest first: chicken main 800 + second 300, buy 50.
  const wh2 = (await api('POST', '/api/inventory/warehouses', admin, {
    code: `KD2-${w.t}`, nameAr: `KPROOF مخزن ثان KD ${w.t}`, warehouseType: 'Main', address: null, notes: 'KPROOF KD', kitchenId: null,
  })).id;
  await opening(admin, wh2, [[i.chicken, 300, 120]]);
  const q2 = (await api('POST', '/api/kitchen/production-requests', admin, {
    kitchenId: w.kitchenId, seasonId: null, sponsorSupplierId: null, requestedOn: null, periodFrom: null, periodTo: null, responsibleEmployeeId: null, notes: 'KPROOF KD supply',
    lines: [
      { mealId: m.riceChicken.id, servings: 4600, plannedDate: addDays(3), sponsorSupplierId: null, operationalPlanId: null, recipeVersionId: null },
      { mealId: m.lentilSoup.id, servings: 1000, plannedDate: addDays(3), sponsorSupplierId: null, operationalPlanId: null, recipeVersionId: null },
    ],
  })).id;
  const reqLines = (await api('GET', `/api/kitchen/production-requests/${q2}`, admin)).lines;
  const l1 = reqLines.find((l) => l.mealId === m.riceChicken.id).id, l2 = reqLines.find((l) => l.mealId === m.lentilSoup.id).id;
  const kmrs = async () => [
    ...(await api('GET', `/api/kitchen/material-requests?lineId=${l1}`, admin)),
    ...(await api('GET', `/api/kitchen/material-requests?lineId=${l2}`, admin)),
  ];
  const row = (k, item) => k.lines.find((x) => x.itemId === item);
  let all;

  await s.proof('KD.2', 'approval requests the supply: one transfer per warehouse (shared by the lines), one draft PO for the request, delivered to the kitchen store', async () => {
    await api('POST', `/api/kitchen/production-requests/${q2}/approve`, admin, {});
    all = await kmrs();
    for (const k of all) log(`  ${k.number} line ${k.lineNumber} from ${k.sourceWarehouseId === w.main ? 'main' : k.sourceWarehouseId === wh2 ? 'second' : 'store'} ${k.status} ST ${k.transferDocumentNumber} PO ${k.purchaseOrderId ? 'yes' : '-'}: ${k.lines.map((x) => `${n(x.transferQty)}+${n(x.purchaseQty)}`).join(', ')}`);
    eq(all.length, 3, 'requests: line 1 × (main, second) + line 2 × main');
    ok(all.every((k) => k.status === 'Submitted'), 'all submitted');
    const main1 = all.find((k) => k.lineId === l1 && k.sourceWarehouseId === w.main);
    const sec1 = all.find((k) => k.lineId === l1 && k.sourceWarehouseId === wh2);
    const main2 = all.find((k) => k.lineId === l2 && k.sourceWarehouseId === w.main);
    ok(main1 && sec1 && main2, 'the three requests');
    eq(main1.transferDocumentId, main2.transferDocumentId, 'one main transfer shared by both lines');
    ok(sec1.transferDocumentId && sec1.transferDocumentId !== main1.transferDocumentId, 'the second warehouse has its own transfer');
    eq(`${n(row(main1, i.rice).transferQty)}|${n(row(main1, i.chicken).transferQty)}|${n(row(main1, i.chicken).purchaseQty)}|${n(row(main1, i.oil).transferQty)}|${n(row(main1, i.onion).transferQty)}`,
      '610.000|800.000|50.000|62.000|38.000', 'line 1 from main (+ the purchase)');
    eq(n(row(sec1, i.chicken).transferQty), '300.000', 'line 1 from the second warehouse');
    eq(`${n(row(main2, i.lentils).transferQty)}|${n(row(main2, i.onion).transferQty)}|${n(row(main2, i.oil).transferQty)}`, '80.000|20.000|10.000', 'line 2 from main');
    const st = await api('GET', `/api/inventory/documents/${main1.transferDocumentId}`, admin);
    eq(`${st.header.status}|${st.lines.length}`, 'Draft|7', 'main transfer Draft with 7 lines');
    ok(!sec1.purchaseOrderId && !main2.purchaseOrderId && main1.purchaseOrderId, 'the purchase sits on line 1\'s first request');
    const po = await waitFor(async () => {
      const r = await fetch(`${BASE}/api/inventory/purchase-orders/${main1.purchaseOrderId}`, { headers: { Authorization: `Bearer ${admin}` } });
      return r.status === 200 ? r.json() : null;
    }, 'the request PO');
    log(`  ${po.number} ${po.status} ${po.source} → store; ${po.lines.map((l) => `${n(l.quantity)} @ ${l.estimatedUnitCost}`).join(', ')}`);
    eq(`${po.status}|${po.source}|${po.warehouseId}|${po.lines.length}|${n(po.lines[0].quantity)}`, `Draft|KitchenRequest|${w.store}|1|50.000`, 'one draft PO for the request');
    const again = await api('GET', `/api/kitchen/production-requests/${q2}/materials`, admin);
    ok(again.items.every((x) => near(x.fromWarehouses, 0) && near(x.toBuy, 0)), 'nothing left to request after approval');
  });

  await s.proof('KD.2b', 'a cancelled request leaves the shared transfer to its sibling; on receipt its rows go to the kitchen\'s shared stock; ?supply=false approves with no supply', async () => {
    const main1 = all.find((k) => k.lineId === l1 && k.sourceWarehouseId === w.main);
    const main2 = all.find((k) => k.lineId === l2 && k.sourceWarehouseId === w.main);
    await api('POST', `/api/kitchen/material-requests/${main2.id}/cancel`, admin, { reason: 'KPROOF KD' }, [200, 204]);
    eq((await api('GET', `/api/kitchen/material-requests/${main2.id}`, admin)).status, 'Cancelled', 'line 2 request cancelled');
    eq((await api('GET', `/api/inventory/documents/${main1.transferDocumentId}`, admin)).header.status, 'Draft', 'the shared transfer stays');
    await api('POST', `/api/inventory/stock-transfers/${main1.transferDocumentId}/dispatch`, admin, {});
    await api('POST', `/api/kitchen/transfers/${main1.transferDocumentId}/receive`, admin, { lines: null, shortfallReason: null });
    const m1 = await api('GET', `/api/kitchen/material-requests/${main1.id}`, admin);
    eq(`${n(row(m1, i.rice).receivedQty)}|${n(row(m1, i.chicken).receivedQty)}`, '610.000|800.000', 'line 1 received its rows');
    eq(m1.status, 'PartiallyFulfilled', 'line 1 waits for the purchase');
    const store = await api('GET', `/api/kitchen/store?kitchenId=${w.kitchenId}`, admin);
    const lent = store.items.find((x) => x.itemId === i.lentils);
    log(`  store lentils: ${JSON.stringify(lent)}`);
    ok(lent && Number(lent.shared) >= 80, 'line 2\'s lentils are shared stock');
    const q3 = await kdRequest(admin, w, m, 10, 'KPROOF KD no supply');
    await api('POST', `/api/kitchen/production-requests/${q3}/approve?supply=false`, admin, {});
    const line3 = (await api('GET', `/api/kitchen/production-requests/${q3}`, admin)).lines[0].id;
    eq((await api('GET', `/api/kitchen/material-requests?lineId=${line3}`, admin)).length, 0, 'no supply when asked not to');
  });

  return s.results;
}
