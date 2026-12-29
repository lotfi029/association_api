// KV2: shared helpers for the Kitchen V2 proofs (scripts/kproof/kv2/run.mjs). Independent of the pre-KV2 kproof fixture.
// Every number a proof asserts is read back from psql (inv.StockBalances, inv.StockLedgerEntries, kit.*), not from the API's
// own echo. Arabic payloads are built here in node (H4). The fixture is the plan's acceptance world (prompt "Acceptance
// numbers"): main warehouse rice 1000 @30, chicken 800 @120, oil 100 @70, onion 200 @15, lentils 300 @45; kitchen store rice 80,
// oil 30, onion 100; meals «أرز بالدجاج» (rice 0.15, chicken 0.25, oil 0.02, onion 0.03 per serving) and «شوربة عدس» (lentils 0.08,
// onion 0.02, oil 0.01) - the meals are added from K4 on.
import { api, sql1, adminToken, fail, log, eq, ok } from '../proofs/lib.mjs';
import { group, plainItem, tag, unit } from '../inv3/inv3lib.mjs';
export { api, sql1, adminToken, fail, log, eq, ok, tag };
export { expectError } from '../proofs/finlib.mjs';

export const today = () => sql1(`select (now() at time zone 'Africa/Cairo')::date`);
export const addDays = (n) => sql1(`select ((now() at time zone 'Africa/Cairo')::date + ${n})`);
export const bal = (item, wh) => sql1(`select coalesce((select "ActualQty"::numeric(18,3) || ' / ' || "StockValue"::numeric(18,2) from inv."StockBalances" where "ItemId"='${item}' and "WarehouseId"='${wh}'), '0.000 / 0.00')`);

const line = (itemId, qty, extra = {}) => ({
  itemId, uomId: null, qty, rate: null, countedQty: null, returnAgainstLineId: null, purchaseOrderLineId: null,
  serialNumbers: null, autoNumber: false, unitIds: null, notes: null, ...extra,
});
const header = (h) => ({
  postingDate: today(), sourceWarehouseId: null, targetWarehouseId: null, receiptKind: null, supplierId: null, issueTo: null,
  familyId: null, beneficiaryId: null, purchaseOrderId: null, reason: null, referenceNumber: null, notes: 'KPROOF KV2', ...h,
});
export const v3 = { line, header };

/** An opening balance submitted into a warehouse: [[itemId, qty, rate], ...]. */
export async function opening(admin, warehouseId, rows) {
  const ob = await api('POST', '/api/inventory/opening-balances', admin, {
    header: header({ targetWarehouseId: warehouseId }), lines: rows.map(([i, q, r]) => line(i, q, { rate: r })),
  });
  await api('POST', `/api/inventory/opening-balances/${ob.id}/submit`, admin, {});
  return ob;
}

/** association_docs#250: whether the API is a Development one, with the /api/kitchen/dev routes. A stack (scripts/kproof/stack) runs as
 *  Production, where they answer 404. An empty transfer is asked for: a route that is there refuses it, and never with that 404. */
export async function hasDevRoutes(admin) {
  const res = await fetch(`${process.env.AMS_API_URL ?? 'http://localhost:5280'}/api/kitchen/dev/line-transfer`, {
    method: 'POST', headers: { Authorization: `Bearer ${admin}`, 'Content-Type': 'application/json' }, body: '{',
  });
  return res.status !== 404;
}

/** The dev stock route (Development only): op, kitchenId, ... */
export const devStock = (admin, body, expected) => api('POST', '/api/kitchen/dev/stock', admin, body, expected);

/** The acceptance world, fresh per run (tagged): items, a main warehouse with stock, a kitchen + its store with stock + an
 *  Active season. */
