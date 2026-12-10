// MCS (owner 2026-12-09): a recipe scales by the number of meals, never by whole batches; a whole-unit item rounds up; the
// recipe shows the cost of one meal, and a line's cost = that × its meals.   node scripts/kproof/kv2/run.mjs mcs
// Quantities are read back from psql (the line's frozen ingredients), never from the API's echo.
import { suite } from '../proofs/lib.mjs';
import { addDays, api, eq, ok, opening, sql1 } from './kv2lib.mjs';
import { pnkWorld } from './pnk.mjs';
import { group, plainItem, unit } from '../inv3/inv3lib.mjs';

export default async function mcs(admin) {
  const s = suite('kv2-mcs');
  const w = await pnkWorld(admin);
  const { items: i } = w;
  const piece = await unit(admin, 'KPROOF حبة MCS', 'pc', false);
  const egg = await plainItem(admin, `KPROOF MCS بيض ${w.t}`, await group(admin, 'مواد غذائية'), piece);
  await opening(admin, w.main, [[egg, 500, 2]]);

  // a recipe written for a batch of 100 meals: rice 15 kg, oil 2 L, eggs 25
  const mealId = (await api('POST', '/api/kitchen/meals', admin, { nameAr: `KPROOF MCS وجبة دفعة ${w.t}`, categoryId: null, unitLabel: 'وجبة', shelfLife: 6, shelfLifeUnit: 'Hours', description: 'KPROOF MCS' })).id;
  const version = (await api('POST', `/api/kitchen/meals/${mealId}/recipe-versions`, admin, { nameAr: 'وصفة 100', mode: 'PerBatch', yieldServings: 100, copyFromVersionId: null })).id;
  for (const [item, qty] of [[i.rice, 15], [i.oil, 2], [egg, 25]]) await api('POST', `/api/kitchen/recipe-versions/${version}/ingredients`, admin, { itemId: item, uomId: null, qty, notes: null });
  await api('POST', `/api/kitchen/recipe-versions/${version}/activate`, admin, {});
  const newLine = (servings) => api('POST', '/api/kitchen/production-lines', admin, {
    mealId, servings, plannedDate: addDays(1), recipeVersionId: null, sponsorSupplierId: null, fundId: w.general, warehouseId: w.main, nameAr: null,
  }).then((r) => r.id ?? r);

  await s.proof('MCS.1', 'the recipe shows the cost of one meal and of one batch (the default kitchen warehouse\'s price)', async () => {
    // KLF: price against the main warehouse (rice 30, oil 70, eggs 2): make it the default for this read, then put the old one back
    const row = (wh) => sql1(`select "Id" from kit."KitchenWarehouses" where "WarehouseId"='${wh}'`);
    await api('PUT', `/api/kitchen/warehouses/${row(w.main)}/default`, admin, {});
    try {
      const r = await api('GET', `/api/kitchen/recipe-versions/${version}`, admin);
      const rice = r.ingredients.find((x) => x.itemId === i.rice);
      eq(Number(rice.perServingStockQty), 0.15, 'rice per meal = 15 ÷ 100');
      eq(r.unpricedCount, 0, 'every ingredient priced');
      eq(Number(r.costPerServing), 6.4, 'cost per meal = 0.15 × 30 + 0.02 × 70 + 0.25 × 2');
      eq(Number(r.costPerBatch), 640, 'cost per batch = cost per meal × 100');
    } finally {
      await api('PUT', `/api/kitchen/warehouses/${row(w.store)}/default`, admin, {});
    }
  });

  await s.proof('MCS.2', '130 meals from a 100-meal recipe take 1.3 × the recipe (not 2 batches); eggs 32.5 round up to 33', async () => {
    const p = await api('GET', `/api/kitchen/production-lines/preview?mealId=${mealId}&servings=130&warehouseId=${w.main}`, admin);
    eq(Number(p.items.find((x) => x.itemId === i.rice).needed), 19.5, 'preview rice 15 × 1.3');
    eq(Number(p.items.find((x) => x.itemId === egg).needed), 33, 'preview eggs 32.5 → 33');
    const id = await newLine(130);
    const m = await api('GET', `/api/kitchen/production-lines/${id}/materials`, admin);
    eq(Number(m.items.find((x) => x.itemId === i.rice).needed), 19.5, 'Draft materials rice 19.5');
    await api('POST', `/api/kitchen/production-lines/${id}/activate`, admin, {});
    const q = (item) => Number(sql1(`select "PlannedTotal" from kit."ProductionLineIngredients" where "LineId"='${id}' and "ItemId"='${item}'`));
    eq(q(i.rice), 19.5, 'approved rice 19.500');
    eq(q(i.oil), 2.6, 'approved oil 2.600');
    eq(q(egg), 33, 'approved eggs 33');
    // estimated cost = Σ approved qty × the main warehouse's rate (rice 30, oil 70, eggs 2)
    eq(Number(sql1(`select "EstCost" from kit."ProductionLines" where "Id"='${id}'`)), 19.5 * 30 + 2.6 * 70 + 33 * 2, 'line cost follows the meals');
  });

  await s.proof('MCS.3', 'the line\'s cost per meal equals the recipe\'s (no whole-unit item) at the same prices', async () => {
    const p = await api('GET', `/api/kitchen/production-lines/preview?mealId=${w.meals.riceChicken.id}&servings=37&warehouseId=${w.main}`, admin);
    const one = await api('GET', `/api/kitchen/production-lines/preview?mealId=${w.meals.riceChicken.id}&servings=1&warehouseId=${w.main}`, admin);
    ok(Math.abs(Number(p.estimatedTotal) - 37 * Number(one.estimatedTotal)) < 0.05, `37 meals = 37 × one meal (${p.estimatedTotal} vs ${one.estimatedTotal})`);
  });

  await s.proof('MCS.4', 'a pinch never rounds away: 0.0004 per meal for 1 meal is 0.001', async () => {
    const meal = (await api('POST', '/api/kitchen/meals', admin, { nameAr: `KPROOF MCS رشة ${w.t}`, categoryId: null, unitLabel: 'وجبة', shelfLife: 6, shelfLifeUnit: 'Hours', description: 'KPROOF MCS' })).id;
    const v = (await api('POST', `/api/kitchen/meals/${meal}/recipe-versions`, admin, { nameAr: 'رشة', mode: 'PerMeal', yieldServings: 1, copyFromVersionId: null })).id;
    await api('POST', `/api/kitchen/recipe-versions/${v}/ingredients`, admin, { itemId: i.onion, uomId: null, qty: 0.0004, notes: null });
    await api('POST', `/api/kitchen/recipe-versions/${v}/activate`, admin, {});
    const p = await api('GET', `/api/kitchen/production-lines/preview?mealId=${meal}&servings=1&warehouseId=${w.main}`, admin);
    eq(Number(p.items[0].needed), 0.001, 'smallest stock quantity');
  });
  return s.results;
}
