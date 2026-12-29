// association_docs#241: the purchase orders list, the date an order is needed by, and receiving in parts.
//   node scripts/kproof/inv3/run.mjs po
import { api, dayOffset, eq, ok, request, sql1, suite, today, userToken, waitFor } from '../proofs/lib.mjs';
import { pnkWorld } from '../kv2/pnk.mjs';
import { expectError, group, plainItem, roleOnlyUser, tag, unit } from './inv3lib.mjs';

const POS = '/api/inventory/purchase-orders';
const line = (itemId, qty, extra = {}) => ({
  itemId, uomId: null, qty, rate: null, countedQty: null, returnAgainstLineId: null, purchaseOrderLineId: null,
  serialNumbers: null, autoNumber: false, unitIds: null, notes: null, ...extra,
});
const header = (h) => ({
  postingDate: today(), sourceWarehouseId: null, targetWarehouseId: null, receiptKind: null, supplierId: null, issueTo: null,
  familyId: null, beneficiaryId: null, purchaseOrderId: null, reason: null, referenceNumber: null, notes: 'KPROOF PO', ...h,
});
const idsOf = (rows) => rows.map((r) => r.id).sort().join(' ');
const sameIds = (rows, ids, what) => eq(idsOf(rows), [...ids].sort().join(' '), what);

