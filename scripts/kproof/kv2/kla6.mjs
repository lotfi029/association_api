// KL-A6 (owner 2026-12-05): warehouse keepers removed; «مخازن المطبخ» (kit.KitchenWarehouses) replaces the hidden kitchen store.
//   node scripts/kproof/kv2/run.mjs kla6
// Every stock and permission figure is read back from psql, never from the API's own echo.
import { EXPECTED_CATALOG, suite } from '../proofs/lib.mjs';
import { group, plainItem, roleOnlyUser, unit } from '../inv3/inv3lib.mjs';
import { request, userToken, waitFor } from '../proofs/lib.mjs';
import { addDays, api, eq, hasDevRoutes, log, ok, sql1, v3 } from './kv2lib.mjs';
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

  // «في الطريق» of the store (ticket 96). `owed` is what the purchase order's own read still waits for, in the stock unit.
  const kitchenWarehouse = async (nameAr) => {
    const id = await w.warehouse(nameAr);
    await api('POST', '/api/kitchen/warehouses', admin, { warehouseId: id, makeDefault: false });
    return id;
  };
  const storeRow = async (warehouseId, itemId, token = admin) =>
    (await api('GET', `/api/kitchen/store?warehouseId=${warehouseId}`, token)).items.find((x) => x.itemId === itemId);
  const po = (id) => api('GET', `/api/inventory/purchase-orders/${id}`, admin);
  const owed = async (id, itemId) => (await po(id)).lines.filter((l) => l.productId === itemId)
    .reduce((sum, l) => sum + Math.max(0, Number(l.quantity) - Number(l.receivedQuantity)) * Number(l.conversionFactor), 0);
  const send = (id) => api('PUT', `/api/inventory/purchase-orders/${id}/send`, admin, {});
  const typed = async (warehouseId, rows) => {
    const { id } = await api('POST', '/api/inventory/purchase-orders', admin, { warehouseId, supplierId: null, notes: 'KPROOF KLA6 في الطريق' });
    const lines = [];
    for (const [productId, quantity, uomId = null] of rows) {
      lines.push((await api('POST', `/api/inventory/purchase-orders/${id}/lines`, admin, { productId, quantity, uomId, notes: null })).id);
    }
    return { id, lines };
  };
  const receive = (id, rows) => api('POST', `/api/kitchen/purchase-orders/${id}/receive`, admin, {
    lines: rows.map(([purchaseOrderLineId, qty]) => ({ purchaseOrderLineId, qty, rate: 30, updatePrice: false })), notes: 'KPROOF KLA6',
  });
  const balance = (itemId, wh) => Number(sql1(`select coalesce((select "ActualQty" from inv."StockBalances" where "ItemId"='${itemId}' and "WarehouseId"='${wh}'), 0)`));

  await s.proof('KLA6.9', 'store «في الطريق»: what started orders still owe the warehouse, raised by a line or typed by hand; not a draft, not another warehouse\'s; a receipt moves it to the balance', async () => {
    const here = await kitchenWarehouse(`KPROOF KLA6 في الطريق ${w.t}`);
    const there = await kitchenWarehouse(`KPROOF KLA6 في الطريق آخر ${w.t}`);
    const line = lineId(await newLine(admin, m.lentilSoup.id, 100, { fundId: w.general, warehouseId: here }));
    await api('POST', `/api/kitchen/production-lines/${line}/activate`, admin, {});
    const { purchaseOrderId: raised } = await api('POST', `/api/kitchen/production-lines/${line}/purchase-order`, admin, {});
    await waitFor(async () => (await request('GET', `/api/inventory/purchase-orders/${raised}`, { token: admin })).status === 200, 'the order raised from the line', 30000);
    eq((await po(raised)).status, 'Draft', 'the raised order is a draft');
    eq(await storeRow(here, i.lentils), undefined, 'a raised draft brings nothing');

    await send(raised);
    const first = await storeRow(here, i.lentils);
    ok(first, 'an item that is only on the way is listed');
    eq(balance(i.lentils, here), 0, 'it has no balance');
    eq(first.qty, 0, 'the row says no balance');
    eq(first.inTransit, 8, '100 servings × 0.08');
    eq(first.inTransit, await owed(raised, i.lentils), 'the raised order: the order\'s own remaining');
    const cook = await storeRow(here, i.lentils, await userToken(admin, await roleOnlyUser(admin, 'Cook', 'cook')));
    eq(cook.inTransit, 8, 'the Cook sees the quantity');
    ok(cook.rate === null && cook.value === null, 'the Cook sees no money');

    const hand = await typed(here, [[i.lentils, 5]]);
    eq((await storeRow(here, i.lentils)).inTransit, 8, 'a typed draft adds nothing');
    const level = async () => (await api('GET', `/api/inventory/items/${i.lentils}/stock-levels`, admin)).find((x) => x.warehouseId === here);
    eq((await level()).onOrder, 13, 'the item\'s own levels still count drafts');
    await send(hand.id);
    const both = (await storeRow(here, i.lentils)).inTransit;
    eq(both, 13, 'the typed order is added');
    eq(both, (await owed(raised, i.lentils)) + (await owed(hand.id, i.lentils)), 'both orders\' own remaining');
    eq(both, (await level()).onOrder, 'no draft left: the same figure as the item\'s levels');

    const other = await typed(there, [[i.lentils, 7]]);
    await send(other.id);
    eq((await storeRow(here, i.lentils)).inTransit, 13, 'another warehouse\'s order adds nothing here');
    eq((await storeRow(there, i.lentils)).inTransit, 7, 'it is on the way there');

    await receive(hand.id, [[hand.lines[0], 2]]);
    eq((await po(hand.id)).status, 'PartiallyReceived', 'partly received');
    const partial = await storeRow(here, i.lentils);
    eq(partial.inTransit, 11, 'a partial receipt lowers it');
    eq(partial.inTransit, (await owed(raised, i.lentils)) + (await owed(hand.id, i.lentils)), 'still the orders\' own remaining');
    eq(partial.qty, 2, 'the balance rose');
    eq(balance(i.lentils, here), 2, 'in the stock too');

    await receive(hand.id, [[hand.lines[0], 3]]);
    await receive(raised, (await po(raised)).lines.map((l) => [l.id, Number(l.quantity)]));
    for (const id of [hand.id, raised]) eq((await po(id)).status, 'Received', 'received in full');
    const full = await storeRow(here, i.lentils);
    eq(full.inTransit, 0, 'nothing is on the way');
    eq(full.qty, 13, 'everything is in the balance');
    eq(balance(i.lentils, here), 13, 'in the stock too');
    eq((await storeRow(there, i.lentils)).inTransit, 7, 'the other warehouse still waits');
  });

  await s.proof('KLA6.10', 'store «في الطريق» is in the stock unit; an over-received row never hides what another row still owes; an order closed short or cancelled brings nothing', async () => {
    const here = await kitchenWarehouse(`KPROOF KLA6 وحدات ${w.t}`);
    const kg = await unit(admin, 'كيلو', 'kg', true);
    const sack = await unit(admin, 'KPROOF-شوال KLA6', 'sack', true);
    const sugar = await plainItem(admin, `KPROOF KLA6 سكر ${w.t}`, await group(admin, 'مواد غذائية'), kg);
    await api('POST', `/api/inventory/items/${sugar}/uoms`, admin, { uomId: sack, factor: 25 });
    const { id, lines: [sacks, kilos] } = await typed(here, [[sugar, 2, sack], [sugar, 10]]);
    await send(id);
    const started = (await storeRow(here, sugar)).inTransit;
    eq(started, 60, '2 sacks × 25 + 10 kg');
    eq(started, await owed(id, sugar), 'the order\'s own remaining');

    // Only Inventory's receipt may exceed the order (Receipts.OverReceive); the kitchen's never does.
    const receipt = await api('POST', '/api/inventory/purchase-receipts', admin, {
      header: v3.header({ targetWarehouseId: here, receiptKind: 'Purchase', supplierId: (await po(id)).supplierId, purchaseOrderId: id }),
      lines: [v3.line(sugar, 14, { rate: 2, purchaseOrderLineId: kilos })],
    });
    await api('POST', `/api/inventory/purchase-receipts/${receipt.id}/submit`, admin, {});
    eq((await po(id)).lines.find((l) => l.id === kilos).receivedQuantity, 14, '14 received of 10');
    const over = await storeRow(here, sugar);
    eq(over.inTransit, 50, 'the 2 sacks, not less the 4 kg too many');
    eq(over.inTransit, await owed(id, sugar), 'still the order\'s own remaining');
    eq(over.qty, 14, 'the balance');

    await receive(id, [[sacks, 1]]);
    const partial = await storeRow(here, sugar);
    eq(partial.inTransit, 25, 'one sack left, in kg');
    eq(partial.qty, 39, 'the balance rose by a sack');
    await api('POST', `/api/inventory/purchase-orders/${id}/close-short`, admin, { reason: 'KPROOF KLA6.10' });
    const closed = await storeRow(here, sugar);
    eq(closed.inTransit, 0, 'closed with what arrived: nothing more comes');
    eq(closed.qty, 39, 'the balance stays');

    const dropped = await typed(here, [[sugar, 3]]);
    await send(dropped.id);
    eq((await storeRow(here, sugar)).inTransit, 3, 'a new order');
    await api('PUT', `/api/inventory/purchase-orders/${dropped.id}/cancel`, admin, { reason: 'KPROOF KLA6.10' });
    eq((await storeRow(here, sugar)).inTransit, 0, 'cancelled');
  });

  // association_docs#250: only the dev route makes such a transfer (a line buys what it lacks), so on a stack there is nothing to prove.
  if (!(await hasDevRoutes(admin))) log('SKIPPED kv2-kla6 KLA6.11 - needs /api/kitchen/dev/line-transfer, which only a Development API has');
  else await s.proof('KLA6.11', 'store «في الطريق»: a transfer on its way still counts, once, next to an order (the dev line transfer: nothing else makes one now)', async () => {
    const here = await kitchenWarehouse(`KPROOF KLA6 تحويل ${w.t}`);
    await api('PUT', `/api/inventory/warehouses/${here}/require-receiving`, admin, { requireReceiving: true });
    const line = lineId(await newLine(admin, m.lentilSoup.id, 100, { fundId: w.general, warehouseId: here }));
    await api('POST', `/api/kitchen/production-lines/${line}/activate`, admin, {});
    const { transferDocumentId: transfer } = await api('POST', '/api/kitchen/dev/line-transfer', admin, { lineId: line, sourceWarehouseId: w.main });
    eq(await storeRow(here, i.lentils), undefined, 'a transfer not sent yet is not on the way');
    await api('POST', `/api/inventory/stock-transfers/${transfer}/dispatch`, admin, {});
    eq((await storeRow(here, i.lentils)).inTransit, 8, 'the transfer');
    const order = await typed(here, [[i.lentils, 5]]);
    await send(order.id);
    eq((await storeRow(here, i.lentils)).inTransit, 13, 'the transfer and the order, each once');
    await api('POST', `/api/kitchen/transfers/${transfer}/receive`, admin, { lines: null, shortfallReason: null });
    const arrived = await storeRow(here, i.lentils);
    eq(arrived.inTransit, 5, 'the order is left');
    eq(arrived.qty, 8, 'the transfer is in the balance');
    await receive(order.id, [[order.lines[0], 5]]);
    const done = await storeRow(here, i.lentils);
    eq(done.inTransit, 0, 'nothing is on the way');
    eq(done.qty, 13, 'both are in the balance');
    eq(balance(i.lentils, here), 13, 'in the stock too');
  });
  return s.results;
}
