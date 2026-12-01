// KD (the kitchen as an independent department): materials before approval, auto supply at approval, the two-step
// kitchen PO, receiving at the kitchen, price overrides + the cost sheet, the fund and the timeline.
//   node scripts/kproof/kv2/run.mjs kd
import { suite, userToken } from '../proofs/lib.mjs';
import { roleOnlyUser } from '../inv3/inv3lib.mjs';
import { acceptanceMeals, addDays, api, eq, log, ok, world } from './kv2lib.mjs';

const near = (a, b) => Math.abs(Number(a) - Number(b)) < 0.001;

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

  return s.results;
}
