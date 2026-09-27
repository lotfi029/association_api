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
    kitchenIds[k.nameAr] = await getOrCreate(token, `kitchen ${k.nameEn}`,
      `/api/kitchens${all}`, (x) => x.nameAr === k.nameAr, '/api/kitchens', k);
  }

  // Suppliers
  for (const s of readKproof('suppliers.json')) {
    await getOrCreate(token, `supplier ${s.nameEn} (${s.supplierType})`,
      `/api/suppliers${all}`, (x) => x.nameAr === s.nameAr, '/api/suppliers', s);
  }

  // Categories + units
  const categoryIds = {};
  for (const c of readKproof('categories.json')) {
    categoryIds[c.key] = await getOrCreate(token, `category ${c.nameEn}`,
      `/api/inventory/categories${all}`, (x) => x.nameAr === c.nameAr, '/api/inventory/categories',
      { nameAr: c.nameAr, nameEn: c.nameEn, parentCategoryId: null });
  }
  const unitIds = {};
  for (const u of readKproof('units.json')) {
    unitIds[u.key] = await getOrCreate(token, `unit ${u.nameEn}`,
      `/api/inventory/units-of-measure${all}`, (x) => x.nameAr === u.nameAr, '/api/inventory/units-of-measure',
      { nameAr: u.nameAr, nameEn: u.nameEn, symbol: u.symbol, allowsFractions: u.allowsFractions });
  }

  // Products
  const productIds = {};
  for (const p of readKproof('products.json')) {
    productIds[p.sku] = await getOrCreate(token, `product ${p.sku} ${p.nameEn}`,
      `/api/inventory/products${all}`, (x) => x.sku === p.sku, '/api/inventory/products', {
        sku: p.sku,
        nameAr: p.nameAr,
        nameEn: p.nameEn,
        categoryId: categoryIds[p.category] ?? fail(`unknown category key ${p.category}`),
        unitOfMeasureId: unitIds[p.unit] ?? fail(`unknown unit key ${p.unit}`),
        isBatchTracked: p.isBatchTracked,
        shelfLifeDays: p.shelfLifeDays,
        description: 'CLOUD-0A test product',
      });
  }

  // Meal + recipe
  for (const m of readKproof('meals.json')) {
    const mealId = await getOrCreate(token, `meal ${m.nameEn}`,
      `/api/meals${all}`, (x) => x.nameAr === m.nameAr, '/api/meals',
      { nameAr: m.nameAr, nameEn: m.nameEn, yieldServings: m.yieldServings, shelfLifeHours: m.shelfLifeHours });
    const detail = await call('GET', `/api/meals/${mealId}`, { token });
    for (const ing of m.ingredients) {
      const productId = productIds[ing.sku] ?? fail(`unknown ingredient sku ${ing.sku}`);
      if (detail.ingredients.some((i) => i.productId === productId)) {
        log(`exists  ingredient ${ing.sku} in ${m.nameEn}`);
      } else {
        await call('POST', `/api/meals/${mealId}/ingredients`, {
          token, body: { productId, quantityPerYield: ing.quantityPerYield },
        });
        log(`created ingredient ${ing.sku} in ${m.nameEn}`);
      }
    }
  }

  // Scopes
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