export default async function po(admin) {
  const s = suite('inv3-po');
  const t = tag();
  const piece = await unit(admin, 'قطعة', 'pc', false);
  const food = await group(admin, 'مواد غذائية');
  const rice = await plainItem(admin, `KPROOF أرز أوامر ${t}`, food, piece);
  const oil = await plainItem(admin, `KPROOF زيت أوامر ${t}`, food, piece);
  const warehouse = async (name) => (await api('POST', '/api/inventory/warehouses', admin, {
    code: null, nameAr: `${name} ${t}`, warehouseType: 'Main', categoryId: '0193a000-0000-7000-8000-00000000c001', address: null, notes: 'KPROOF PO',
  })).id;
  const main = await warehouse('KPROOF مخزن أوامر');
  const other = await warehouse('KPROOF مخزن أوامر آخر');
  const vendorNamed = async (nameAr) => (await api('POST', '/api/suppliers', admin, {
    nameAr, supplierType: 'Vendor', phone: null, email: null, address: null, contactPerson: null, taxNumber: null, notes: 'KPROOF PO',
  })).id;
  const grain = await vendorNamed(`KPROOF حبوب ${t}`);
  const dairy = await vendorNamed(`KPROOF ألبان ${t}`);
  const manager = await userToken(admin, await roleOnlyUser(admin, 'InventoryManager', 'im-po'));
  const keeper = await userToken(admin, await roleOnlyUser(admin, 'Storekeeper', 'storekeeper'));

  const read = (id, token = manager) => api('GET', `${POS}/${id}`, token);
  const list = (query, token = manager) => api('GET', `${POS}?${new URLSearchParams({ kind: 'All', ...query })}`, token);
  const create = async (body, token = manager) => (await api('POST', POS, token, { warehouseId: main, supplierId: grain, notes: 'KPROOF PO', ...body })).id;
  const addLine = async (id, productId, quantity, token = manager) => (await api('POST', `${POS}/${id}/lines`, token, { productId, quantity, notes: null })).id;
  const confirm = (id, token = manager) => api('PUT', `${POS}/${id}/send`, token, {}, [204]);
  const receive = async (id, lines, token) => {
    const doc = await api('POST', '/api/inventory/purchase-receipts', token, {
      header: header({ targetWarehouseId: main, receiptKind: 'Purchase', supplierId: grain, purchaseOrderId: id }), lines,
    });
    await api('POST', `/api/inventory/purchase-receipts/${doc.id}/submit`, token, {});
    return doc;
  };

  // ---- the date an order is needed by ----
  await s.proof('PO.1', 'an order is created with the date it is needed by, or with none; the detail and the list send it (InventoryManager, Storekeeper)', async () => {
    const needed = dayOffset(9);
    for (const [who, token] of [['InventoryManager', manager], ['Storekeeper', keeper]]) {
      const dated = await create({ requestedDeliveryDate: needed }, token);
      const undated = await create({}, token);
      eq((await read(dated, token)).requestedDeliveryDate, needed, `${who}: the detail`);
      eq((await read(undated, token)).requestedDeliveryDate, null, `${who}: no date given`);
      const rows = await list({ warehouseId: main }, token);
      eq(rows.find((r) => r.id === dated).requestedDeliveryDate, needed, `${who}: the list`);
      eq(rows.find((r) => r.id === undated).requestedDeliveryDate, null, `${who}: the list, no date`);
    }
    await api('POST', POS, manager, { warehouseId: main, supplierId: grain, notes: 'KPROOF PO', requestedDeliveryDate: 'غدًا' }, [400]);
  });

  await s.proof('PO.2', 'editing a draft: a sent date replaces the old one, an edit that sends none keeps it, a sent null clears it; a confirmed order refuses', async () => {
    const id = await create({ requestedDeliveryDate: dayOffset(5) });
    const edit = (body) => api('PUT', `${POS}/${id}`, manager, { warehouseId: main, supplierId: grain, notes: 'KPROOF PO', ...body }, [204]);
    await edit({ requestedDeliveryDate: dayOffset(12) });
    eq((await read(id)).requestedDeliveryDate, dayOffset(12), 'the sent date');
    await edit({ notes: 'KPROOF PO بلا تاريخ' });
    const kept = await read(id);
    eq(`${kept.notes}|${kept.requestedDeliveryDate}`, `KPROOF PO بلا تاريخ|${dayOffset(12)}`, 'the notes changed, the date did not');
    await edit({ requestedDeliveryDate: null });
    eq((await read(id)).requestedDeliveryDate, null, 'cleared');
    await edit({ requestedDeliveryDate: dayOffset(3) });
    await addLine(id, rice, 2);
    await confirm(id);
    eq((await read(id)).requestedDeliveryDate, dayOffset(3), 'the confirmation keeps it');
    await expectError('PUT', `${POS}/${id}`, manager, { warehouseId: main, supplierId: grain, notes: null, requestedDeliveryDate: dayOffset(4) }, 409, 'PurchaseOrder.NotEditable');
  });

  await s.proof('PO.3', 'the kitchen\'s own date on an order it raised survives an edit that sends none (Cook, KitchenManager, InventoryManager)', async () => {
    const w = await pnkWorld(admin);
    const cook = await userToken(admin, await roleOnlyUser(admin, 'Cook', 'cook'));
    const km = await userToken(admin, await roleOnlyUser(admin, 'KitchenManager', 'kitchenmanager'));
    const made = await api('POST', '/api/kitchen/production-lines', admin, {
      mealId: w.meals.riceChicken.id, servings: 2000, plannedDate: dayOffset(1), recipeVersionId: null, sponsorSupplierId: null, fundId: null, warehouseId: w.main, nameAr: null,
    });
    const lineId = made.id ?? made;
    await api('POST', `/api/kitchen/production-lines/${lineId}/activate`, admin, {});
    const wanted = dayOffset(2);
    const { purchaseOrderId } = await api('POST', `/api/kitchen/production-lines/${lineId}/purchase-order`, cook, { requestedDeliveryDate: wanted });
    const raised = await waitFor(async () => { // the outbox creates the order
      const r = await request('GET', `${POS}/${purchaseOrderId}`, { token: cook });
      return r.status === 200 ? r.data : null;
    }, 'the order raised from the line', 30000);
    eq(raised.requestedDeliveryDate, wanted, 'the kitchen\'s date');
    for (const [who, token] of [['Cook', cook], ['KitchenManager', km], ['InventoryManager', manager]]) {
      await api('PUT', `${POS}/${purchaseOrderId}`, token, { warehouseId: raised.warehouseId, supplierId: grain, notes: `KPROOF PO ${who}` }, [204]);
      const d = await read(purchaseOrderId, token);
      eq(`${d.notes}|${d.requestedDeliveryDate}`, `KPROOF PO ${who}|${wanted}`, who);
    }
    const row = (await list({ kitchen: 'true', warehouseId: raised.warehouseId }, km)).find((r) => r.id === purchaseOrderId);
    eq(row?.requestedDeliveryDate, wanted, 'the kitchen\'s list sends it too');
  });

  // ---- the list ----
  await s.proof('PO.4', 'the list searches by the order\'s number or its supplier\'s name, with every other filter, and pages what it found', async () => {
    const a = await create({});
    const b = await create({ supplierId: dairy });
    const c = await create({ supplierId: dairy, warehouseId: other });
    const none = await create({ supplierId: null });
    const number = (await read(b)).number;
    sameIds(await list({ search: number }), [b], 'a whole number');
    sameIds(await list({ search: ` ${number.toLowerCase()} ` }), [b], 'whatever its case, and the spaces around it');
    sameIds(await list({ search: `ألبان ${t}` }), [b, c], 'part of a supplier\'s name');
    sameIds(await list({ search: `ألبان ${t}`, warehouseId: other }), [c], 'with a warehouse');
    const ofGrain = (await list({ search: `حبوب ${t}` })).map((r) => r.id);
    ok(ofGrain.includes(a), 'the other supplier\'s own order is there');
    ok(![b, c, none].some((id) => ofGrain.includes(id)), 'another supplier\'s orders, and one with none, are left out');
    sameIds(await list({ search: `KPROOF لا أحد ${t}` }), [], 'nothing found');
    ok(!(await list({ search: '%' })).some((r) => [a, b, c, none].includes(r.id)), 'a wildcard is a plain letter');
    const page = await request('GET', `${POS}?${new URLSearchParams({ kind: 'All', search: `ألبان ${t}`, page: '0', pageSize: '1' })}`, { token: keeper });
    eq(`${page.status} ${page.data.length}`, '200 1', 'one page (Storekeeper)');
    await api('GET', `${POS}?search=${'x'.repeat(101)}`, manager, undefined, [400]);
  });

  await s.proof('PO.5', 'awaitingReceipt=true is the confirmed orders not wholly received: not a draft, a received, a closed or a cancelled one; false is the others', async () => {
    const draft = await create({});
    await addLine(draft, rice, 4);
    const orders = {};
    for (const name of ['confirmed', 'part', 'received', 'closed', 'cancelled']) {
      orders[name] = await create({});
      const lineId = await addLine(orders[name], rice, 4);
      await confirm(orders[name]);
      const arrived = { part: 1, closed: 1, received: 4 }[name];
      if (arrived) await receive(orders[name], [line(rice, arrived, { rate: 5, purchaseOrderLineId: lineId })], manager);
    }
    await api('POST', `${POS}/${orders.closed}/close-short`, manager, { reason: 'KPROOF نفد عند المورد' }, [204]);
    await api('PUT', `${POS}/${orders.cancelled}/cancel`, manager, { reason: 'KPROOF' }, [204]);
    const all = [draft, ...Object.values(orders)];
    const mine = (rows) => rows.filter((r) => all.includes(r.id));
    for (const [who, token] of [['InventoryManager', manager], ['Storekeeper', keeper]]) {
      sameIds(mine(await list({ awaitingReceipt: 'true', warehouseId: main }, token)), [orders.confirmed, orders.part], who);
    }
    sameIds(mine(await list({ awaitingReceipt: 'false', warehouseId: main })), [draft, orders.received, orders.closed, orders.cancelled], 'false');
    sameIds(mine(await list({ awaitingReceipt: 'true', supplierId: dairy })), [], 'with another supplier');
  });

  await s.proof('PO.6', 'from / to narrow the list by the Cairo day an order was written, both days included; a period that ends before it starts is 400', async () => {
    const id = await create({});
    const day = sql1(`select ("CreatedAtUtc" at time zone 'Africa/Cairo')::date from inv."PurchaseOrders" where "Id" = '${id}'`);
    const has = async (query) => (await list({ warehouseId: main, ...query })).some((r) => r.id === id);
    ok(await has({ from: day, to: day }), 'its own day');
    ok(!(await has({ from: dayOffset(1) })), 'from tomorrow');
    ok(!(await has({ to: dayOffset(-1) })), 'until yesterday');
    await api('GET', `${POS}?from=${dayOffset(1)}&to=${dayOffset(0)}`, manager, undefined, [400]);
  });

  // ---- receiving in parts, and closing with what arrived ----
  await s.proof('PO.7', 'a Storekeeper receives an order in two parts; both receipts are read by the order; closing keeps the reason and ends the wait', async () => {
    const id = await create({ requestedDeliveryDate: dayOffset(-2) });
    const [r, o] = [await addLine(id, rice, 10), await addLine(id, oil, 3)];
    await confirm(id);
    await expectError('POST', `${POS}/${id}/close-short`, manager, { reason: 'KPROOF' }, 409, 'PurchaseOrder.NotPartiallyReceived');
    const first = await receive(id, [line(rice, 4, { rate: 5, purchaseOrderLineId: r })], keeper);
    const second = await receive(id, [line(rice, 2, { rate: 5, purchaseOrderLineId: r }), line(oil, 3, { rate: 9, purchaseOrderLineId: o })], keeper);
    const d = await read(id, keeper);
    eq(d.status, 'PartiallyReceived', 'status');
    eq(d.lines.map((l) => `${Number(l.receivedQuantity)}/${Number(l.quantity)}`).join(' '), '6/10 3/3', 'what each line received');
    sameIds(await api('GET', `/api/inventory/purchase-receipts?purchaseOrderId=${id}`, keeper), [first.id, second.id], 'its receipts');
    ok((await list({ awaitingReceipt: 'true', warehouseId: main }, keeper)).some((x) => x.id === id), 'still waits');
    await api('POST', `${POS}/${id}/close-short`, keeper, { reason: 'KPROOF نفد عند المورد' }, [204]);
    const closed = await read(id);
    eq(`${closed.status}|${closed.cancelReason}|${closed.requestedDeliveryDate}`, `ClosedShort|KPROOF نفد عند المورد|${dayOffset(-2)}`, 'closed with its reason');
    ok(!(await list({ awaitingReceipt: 'true', warehouseId: main })).some((x) => x.id === id), 'waits no more');
  });

  return s.results;
}
