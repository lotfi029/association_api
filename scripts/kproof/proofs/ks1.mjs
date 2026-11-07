// KS-A1 regression: kitchen store separation, managed-from modes, overview, staff dashboard, Arabic-only names
// (KITCHEN-SEPARATION-PLAN §2 proofs), plus FIX-3 C3 (an open PO locks the kitchen link) and C8 (the slim supplier lookup).
import { api, eq, ok, sql1, suite, today } from './lib.mjs';

export default async function ks1(f) {
  const s = suite('ks1');
  const { admin, km, sk, hr, cook } = f.tokens;
  const { store, kitchen, main, beneficiary, donor } = f.ids;
  const originalMode = sql1(`select "Value" from inv."Settings" where "Key"='Inventory.KitchenStoreManagedFrom'`);
  const setMode = (value) => api('PUT', '/api/inventory/settings/Inventory.KitchenStoreManagedFrom', admin, { value }, [204]);
  const ONI = await f.product('بصل KS');
  const draftIn = async (token) => {
    return f.receipt(store, [[ONI, 20, 4]], { supplierId: donor, token, confirm: false }); // INV2-S4: a Draft stock entry
  };

  await s.proof(1, 'the store is linked to its kitchen: main lists leave it out, kind=Kitchen shows it; distribution on it → 400', async () => {
    const mainList = await api('GET', '/api/inventory/warehouses', admin);
    const kitchenList = await api('GET', '/api/inventory/warehouses?kind=Kitchen', admin);
    ok(!mainList.some((w) => w.id === store), 'not in the default (Main) list');
    ok(kitchenList.some((w) => w.id === store && w.isKitchenStore), 'in kind=Kitchen');
    // INV2-S5: a Family issue from a kitchen store → 400; so is its sources read.
    const r = await f.familyIssue(beneficiary, [[ONI, 1]], { warehouseId: store, submit: false, raw: true });
    eq(r.status, 400, 'family issue from the store'); eq(r.data.title, 'StockEntry.WarehouseIsKitchenStore', 'code');
    await api('GET', `/api/inventory/stock-entries/sources?warehouseId=${store}`, admin, undefined, [400]);
  });

  await s.proof('2-3', 'managed-from: Kitchen → KitchenManager 204 / Storekeeper 403; Inventory → the reverse; Both → both', async () => {
    try {
      await setMode('Kitchen');
      await api('POST', `/api/inventory/stock-entries/${await draftIn(km)}/submit`, km, undefined, [200]);
      const r = await draftIn(km);
      await api('POST', `/api/inventory/stock-entries/${r}/submit`, sk, undefined, [403]);
      await setMode('Inventory');
      await api('POST', `/api/inventory/stock-entries/${r}/submit`, km, undefined, [403]);
      await api('POST', `/api/inventory/stock-entries/${r}/submit`, sk, undefined, [200]);
      await setMode('Both');
      await api('POST', `/api/inventory/stock-entries/${await draftIn(km)}/submit`, km, undefined, [200]);
      await api('POST', `/api/inventory/stock-entries/${await draftIn(sk)}/submit`, sk, undefined, [200]);
    } finally {
      await setMode(originalMode === 'Inventory' ? 'Both' : originalMode);
    }
  });

  await s.proof(4, 'the kitchen request is issued from its store; from main → 400; a kitchen without a store issues from main', async () => {
    await f.toKitchen([[ONI, 5]]);
    // INV2-S5: a Kitchen issue entry (no request needed, as the old kitchen issue).
    const fromMain = await f.entry({ entryType: 'Issue', purpose: 'Kitchen', sourceWarehouseId: main, kitchenId: kitchen }, [[ONI, 1]], { submit: false, raw: true });
    eq(fromMain.status, 400, 'from main while the kitchen has a store'); eq(fromMain.data.title, 'StockEntry.WarehouseNotKitchenStore', 'code');
    const bare = (await api('POST', '/api/kitchens', admin, { nameAr: `KPROOF-مطبخ بلا مخزن ${f.tag}`, location: null })).id;
    await f.entry({ entryType: 'Issue', purpose: 'Kitchen', sourceWarehouseId: main, kitchenId: bare }, [[ONI, 1]], { submit: false });
  });

  await s.proof(5, 'overview: the KitchenManager and the Storekeeper see the same numbers', async () => {
    const pick = (o) => JSON.stringify(o.stores.filter((x) => x.warehouseId === store).map((x) => [x.productsInStock, x.lowStockCount, x.expiredCount, x.openMaterialRequests]));
    const a = await api('GET', `/api/inventory/kitchen-stores/overview?kitchenId=${kitchen}`, km);
    const b = await api('GET', `/api/inventory/kitchen-stores/overview?kitchenId=${kitchen}`, sk);
    ok(pick(a) !== '[]', 'the store is listed');
    eq(pick(a), pick(b), 'numbers');
  });

  await s.proof(6, 'staff dashboard: HR sees every kitchen; the KitchenManager only its own', async () => {
    const all = Number(sql1('select count(*) from kit."KitchenStaff"'));
    const h = await api('GET', '/api/kitchen/staff-dashboard', hr);
    const k = await api('GET', '/api/kitchen/staff-dashboard', km);
    eq(h.rows.length, all, 'HR rows');
    const mine = sql1(`select string_agg("KitchenId"::text, ',') from kit."KitchenStaff" where "EmployeeId"='${f.users.km.id}'`).split(',');
    ok(k.rows.every((r) => mine.includes(r.kitchenId)), 'KitchenManager: own kitchens only');
    ok(h.rows.some((r) => r.employeeId === f.users.cook.id && r.kitchenId === kitchen), 'the cook row is there');
  });

  await s.proof(7, 'Arabic-only: create with Arabic names only → 201', async () => {
    await api('POST', '/api/inventory/categories', admin, { nameAr: `KPROOF-فئة ${f.tag}`, parentCategoryId: null }, [201]);
    await api('POST', '/api/inventory/units-of-measure', admin, { nameAr: `KPROOF-وحدة ${f.tag}`, symbol: null, allowsFractions: true }, [201]);
    await api('POST', '/api/meals', km, { nameAr: `KPROOF-وجبة عربي ${f.tag}`, yieldServings: 10, shelfLifeHours: 24 }, [201]);
    await api('POST', '/api/suppliers', admin, { nameAr: `KPROOF-مورد عربي ${f.tag}`, supplierType: 'Vendor' }, [201]);
  });

  await s.proof('C3', 'FIX-3: an open purchase order on a store locks its kitchen link (409 Warehouse.KitchenLinkLocked)', async () => {
    // Its own kitchen: a second store on the fixture kitchen would make every later release ask which store.
    const own = (await api('POST', '/api/kitchens', admin, { nameAr: `KPROOF-مطبخ القفل ${f.tag}`, location: null })).id;
    const second = (await api('POST', '/api/inventory/warehouses', admin, { code: `KPR-S2-${f.tag}`, nameAr: `KPROOF-مخزن مطبخ ثانٍ ${f.tag}`, warehouseType: 'Main', address: null, notes: null, kitchenId: own })).id;
    const season = (await api('POST', '/api/kitchen/seasons', admin, { kitchenId: own, nameAr: `KPROOF-موسم القفل ${f.tag}`, startDate: today(), endDate: today() })).id;
    await api('POST', `/api/kitchen/seasons/${season}/activate`, admin, undefined, [204]);
    await api('POST', '/api/inventory/purchase-orders', admin, { warehouseId: second, supplierId: f.ids.vendor, notes: 'KPROOF C3' });
    const r = await api('PUT', `/api/inventory/warehouses/${second}`, admin, { code: `KPR-S2-${f.tag}`, nameAr: `KPROOF-مخزن مطبخ ثانٍ ${f.tag}`, warehouseType: 'Main', address: null, notes: null, kitchenId: null }, [409]);
    eq(r.title, 'Warehouse.KitchenLinkLocked', 'error code');
  });

  await s.proof('C8', 'FIX-3: /api/suppliers is Inventory-only; /api/suppliers/lookup gives the kitchen id, name, type, active only', async () => {
    await api('GET', '/api/suppliers', km, undefined, [403]);
    await api('GET', '/api/suppliers', cook, undefined, [403]);
    const lookup = await api('GET', `/api/suppliers/lookup?type=Donor&search=${encodeURIComponent(f.tag)}`, km);
    ok(lookup.some((x) => x.id === donor), 'the fixture donor is found');
    ok(lookup.every((x) => Object.keys(x).sort().join(',') === 'id,isActive,nameAr,supplierType'), 'only id, nameAr, supplierType, isActive');
    const byId = await api('GET', `/api/suppliers/lookup?ids=${f.ids.vendor}&ids=${donor}`, cook);
    eq(byId.length, 2, 'ids resolve');
    await api('GET', '/api/suppliers', admin, undefined, [200]);
  });

  return s.results;
}
