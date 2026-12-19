// Linux cloud container only. Not for local Windows.
//
// CLOUD-0A: minimum KPROOF master data for the DS/KW/KS/SE/MC sessions, created through the API
// (never SQL), each item only if missing, from the UTF-8 JSON files next to this script. Then the
// Storekeeper logs in again and its own /mine warehouse scope is checked. Needs the users from
// seed-users.mjs. One node process holds every token.
// The KPROOF kitchen and the kitchen-staff scopes are gone: PNK removed kitchens (`/api/kitchens`) and KST kitchen staff.

import {
  call, fail, findEmployee, getOrCreate, log, login, loginAdmin, readKproof, requireEnv, run,
} from '../lib/ams-client.mjs';

run(async () => {
  const token = await loginAdmin();
  const all = '?includeInactive=true';

  // Warehouse. D12: a warehouse needs a category - the seeded general one («عام», isGeneral), never a new one.
  const categories = await call('GET', `/api/inventory/warehouse-categories${all}`, { token });
  const general = categories.find((c) => c.isGeneral) ?? fail('no general warehouse category («عام») - the Inventory seeder did not run');
  const warehouseIds = {};
  for (const w of readKproof('warehouses.json')) {
    warehouseIds[w.code] = await getOrCreate(token, `warehouse ${w.code}`,
      `/api/inventory/warehouses${all}`, (x) => x.code === w.code, '/api/inventory/warehouses', { ...w, categoryId: general.id });
  }

  // Suppliers
  for (const s of readKproof('suppliers.json')) {
    await getOrCreate(token, `supplier ${s.nameAr} (${s.supplierType})`,
      `/api/suppliers${all}`, (x) => x.nameAr === s.nameAr, '/api/suppliers', s);
  }

  // Categories + units
  const categoryIds = {};
  for (const c of readKproof('categories.json')) {
    // KV2-K2 (E4): V3 item groups (INV3 removed /api/inventory/categories).
    categoryIds[c.key] = await getOrCreate(token, `item group ${c.nameAr}`,
      `/api/inventory/item-groups${all}`, (x) => x.nameAr === c.nameAr, '/api/inventory/item-groups',
      { nameAr: c.nameAr, parentId: null });
  }
  const unitIds = {};
  for (const u of readKproof('units.json')) {
    unitIds[u.key] = await getOrCreate(token, `unit ${u.nameAr}`,
      `/api/inventory/uoms${all}`, (x) => x.nameAr === u.nameAr, '/api/inventory/uoms',
      { nameAr: u.nameAr, symbol: u.symbol, allowsFractions: u.allowsFractions });
  }

  // Products
  const productIds = {};
  for (const p of readKproof('products.json')) {
    // KV2-K2 (E4): V3 items (code = the old SKU; V3 has no batch tracking or shelf life on raw items, D12).
    productIds[p.sku] = await getOrCreate(token, `item ${p.sku} ${p.nameAr}`,
      `/api/inventory/items${all}&kind=Stock`, (x) => x.code === p.sku, '/api/inventory/items', {
        code: p.sku,
        nameAr: p.nameAr,
        itemGroupId: categoryIds[p.category] ?? fail(`unknown category key ${p.category}`),
        stockUomId: unitIds[p.unit] ?? fail(`unknown unit key ${p.unit}`),
        isTemplate: false,
        attributeIds: null,
        description: 'CLOUD-0A test item',
      });
  }

  // Meal + recipe (KV2-K4, D-11): /api/kitchen/meals + a Per Batch recipe version (yield = the meal's yieldServings,
  // quantityPerYield = the per-batch quantity), made current. Find-or-create by meal name; a meal that already has a current
  // version is left alone.
  for (const m of readKproof('meals.json')) {
    const mealId = await getOrCreate(token, `meal ${m.nameAr}`,
      `/api/kitchen/meals${all}`, (x) => x.nameAr === m.nameAr, '/api/kitchen/meals',
      { nameAr: m.nameAr, categoryId: null, unitLabel: 'وجبة', shelfLife: m.shelfLifeHours, shelfLifeUnit: 'Hours', description: 'CLOUD-0A test meal' });
    const detail = await call('GET', `/api/kitchen/meals/${mealId}`, { token });
    if (detail.meal.currentVersionId) {
      log(`exists  recipe ${detail.meal.currentVersionCode} of ${m.nameAr}`);
      continue;
    }
    const version = await call('POST', `/api/kitchen/meals/${mealId}/recipe-versions`, {
      token, body: { nameAr: `وصفة ${m.nameAr}`, mode: 'PerBatch', yieldServings: m.yieldServings, copyFromVersionId: null },
    });
    for (const ing of m.ingredients) {
      const itemId = productIds[ing.sku] ?? fail(`unknown ingredient sku ${ing.sku}`);
      await call('POST', `/api/kitchen/recipe-versions/${version.id}/ingredients`, {
        token, body: { itemId, uomId: null, qty: ing.quantityPerYield, notes: null },
      });
    }
    await call('POST', `/api/kitchen/recipe-versions/${version.id}/activate`, { token });
    log(`created recipe (${m.ingredients.length} ingredients) for ${m.nameAr}`);
  }

  const users = readKproof('users.json').users;
  const userFor = (role) => users.find((u) => u.role === role) ?? fail(`no KPROOF user for role ${role}`);
  const scopes = readKproof('scopes.json');
  const scoped = [];

  for (const s of scopes.warehouseKeepers) {
    const user = userFor(s.role);
    const employee = await findEmployee(token, user) ?? fail(`${user.userName} missing - run cloud-seed-users.sh first`);
    const warehouseId = warehouseIds[s.warehouseCode];
    // KL-A6: warehouse keepers were removed - every holder of an inventory permission sees every warehouse.
    void employee;
    scoped.push({ user, path: '/api/inventory/warehouses/mine', key: 'warehouses', id: warehouseId });
  }

  // Fresh logins after the scope assignments, then each user's own scope read.
  const test = requireEnv('AMS_TEST_PASSWORD');
  for (const s of scoped) {
    const res = await login(s.user.userName, test);
    if (res.status !== 200 || res.data.mustChangePassword) fail(`${s.user.userName}: re-login failed (${res.status})`);
    const mine = await call('GET', s.path, { token: res.data.accessToken });
    if (!mine[s.key].some((x) => x.id === s.id)) fail(`${s.user.userName}: ${s.path} does not include the KPROOF scope`);
    log(`scope ok ${s.user.userName} (${s.path})`);
  }
});
