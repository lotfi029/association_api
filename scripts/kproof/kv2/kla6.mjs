// KL-A6 (owner 2026-12-05): warehouse keepers removed; «مخازن المطبخ» (kit.KitchenWarehouses) replaces the hidden kitchen store.
//   node scripts/kproof/kv2/run.mjs kla6
// Every stock and permission figure is read back from psql, never from the API's own echo.
import { EXPECTED_CATALOG, suite } from '../proofs/lib.mjs';
import { roleOnlyUser } from '../inv3/inv3lib.mjs';
import { request, userToken, waitFor } from '../proofs/lib.mjs';
import { addDays, api, eq, ok, sql1, v3 } from './kv2lib.mjs';
import { pnkWorld } from './pnk.mjs';

const REMOVED = ['Inventory.Warehouses.AssignKeeper', 'Inventory.Warehouses.OperateAll', 'Inventory.Stock.ViewAllWarehouses'];
const list = (q) => q.map((x) => `'${x}'`).join(',');
const newLine = (admin, mealId, servings, extra = {}, expect) => api('POST', '/api/kitchen/production-lines', admin, {
  mealId, servings, plannedDate: addDays(1), recipeVersionId: null, sponsorSupplierId: null, fundId: null, warehouseId: null, nameAr: null, ...extra,
}, expect);
const lineId = (r) => r.id ?? r;