export async function world(admin) {
  const t = tag();
  const kg = await unit(admin, 'KPROOF-كيلوجرام KV2', 'kg', true);
  const l = await unit(admin, 'KPROOF-لتر KV2', 'L', true);
  const food = await group(admin, 'KPROOF مواد المطبخ KV2');
  const item = (n, u) => plainItem(admin, `KPROOF ${n} ${t}`, food, u, `KV2-${n.length}${t}-${Math.random().toString(36).slice(2, 6)}`);
  const items = {
    rice: await item('أرز', kg), chicken: await item('دجاج', kg), oil: await item('زيت', l), onion: await item('بصل', kg),
    lentils: await item('عدس', kg),
  };
  const main = (await api('POST', '/api/inventory/warehouses', admin, {
    code: `KV2M-${t}`, nameAr: `KPROOF مخزن رئيسي KV2 ${t}`, warehouseType: 'Main', address: null, notes: 'KPROOF KV2', kitchenId: null,
  })).id;
  const kitchenId = (await api('POST', '/api/kitchens', admin, { nameAr: `KPROOF مطبخ KV2 ${t}`, location: null })).id;
  const store = (await api('POST', '/api/inventory/warehouses', admin, {
    code: `KV2S-${t}`, nameAr: `KPROOF مخزن مطبخ KV2 ${t}`, warehouseType: 'Main', address: null, notes: 'KPROOF KV2', kitchenId,
  })).id;
  const season = (await api('POST', '/api/kitchen/seasons', admin, {
    nameAr: `KPROOF موسم KV2 ${t}`, kitchenId, startDate: addDays(-60), endDate: addDays(120),
  })).id;
  await api('POST', `/api/kitchen/seasons/${season}/activate`, admin, {});
  await opening(admin, main, [[items.rice, 1000, 30], [items.chicken, 800, 120], [items.oil, 100, 70], [items.onion, 200, 15], [items.lentils, 300, 45]]);
  await opening(admin, store, [[items.rice, 80, 30], [items.oil, 30, 70], [items.onion, 100, 15]]);
  log(`  world ${t}: kitchen ${kitchenId}, store ${store}, main ${main}, season ${season}`);
  return { t, kitchenId, store, main, season, items, units: { kg, l }, group: food };
}

/** The two acceptance meals, Per Meal recipes, current: «أرز بالدجاج» (rice 0.15, chicken 0.25, oil 0.02, onion 0.03) and «شوربة
 *  عدس» (lentils 0.08, onion 0.02, oil 0.01) - per serving, stock units (kg / L). Shelf life 6 hours. */
export async function acceptanceMeals(admin, w) {
  const meal = async (nameAr, rows) => {
    const id = (await api('POST', '/api/kitchen/meals', admin, { nameAr: `${nameAr} ${w.t}`, categoryId: null, unitLabel: 'وجبة', shelfLife: 6, shelfLifeUnit: 'Hours', description: 'KPROOF KV2' })).id;
    const version = (await api('POST', `/api/kitchen/meals/${id}/recipe-versions`, admin, { nameAr: `وصفة ${nameAr}`, mode: 'PerMeal', yieldServings: 1, copyFromVersionId: null })).id;
    for (const [item, qty] of rows) await api('POST', `/api/kitchen/recipe-versions/${version}/ingredients`, admin, { itemId: item, uomId: null, qty, notes: null });
    await api('POST', `/api/kitchen/recipe-versions/${version}/activate`, admin, {});
    return { id, version };
  };
  const i = w.items;
  return {
    riceChicken: await meal('أرز بالدجاج', [[i.rice, 0.15], [i.chicken, 0.25], [i.oil, 0.02], [i.onion, 0.03]]),
    lentilSoup: await meal('شوربة عدس', [[i.lentils, 0.08], [i.onion, 0.02], [i.oil, 0.01]]),
  };
}

/** FIX-K5: the delete token is required - an execute sends the preview's (`GET <path>/delete-preview`). */
export const previewToken = async (admin, path) => (await api('GET', `${path}/delete-preview`, admin)).token;

// NOAPP: a kitchen-raised PO is sent in one step by whoever may manage purchase orders (the old kitchen and finance
// approvals are gone). The name is kept for the older runners.
export async function kitchenApproveAndSend(admin, poId) {
  await api('PUT', `/api/inventory/purchase-orders/${poId}/send`, admin, {}, [200, 204]);
}
