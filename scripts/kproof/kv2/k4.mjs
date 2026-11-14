// KV2-K4 proofs - masters: meal categories, meals (no sponsor), recipe versions (per meal / per batch, units, freeze, current),
// destinations, the kitchen ↔ store link, season description + cancel.
import { suite } from '../proofs/lib.mjs';
import { conversion, unit } from '../inv3/inv3lib.mjs';
import { acceptanceMeals, addDays, api, eq, expectError, log, ok, sql1, world } from './kv2lib.mjs';

export default async function k4(admin) {
  const s = suite('kv2-k4');
  const w = await world(admin);
  let mealId;
  let v1;

  await s.proof('K4.1', 'meal category: create, list, rename; a duplicate name is 409 Master.NameTaken', async () => {
    const name = `KPROOF أطباق رئيسية ${w.t}`;
    const id = (await api('POST', '/api/kitchen/meal-categories', admin, { nameAr: name })).id;
    await expectError('POST', '/api/kitchen/meal-categories', admin, { nameAr: name }, 409, 'Master.NameTaken');
    await api('PUT', `/api/kitchen/meal-categories/${id}`, admin, { nameAr: `${name} *` });
    const list = await api('GET', '/api/kitchen/meal-categories', admin);
    ok(list.some((c) => c.id === id && c.nameAr === `${name} *`), 'renamed category listed');
    w.category = id;
  });

  await s.proof('K4.2', 'meal: MEAL_ code, category, unit, shelf life in days stored as hours; no sponsor field anywhere (D2)', async () => {
    mealId = (await api('POST', '/api/kitchen/meals', admin, { nameAr: `KPROOF مكرونة ${w.t}`, categoryId: w.category, unitLabel: 'علبة', shelfLife: 2, shelfLifeUnit: 'Days', description: 'KPROOF' })).id;
    const d = await api('GET', `/api/kitchen/meals/${mealId}`, admin);
    log(`  ${d.meal.code} ${d.meal.nameAr}: ${d.meal.shelfLife} ${d.meal.shelfLifeUnit} = ${d.meal.shelfLifeHours} h, unit ${d.meal.unitLabel}, current ${d.meal.currentVersionId}`);
    ok(/^MEAL_\d{4,}$/.test(d.meal.code), `code ${d.meal.code}`);
    eq(`${d.meal.shelfLifeHours}|${d.meal.unitLabel}|${d.meal.categoryNameAr !== null}`, '48|علبة|true', 'meal');
    ok(!JSON.stringify(d).toLowerCase().includes('sponsor'), 'no sponsor on the meal');
    eq(sql1(`select count(*) from information_schema.columns where table_schema='kit' and table_name='Meals' and column_name='SponsorSupplierId'`), '0', 'column dropped');
  });

  await s.proof('K4.3', 'recipe version Per Meal: RCP_ code, version 1, ingredients in stock units + a 150 g line through a V3 conversion', async () => {
    v1 = (await api('POST', `/api/kitchen/meals/${mealId}/recipe-versions`, admin, { nameAr: 'وصفة 1', mode: 'PerMeal', yieldServings: 1, copyFromVersionId: null })).id;
    const g = await unit(admin, 'KPROOF-جرام KV2', 'g', true);
    await conversion(admin, g, w.units.kg, 0.001);
    await api('POST', `/api/kitchen/recipe-versions/${v1}/ingredients`, admin, { itemId: w.items.rice, uomId: g, qty: 150, notes: null });
    await api('POST', `/api/kitchen/recipe-versions/${v1}/ingredients`, admin, { itemId: w.items.chicken, uomId: null, qty: 0.25, notes: null });
    await expectError('POST', `/api/kitchen/recipe-versions/${v1}/ingredients`, admin, { itemId: w.items.chicken, uomId: null, qty: 1, notes: null }, 409, 'Recipe.DuplicateIngredient');
    const d = await api('GET', `/api/kitchen/recipe-versions/${v1}`, admin);
    const rice = d.ingredients.find((i) => i.itemId === w.items.rice);
    log(`  ${d.version.code} v${d.version.version} ${d.version.mode}: rice ${rice.qty} g × ${rice.conversionFactor} = ${rice.stockQty} kg, per serving ${rice.perServingStockQty}`);
    ok(/^RCP_\d{4,}$/.test(d.version.code), `code ${d.version.code}`);
    eq(`${d.version.version}|${rice.stockQty}|${rice.perServingStockQty}`, '1|0.15|0.15', 'rice line');
  });

  await s.proof('K4.4', 'activate makes it current; a version with no ingredients is refused (409 Recipe.NoIngredients)', async () => {
    await api('POST', `/api/kitchen/recipe-versions/${v1}/activate`, admin, {});
    const empty = (await api('POST', `/api/kitchen/meals/${mealId}/recipe-versions`, admin, { nameAr: 'فارغة', mode: 'PerMeal', yieldServings: 1, copyFromVersionId: null })).id;
    await expectError('POST', `/api/kitchen/recipe-versions/${empty}/activate`, admin, {}, 409, 'Recipe.NoIngredients');
    const d = await api('GET', `/api/kitchen/meals/${mealId}`, admin);
    eq(`${d.meal.currentVersionId}|${d.versions.length}`, `${v1}|2`, 'current version');
  });

  await s.proof('K4.5', 'Per Batch: qty per batch of 50 → the per-serving figure is qty ÷ 50', async () => {
    const v = (await api('POST', `/api/kitchen/meals/${mealId}/recipe-versions`, admin, { nameAr: 'بالدفعة', mode: 'PerBatch', yieldServings: 50, copyFromVersionId: null })).id;
    await api('POST', `/api/kitchen/recipe-versions/${v}/ingredients`, admin, { itemId: w.items.chicken, uomId: null, qty: 12.5, notes: null });
    const d = await api('GET', `/api/kitchen/recipe-versions/${v}`, admin);
    log(`  ${d.version.code} PerBatch yield ${d.version.yieldServings}: chicken ${d.ingredients[0].stockQty} per batch = ${d.ingredients[0].perServingStockQty} per serving`);
    eq(`${d.version.mode}|${d.ingredients[0].perServingStockQty}`, 'PerBatch|0.25', 'per serving');
  });

  await s.proof('K4.6', 'freeze: a frozen version refuses edits (409 Recipe.Frozen); a copy is a new, editable version (RC-4)', async () => {
    await api('POST', `/api/kitchen/recipe-versions/${v1}/freeze`, admin, {});
    await expectError('POST', `/api/kitchen/recipe-versions/${v1}/ingredients`, admin, { itemId: w.items.oil, uomId: null, qty: 0.02, notes: null }, 409, 'Recipe.Frozen');
    await expectError('PUT', `/api/kitchen/recipe-versions/${v1}`, admin, { nameAr: 'x', mode: 'PerMeal', yieldServings: 1 }, 409, 'Recipe.Frozen');
    const copy = (await api('POST', `/api/kitchen/meals/${mealId}/recipe-versions`, admin, { nameAr: 'وصفة 2', mode: 'PerMeal', yieldServings: 1, copyFromVersionId: v1 })).id;
    await api('POST', `/api/kitchen/recipe-versions/${copy}/ingredients`, admin, { itemId: w.items.oil, uomId: null, qty: 0.02, notes: null });
    const d = await api('GET', `/api/kitchen/recipe-versions/${copy}`, admin);
    log(`  copy ${d.version.code} v${d.version.version}: ${d.ingredients.length} ingredients, frozen ${d.version.isFrozen}`);
    eq(`${d.ingredients.length}|${d.version.isFrozen}|${d.version.version}`, '3|false|4', 'copy');
  });

  await s.proof('K4.7', 'destinations: create, update, deactivate; an unknown type is 400', async () => {
    const id = (await api('POST', '/api/kitchen/destinations', admin, { type: 'School', nameAr: `KPROOF مدرسة ${w.t}`, address: 'القاهرة', contact: '010' })).id;
    await api('PUT', `/api/kitchen/destinations/${id}`, admin, { type: 'Hospital', nameAr: `KPROOF مستشفى ${w.t}`, address: null, contact: null });
    await api('PUT', `/api/kitchen/destinations/${id}/active`, admin, { isActive: false });
    await expectError('POST', '/api/kitchen/destinations', admin, { type: 'Mall', nameAr: 'x', address: null, contact: null }, 400, 'Validation.General');
    const all = await api('GET', '/api/kitchen/destinations?includeInactive=true', admin);
    const row = all.find((d) => d.id === id);
    eq(`${row.type}|${row.isActive}`, 'Hospital|false', 'destination');
  });

  await s.proof('K4.8', 'the kitchen ↔ store link: one store, RequireReceiving forced; a second store or turning receiving off is 409', async () => {
    const link = await api('GET', `/api/kitchens/${w.kitchenId}/store`, admin);
    log(`  store ${link.storeCode} active ${link.storeIsActive}, requireReceiving ${link.requireReceiving}`);
    eq(`${link.storeWarehouseId}|${link.requireReceiving}`, `${w.store}|true`, 'link');
    await expectError('POST', '/api/inventory/warehouses', admin, { code: `KV2S2-${w.t}`, nameAr: `KPROOF مخزن ثان ${w.t}`, warehouseType: 'Main', address: null, notes: null, kitchenId: w.kitchenId }, 409, 'Warehouse.KitchenStoreExists');
    await expectError('PUT', `/api/inventory/warehouses/${w.store}/require-receiving`, admin, { requireReceiving: false }, 409, 'Warehouse.KitchenStoreRequiresReceiving');
  });

  await s.proof('K4.9', 'season: description round-trips; a season with no production is cancelled (SE-6) and can\'t be activated', async () => {
    const id = (await api('POST', '/api/kitchen/seasons', admin, { nameAr: `KPROOF موسم ملغى ${w.t}`, kitchenId: w.kitchenId, startDate: addDays(200), endDate: addDays(260), description: 'وصف الموسم' })).id;
    const d = await api('GET', `/api/kitchen/seasons/${id}`, admin);
    eq(d.description, 'وصف الموسم', 'description');
    await expectError('POST', `/api/kitchen/seasons/${id}/cancel`, admin, { reason: '' }, 400, 'Validation.General');
    await api('POST', `/api/kitchen/seasons/${id}/cancel`, admin, { reason: 'KPROOF لم يبدأ' });
    eq((await api('GET', `/api/kitchen/seasons/${id}`, admin)).status, 'Cancelled', 'status');
    await expectError('POST', `/api/kitchen/seasons/${id}/activate`, admin, {}, 409, 'Season.Closed');
  });

  await s.proof('K4.10', 'the acceptance meals (fixture for K5+): two current Per Meal recipes', async () => {
    const m = await acceptanceMeals(admin, w);
    const d = await api('GET', `/api/kitchen/recipe-versions/${m.riceChicken.version}`, admin);
    log(`  «أرز بالدجاج» ${d.version.code}: ${d.ingredients.map((i) => `${i.itemNameAr.split(' ')[1]} ${i.perServingStockQty}`).join(', ')}`);
    eq(d.ingredients.map((i) => i.perServingStockQty).sort().join(','), '0.02,0.03,0.15,0.25', 'per serving');
  });

  return s.results;
}
