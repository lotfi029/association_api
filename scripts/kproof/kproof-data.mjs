// Linux cloud container only. Not for local Windows.
//
// CLOUD-0A: minimum KPROOF master data for the DS/KW/KS/SE/MC sessions, created through the API
// (never SQL), each item only if missing, from the UTF-8 JSON files next to this script. Then the
// scopes: Storekeeper -> KPROOF warehouse keeper, KitchenManager + Cook -> KPROOF kitchen staff;
// those three log in again afterwards and their own /mine scope is checked. Needs the users from
// seed-users.mjs. One node process holds every token.

import {
  call, fail, findEmployee, getOrCreate, log, login, loginAdmin, readKproof, requireEnv, run,
} from '../lib/ams-client.mjs';

run(async () => {
  const token = await loginAdmin();
  const all = '?includeInactive=true';

  // Warehouse + kitchen
  const warehouseIds = {};
  for (const w of readKproof('warehouses.json')) {
    warehouseIds[w.code] = await getOrCreate(token, `warehouse ${w.code}`,
      `/api/inventory/warehouses${all}`, (x) => x.code === w.code, '/api/inventory/warehouses', w);
  }
  const kitchenIds = {};
  for (const k of readKproof('kitchens.json')) {
    kitchenIds[k.nameAr] = await getOrCreate(token, `kitchen ${k.nameAr}`,
      `/api/kitchens${all}`, (x) => x.nameAr === k.nameAr, '/api/kitchens', k);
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
    const keepers = await call('GET', `/api/inventory/warehouses/${warehouseId}/keepers`, { token });
    if (keepers.some((k) => k.employeeId === employee.id)) {
      log(`exists  keeper ${user.userName} -> ${s.warehouseCode}`);
    } else {
      await call('POST', `/api/inventory/warehouses/${warehouseId}/keepers`, { token, body: { employeeId: employee.id } });
      log(`assigned keeper ${user.userName} -> ${s.warehouseCode}`);
    }
    scoped.push({ user, path: '/api/inventory/warehouses/mine', key: 'warehouses', id: warehouseId });
  }

  for (const s of scopes.kitchenStaff) {
    const user = userFor(s.role);
    const employee = await findEmployee(token, user) ?? fail(`${user.userName} missing - run cloud-seed-users.sh first`);
    const kitchenId = kitchenIds[s.kitchenNameAr];
    const staff = await call('GET', `/api/kitchens/${kitchenId}/staff`, { token });
    if (staff.some((k) => k.employeeId === employee.id)) {
      log(`exists  kitchen staff ${user.userName}`);
    } else {
      await call('POST', `/api/kitchens/${kitchenId}/staff`, { token, body: { employeeId: employee.id } });
      log(`assigned kitchen staff ${user.userName}`);
    }
    scoped.push({ user, path: '/api/kitchens/mine', key: 'kitchens', id: kitchenId });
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