export default async function kla6(admin) {
  const s = suite('kv2-kla6');
  const w = await pnkWorld(admin);
  const { items: i, meals: m } = w;

  await s.proof('KLA6.1', 'no keepers: a storekeeper with no keeper row moves stock into a brand-new warehouse; the keeper routes are 410', async () => {
    const fresh = await w.warehouse(`KPROOF KLA6 جديد ${w.t}`);
    eq(sql1(`select count(*) from information_schema.tables where table_schema='inv' and table_name='WarehouseKeepers'`) === '0'
      ? '0' : sql1(`select count(*) from inv."WarehouseKeepers" where "WarehouseId"='${fresh}'`), '0', 'no keeper row for the warehouse');
    const sk = await userToken(admin, await roleOnlyUser(admin, 'Storekeeper', 'storekeeper'));
    const st = await api('POST', '/api/inventory/stock-transfers', sk, {
      header: v3.header({ sourceWarehouseId: w.main, targetWarehouseId: fresh }), lines: [v3.line(i.rice, 2)],
    });
    await api('POST', `/api/inventory/stock-transfers/${st.id}/submit`, sk, {});
    eq(Number(sql1(`select "ActualQty" from inv."StockBalances" where "ItemId"='${i.rice}' and "WarehouseId"='${fresh}'`)), 2, 'the warehouse received 2');
    await api('GET', `/api/inventory/warehouses/${fresh}/keepers`, admin, undefined, [410]);
    await api('POST', `/api/inventory/warehouses/${fresh}/keepers`, admin, { employeeId: sql1(`select "Id" from hr."AspNetUsers" limit 1`) }, [410]);
  });

  await s.proof('KLA6.2', 'the three keeper/all-warehouse permissions are gone from the catalog and from every permission table', async () => {
    const catalog = await api('GET', '/api/permissions/catalog', admin);
    const names = (catalog.items ?? catalog).flatMap((g) => g.permissions ? g.permissions.map((p) => p.permission ?? p.name) : [g.permission ?? g.name]);
    ok(REMOVED.every((p) => !names.includes(p)), 'not in the catalog');
    eq(names.length, EXPECTED_CATALOG, 'catalog = EXPECTED_CATALOG');
    eq(sql1(`select count(*) from hr."AspNetRoleClaims" where "ClaimValue" in (${list(REMOVED)})`), '0', 'no role claim');
    eq(sql1(`select count(*) from hr."AspNetUserClaims" where "ClaimValue" in (${list(REMOVED)})`), '0', 'no user claim');
    eq(sql1(`select count(*) from hr.user_permission_overrides where "Permission" in (${list(REMOVED)})`), '0', 'no override');
  });

  await s.proof('KLA6.3', '«مخازن المطبخ»: a line picks only a listed warehouse; a listed one can\'t be added twice or removed while a line uses it', async () => {
    const outside = await w.warehouse(`KPROOF KLA6 خارج القائمة ${w.t}`);
    await newLine(admin, m.lentilSoup.id, 5, { fundId: w.general, warehouseId: outside }, [409]);
    const listed = await api('GET', '/api/kitchen/warehouses', admin);
    ok(listed.some((x) => x.warehouseId === w.main) && !listed.some((x) => x.warehouseId === outside), 'the list has main, not the outside one');
    await api('POST', '/api/kitchen/warehouses', admin, { warehouseId: w.main, makeDefault: false }, [409]);
    const kw = await api('POST', '/api/kitchen/warehouses', admin, { warehouseId: outside, makeDefault: false });
    const id = lineId(await newLine(admin, m.lentilSoup.id, 5, { fundId: w.general, warehouseId: outside }));
    await api('DELETE', `/api/kitchen/warehouses/${kw.id}`, admin, undefined, [409]);
    eq(sql1(`select count(*) from kit."KitchenWarehouses" where "WarehouseId"='${outside}'`), '1', 'still listed');
    ok(id, 'a line in a listed warehouse is created');
    eq(sql1(`select count(*) from kit."KitchenWarehouses" where "IsDefault"`), '1', 'exactly one default');
  });

  await s.proof('KLA6.4', 'the store view is per warehouse: shared = balance − what lines retain there', async () => {
    const v = await api('GET', `/api/kitchen/store?warehouseId=${w.main}`, admin);
    eq(v.storeWarehouseId, w.main, 'the chosen warehouse');
    const rice = v.items.find((x) => x.itemId === i.rice);
    ok(rice, 'rice is listed');
    const balance = Number(sql1(`select "ActualQty" from inv."StockBalances" where "ItemId"='${i.rice}' and "WarehouseId"='${w.main}'`));
    eq(Number(rice.qty), balance, 'qty = the V3 balance');
    eq(Number((Number(rice.attributed) + Number(rice.shared)).toFixed(3)), balance, 'attributed + shared = balance');
  });

  await s.proof('KLA6.5', 'a purchase order goes to the lines\' own warehouse: lines of two warehouses, or another destination, are refused', async () => {
    const a = lineId(await newLine(admin, m.riceChicken.id, 2000, { fundId: w.general, warehouseId: w.main }));
    const b = lineId(await newLine(admin, m.riceChicken.id, 20, { fundId: w.general, warehouseId: w.empty }));
    for (const id of [a, b]) await api('POST', `/api/kitchen/production-lines/${id}/activate`, admin, {});
    await api('POST', '/api/kitchen/production-lines/purchase-order', admin, { lineIds: [a, b] }, [409]);
    await api('POST', `/api/kitchen/production-lines/${b}/purchase-order`, admin, { destinationWarehouseId: w.main }, [409]);
  });

  await s.proof('KLA6.6', 'the hidden kitchen store was retired at boot: its stock moved, its open POs moved, it is inactive', async () => {
    const stores = sql1(`select string_agg(distinct d."SourceWarehouseId"::text, ',') from inv."StockDocuments" d where d."ExternalRefType"='KitchenStoreRetire'`);
    if (!stores) { ok(true, 'no hidden store on this database (fresh install)'); return; }
    for (const st of stores.split(',')) {
      eq(sql1(`select "IsActive"::text from inv."Warehouses" where "Id"='${st}'`), 'false', 'the old store is inactive');
      eq(sql1(`select count(*) from inv."StockBalances" where "WarehouseId"='${st}' and "ActualQty" <> 0`), '0', 'no stock left in it');
      eq(sql1(`select count(*) from inv."PurchaseOrders" where "WarehouseId"='${st}' and "Status" in (1,2,3,7)`), '0', 'no open PO left on it');
    }
  });

  await s.proof('KLA6.7', 'an order for a listed warehouse says toKitchen (list and detail); KitchenManager starts it, the Cook receives it; another warehouse\'s order says no', async () => {
    const outside = await w.warehouse(`KPROOF KLA6 رئيسي ${w.t}`);
    const km = await userToken(admin, await roleOnlyUser(admin, 'KitchenManager', 'kitchenmanager'));
    const cook = await userToken(admin, await roleOnlyUser(admin, 'Cook', 'cook'));
    const order = async (token, warehouseId) => {
      const { id } = await api('POST', '/api/inventory/purchase-orders', token, { warehouseId, supplierId: null, notes: 'KPROOF KLA6.7' });
      await api('POST', `/api/inventory/purchase-orders/${id}/lines`, token, { productId: i.rice, quantity: 4, uomId: null, notes: null });
      return id;
    };
    const mine = await order(km, w.main);
    const other = await order(admin, outside);
    eq(sql1(`select "IsKitchenStore"::text from inv."Warehouses" where "Id"='${w.main}'`), 'false', 'a listed warehouse is an ordinary one');
    const listed = await api('GET', '/api/inventory/purchase-orders?kind=All', admin);
    eq(listed.find((x) => x.id === mine).toKitchen, true, 'list: the kitchen warehouse');
    eq(listed.find((x) => x.id === other).toKitchen, false, 'list: the other warehouse');
    eq((await api('GET', `/api/inventory/purchase-orders/${other}`, admin)).toKitchen, false, 'detail: the other warehouse');
    eq((await api('GET', `/api/inventory/purchase-orders/${mine}`, km)).toKitchen, true, 'detail, KitchenManager');
    await api('PUT', `/api/inventory/purchase-orders/${mine}/send`, cook, {}, [403]); // the Cook starts only what the kitchen raised
    await api('PUT', `/api/inventory/purchase-orders/${mine}/send`, km, {});
    const d = await api('GET', `/api/inventory/purchase-orders/${mine}`, cook);
    eq(d.toKitchen, true, 'detail, Cook');
    eq(d.status, 'InProgress', 'started');
    const before = Number(sql1(`select "ActualQty" from inv."StockBalances" where "ItemId"='${i.rice}' and "WarehouseId"='${w.main}'`));
    await api('POST', `/api/kitchen/purchase-orders/${mine}/receive`, cook, { lines: [{ purchaseOrderLineId: d.lines[0].id, qty: 4, rate: 30, updatePrice: false }], notes: null });
    eq(Number(sql1(`select "ActualQty" from inv."StockBalances" where "ItemId"='${i.rice}' and "WarehouseId"='${w.main}'`)), before + 4, 'the stock arrived');
    eq((await api('GET', `/api/inventory/purchase-orders/${mine}`, km)).status, 'Received', 'received');
    // A Draft the kitchen raised from a line: the Cook starts it.
    const line = lineId(await newLine(admin, m.riceChicken.id, 2000, { fundId: w.general, warehouseId: w.main }));
    await api('POST', `/api/kitchen/production-lines/${line}/activate`, admin, {});
    const raised = await api('POST', `/api/kitchen/production-lines/${line}/purchase-order`, cook, {});
    const po = await waitFor(async () => { // the outbox creates the order
      const r = await request('GET', `/api/inventory/purchase-orders/${raised.purchaseOrderId}`, { token: cook });
      return r.status === 200 ? r.data : null;
    }, 'the order raised from the line', 30000);
    eq(po.kitchenRaised, true, 'raised by the kitchen');
    eq(po.status, 'Draft', 'waits to be started');
    await api('PUT', `/api/inventory/purchase-orders/${po.id}/send`, cook, {});
    eq((await api('GET', `/api/inventory/purchase-orders/${po.id}`, cook)).status, 'InProgress', 'the Cook started it');
  });

  await s.proof('KLA6.8', 'an order typed by hand for a listed warehouse is on the kitchen home and in the kitchen reports: to start, then to receive, gone once cancelled; another warehouse\'s is not', async () => {
    const km = await userToken(admin, await roleOnlyUser(admin, 'KitchenManager', 'kitchenmanager'));
    const outside = await w.warehouse(`KPROOF KLA6 غير المطبخ ${w.t}`);
    const order = async (warehouseId) => {
      const { id } = await api('POST', '/api/inventory/purchase-orders', admin, { warehouseId, supplierId: null, notes: 'KPROOF KLA6.8' });
      await api('POST', `/api/inventory/purchase-orders/${id}/lines`, admin, { productId: i.rice, quantity: 4, uomId: null, notes: null });
      return id;
    };
    const decision = async (id) => (await api('GET', '/api/kitchen/decisions', km)).items.find((x) => x.entityId === id);
    const purchases = async () => (await api('GET', `/api/kitchen/reports/overview?from=${addDays(-7)}&to=${addDays(0)}`, km)).purchases;
    const before = await purchases();
    const other = await order(outside);
    eq((await purchases()).open, before.open, 'reports: the other warehouse\'s order is not counted');
    const mine = await order(w.main);
    const drafted = await purchases();
    eq(drafted.open, before.open + 1, 'reports: open');
    eq(drafted.drafts, before.drafts + 1, 'reports: drafts');
    eq((await decision(mine))?.kind, 'PoAwaitingSend', 'home: the draft waits to be started');
    for (const id of [mine, other]) await api('PUT', `/api/inventory/purchase-orders/${id}/send`, admin, {});
    const sent = await decision(mine);
    eq(sent?.kind, 'PoReadyToReceive', 'home: the started order waits to be received');
    ok(sent.actions.includes('receive'), 'home: the receive action');
    eq(await decision(other), undefined, 'home: the other warehouse\'s order is not there');
    for (const id of [mine, other]) await api('PUT', `/api/inventory/purchase-orders/${id}/cancel`, admin, { reason: 'KPROOF KLA6.8' });
    eq(await decision(mine), undefined, 'home: gone once cancelled');
    eq((await purchases()).open, before.open, 'reports: gone once cancelled');
  });
  return s.results;
}
