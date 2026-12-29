// association_docs#235 proofs - the items page's reads: one row per item («kind=main») with the number of its variants, the ready
// list under «حد الطلب», the stopped items, and the lists an item's counts open (documents, purchase orders, lending units, low stock).
//   1  an item with variants is one row that says how many it has; its variants are found through it; by id too
//   2  belowMinimum: an item under it in two warehouses is one row; a variant under it brings its item; one with no balance counts
//   3  belowMinimum reads like the low-stock report: Storekeeper and InventoryManager yes, a role with Products.View only is 403
//   4  active=false lists only the stopped items, active=true only the others, whatever includeInactive says
//   5  low-stock itemIds: only that item's rows, a template's id takes in its variants, each naming its item
//   6  documents and purchase orders by itemId, an item's variants included; units by the item with variants
//   7  each count of /connections is the number of rows its list shows, a cancelled document and a closed order included
// association_docs#236, what the windows that change an item stand on:
//   236.1  the usual loan days change after stock moved, for the variants too
//   236.2  a reorder level of 0 is no level
// association_docs#242, what «شراء» subtracts:
//   242.1  low stock sends what confirmed orders still bring to that warehouse, in the stock unit: never a draft, a cancelled or a closed order
//   242.2  the drafts that hold the item in one warehouse are found by itemId, warehouseId and status
// Run: node scripts/kproof/inv3/run.mjs items
import { api, eq, ok, suite, userToken } from '../proofs/lib.mjs';
import { attribute, expectError, group, plainItem, roleOnlyUser, supplier, tag, unit } from './inv3lib.mjs';

const ITEMS = '/api/inventory/items';
const LOW = '/api/inventory/reports/low-stock';
const POS = '/api/inventory/purchase-orders';
const VIEW_ONLY = 'KPROOF_ItemsViewOnly';
const line = (itemId, qty, extra = {}) => ({
  itemId, uomId: null, qty, rate: null, countedQty: null, returnAgainstLineId: null, purchaseOrderLineId: null,
  serialNumbers: null, autoNumber: false, unitIds: null, notes: null, ...extra,
});
const header = (h) => ({
  postingDate: new Intl.DateTimeFormat('en-CA', { timeZone: 'Africa/Cairo' }).format(new Date()), sourceWarehouseId: null,
  targetWarehouseId: null, receiptKind: null, supplierId: null, issueTo: null, familyId: null, beneficiaryId: null,
  purchaseOrderId: null, reason: null, referenceNumber: null, notes: 'KPROOF 235', ...h,
});
const ids = (rows) => rows.map((r) => r.id).sort().join();
const sorted = (...list) => [...list].sort().join();

export default async function items(admin) {
  const s = suite('inv3-items');
  const t = tag();
  const piece = await unit(admin, 'قطعة', 'pc', false);
  const g = await group(admin, `KPROOF أصناف ${t}`);
  const wh = async (code) => (await api('POST', '/api/inventory/warehouses', admin, {
    code: `KI-${code}-${t}`, nameAr: `KPROOF مخزن ${code} ${t}`, warehouseType: 'Main', categoryId: '0193a000-0000-7000-8000-00000000c001', address: null, notes: 'KPROOF 235',
  })).id;
  const [a, b] = [await wh('A'), await wh('B')];
  const size = await attribute(admin, `KPROOF مقاس ${t}`, [['L', 'كبير'], ['S', 'صغير'], ['M', 'وسط']]);

  // Rice is under its level in both warehouses, oil in none; the chair has three variants, and only «كبير» is under its level.
  const rice = await plainItem(admin, `KPROOF أرز ${t}`, g, piece, `KI-RICE-${t}`);
  const oil = await plainItem(admin, `KPROOF زيت ${t}`, g, piece, `KI-OIL-${t}`);
  const chair = (await api('POST', ITEMS, admin, {
    code: `KI-CHAIR-${t}`, nameAr: `KPROOF كرسي ${t}`, itemGroupId: g, stockUomId: piece, attributeIds: [size.id], description: null,
  })).id;
  const made = (await api('POST', `${ITEMS}/${chair}/variants`, admin, { combos: [[size.values.L], [size.values.S], [size.values.M]] })).ids;
  const variants = await api('GET', `${ITEMS}?templateId=${chair}`, admin);
  const large = variants.find((v) => v.code.endsWith('-L'));
  const open = async (warehouse, lines) => {
    const ob = await api('POST', '/api/inventory/opening-balances', admin, { header: header({ targetWarehouseId: warehouse }), lines });
    await api('POST', `/api/inventory/opening-balances/${ob.id}/submit`, admin, {});
    return ob.id;
  };
  await open(a, [line(rice, 5, { rate: 10 }), line(oil, 50, { rate: 20 })]);
  const level = (item, warehouse, minQty) => api('PUT', `${ITEMS}/${item}/reorder-levels`, admin, { warehouseId: warehouse, minQty }, [204]);
  await level(rice, a, 10);
  await level(rice, b, 4); // nothing was ever received there: no balance row, so 0
  await level(oil, a, 10);
  await level(large.id, a, 2);

  const mine = `groupId=${g}&kind=main`;

  await s.proof('235.1', 'kind=main: an item with variants is one row that says how many it has; a variant is found through it', async () => {
    const rows = await api('GET', `${ITEMS}?${mine}`, admin);
    eq(ids(rows), sorted(rice, oil, chair), 'three rows, no variant among them');
    eq(rows.find((r) => r.id === chair).variantCount, 3, 'the chair has three');
    eq(rows.find((r) => r.id === rice).variantCount, 0, 'a plain item has none');
    eq((await api('GET', `${ITEMS}/${chair}`, admin)).item.variantCount, 3, 'read by itself it says the same');
    eq((await api('GET', `${ITEMS}?ids=${chair}`, admin))[0].variantCount, 3, 'and when it is resolved by its id');
    eq(ids(await api('GET', `${ITEMS}?${mine}&search=${encodeURIComponent(large.code)}`, admin)), chair, "a variant's code finds its item");
    eq((await api('GET', `${ITEMS}?groupId=${g}&search=${encodeURIComponent(large.code)}`, admin))[0].id, large.id, 'without kind=main it finds the variant itself, as before');
    await expectError('GET', `${ITEMS}?kind=nothing`, admin, undefined, 400);
  });

  await s.proof('235.2', 'belowMinimum: under it in two warehouses is one row; a variant brings its item; no balance row counts as 0', async () => {
    const rows = await api('GET', `${ITEMS}?${mine}&belowMinimum=true`, admin);
    eq(ids(rows), sorted(rice, chair), 'rice once, the chair by its variant, and no oil');
    eq((await api('GET', `${ITEMS}?${mine}&belowMinimum=true&page=0&pageSize=1`, admin)).length, 1, 'paged like the list');
    eq((await api('GET', `${LOW}?itemIds=${rice}`, admin)).length, 2, 'the report has it once per warehouse');
    // A stopped variant is nobody's shortage.
    await api('PUT', `${ITEMS}/${large.id}/active`, admin, { isActive: false }, [204]);
    eq(ids(await api('GET', `${ITEMS}?${mine}&belowMinimum=true`, admin)), rice, 'the chair leaves with its stopped variant');
    await api('PUT', `${ITEMS}/${large.id}/active`, admin, { isActive: true }, [204]);
  });

  await s.proof('235.3', 'belowMinimum is read by who reads the balances: Storekeeper and InventoryManager; Products.View alone is 403', async () => {
    for (const role of ['Storekeeper', 'InventoryManager']) {
      const token = await userToken(admin, await roleOnlyUser(admin, role, role.toLowerCase()));
      eq(ids(await api('GET', `${ITEMS}?${mine}&belowMinimum=true`, token)), sorted(rice, chair), role);
      eq((await api('GET', `${ITEMS}?${mine}`, token)).find((r) => r.id === chair).variantCount, 3, `${role}: the count`);
    }
    const role = (await api('GET', '/api/roles', admin)).find((r) => r.name === VIEW_ONLY)
      ?? (await api('POST', '/api/roles', admin, { name: VIEW_ONLY, nameAr: 'KPROOF-عرض الأصناف فقط', description: 'KPROOF 235' }, [201]));
    await api('PUT', `/api/roles/${role.id}/permissions`, admin, { permissions: ['Inventory.Products.View'] });
    const viewer = await userToken(admin, await roleOnlyUser(admin, VIEW_ONLY, 'itemsview'));
    eq((await api('GET', `${ITEMS}?${mine}`, viewer)).length, 3, 'the list itself opens');
    await expectError('GET', `${ITEMS}?${mine}&belowMinimum=true`, viewer, undefined, 403, 'Item.BelowMinimumNotPermitted');
  });

  await s.proof('235.4', 'active=false: only the stopped ones; active=true: only the others; it wins over includeInactive', async () => {
    await api('PUT', `${ITEMS}/${oil}/active`, admin, { isActive: false }, [204]);
    eq(ids(await api('GET', `${ITEMS}?${mine}&active=false`, admin)), oil, 'the stopped one');
    eq(ids(await api('GET', `${ITEMS}?${mine}&active=true&includeInactive=true`, admin)), sorted(rice, chair), 'the active ones');
    eq((await api('GET', `${ITEMS}?${mine}`, admin)).length, 2, 'without it, the active ones as before');
    eq((await api('GET', `${ITEMS}?${mine}&includeInactive=true`, admin)).length, 3, 'and both with includeInactive');
    await api('PUT', `${ITEMS}/${oil}/active`, admin, { isActive: true }, [204]);
  });

  await s.proof('235.5', 'low-stock itemIds: only that item, a template takes in its variants, and a row names its item', async () => {
    const chairRows = await api('GET', `${LOW}?itemIds=${chair}`, admin);
    eq(chairRows.map((r) => `${r.itemId}/${r.templateId}/${r.warehouseId}/${r.qty}/${r.minQty}`).join(), `${large.id}/${chair}/${a}/0/2`, 'the variant, under its item');
    const both = await api('GET', `${LOW}?itemIds=${rice}&itemIds=${chair}`, admin);
    eq(both.length, 3, 'rice twice and the variant');
    ok(both.filter((r) => r.itemId === rice).every((r) => r.templateId === null), 'a plain item names no other');
  });

  // Rice: an opening balance, a receipt that is cancelled, and two orders of which one is cancelled. The chair's variant: an order.
  const vendor = await supplier(admin, true);
  const receipt = await api('POST', '/api/inventory/purchase-receipts', admin, {
    header: header({ targetWarehouseId: a, receiptKind: 'Purchase', supplierId: vendor }), lines: [line(rice, 3, { rate: 10 })],
  });
  await api('POST', `/api/inventory/purchase-receipts/${receipt.id}/submit`, admin, {});
  await api('POST', `/api/inventory/purchase-receipts/${receipt.id}/cancel`, admin, { reason: 'KPROOF 235' });
  const order = async (item) => {
    const id = (await api('POST', '/api/inventory/purchase-orders', admin, { warehouseId: a, supplierId: vendor, notes: 'KPROOF 235' })).id;
    await api('POST', `/api/inventory/purchase-orders/${id}/lines`, admin, { productId: item, quantity: 2, notes: null });
    return id;
  };
  const [first, second, forChair] = [await order(rice), await order(rice), await order(large.id)];
  await api('PUT', `/api/inventory/purchase-orders/${second}/cancel`, admin, { reason: 'KPROOF 235' }, [200, 204]);

  await s.proof('235.6', 'documents and purchase orders by itemId, on every route; an item with variants brings its variants\' ones', async () => {
    const docs = await api('GET', `/api/inventory/documents?itemId=${rice}`, admin);
    eq(docs.map((d) => d.docType).sort().join(), 'OpeningBalance,PurchaseReceipt', 'every type');
    eq(ids(await api('GET', `/api/inventory/purchase-receipts?itemId=${rice}`, admin)), receipt.id, 'one type');
    eq((await api('GET', `/api/inventory/documents?itemId=${chair}`, admin)).length, 0, 'none for the chair');
    eq(ids(await api('GET', `/api/inventory/purchase-orders?kind=All&itemId=${rice}`, admin)), sorted(first, second), 'the orders of rice');
    eq(ids(await api('GET', `/api/inventory/purchase-orders?kind=All&itemId=${chair}`, admin)), forChair, "the variant's order, asked by its item");
    eq(ids(await api('GET', `/api/inventory/purchase-orders?kind=All&itemId=${large.id}`, admin)), forChair, 'and by itself');
  });

  await s.proof('235.7', "each count of /connections is the number of rows its list shows, for the Admin and the Storekeeper", async () => {
    // A lending item with variants: two devices of one variant.
    const walker = (await api('POST', ITEMS, admin, {
      code: `KI-WALK-${t}`, nameAr: `KPROOF مشاية ${t}`, itemGroupId: g, stockUomId: piece, attributeIds: [size.id], description: null, isLendable: true, defaultLoanDays: 30,
    })).id;
    const [walkerLarge] = (await api('POST', `${ITEMS}/${walker}/variants`, admin, { combos: [[size.values.L]] })).ids;
    await api('POST', '/api/inventory/lendable-units/register', admin, {
      productId: walkerLarge, warehouseId: a, count: 2, condition: 'Good', serialNumbers: null, notes: null, acquiredOn: null, unitValue: 100,
    });
    const storekeeper = await userToken(admin, await roleOnlyUser(admin, 'Storekeeper', 'storekeeper'));
    for (const [who, token] of [['Admin', admin], ['Storekeeper', storekeeper]]) {
      for (const [name, item] of [['rice', rice], ['chair', chair], ['walker', walker]]) {
        const counts = Object.fromEntries((await api('GET', `${ITEMS}/${item}/connections`, token)).map((c) => [c.kind, c.count]));
        eq(counts.PurchaseReceipt, (await api('GET', `/api/inventory/purchase-receipts?itemId=${item}`, token)).length, `${who} ${name}: receipts`);
        eq(counts.PurchaseOrder, (await api('GET', `/api/inventory/purchase-orders?kind=All&itemId=${item}`, token)).length, `${who} ${name}: orders`);
        eq(counts.LendableUnit, (await api('GET', `/api/inventory/lendable-units?productId=${item}`, token)).length, `${who} ${name}: devices`);
        if (token === admin) eq(counts.OpeningBalance, (await api('GET', `/api/inventory/opening-balances?itemId=${item}`, token)).length, `${name}: opening balances`);
      }
    }
    const rices = Object.fromEntries((await api('GET', `${ITEMS}/${rice}/connections`, admin)).map((c) => [c.kind, c.count]));
    eq(`${rices.PurchaseReceipt} ${rices.PurchaseOrder}`, '1 2', 'the cancelled receipt and the cancelled order count');
    eq((await api('GET', `/api/inventory/lendable-units?productId=${walker}`, admin)).length, 2, "the devices of the item's variant");
    eq(made.length, 3, 'the fixture made three variants');
  });

  // association_docs#236: the windows that change an item stand on these two facts.
  const manager = await userToken(admin, await roleOnlyUser(admin, 'InventoryManager', 'inventorymanager'));
  const keeper = await userToken(admin, await roleOnlyUser(admin, 'Storekeeper', 'storekeeper'));

  await s.proof('236.1', 'the loan days change after stock moved, for the variants too; the lending flag does not; Storekeeper is 403', async () => {
    const bed = (await api('POST', ITEMS, manager, {
      code: `KI-BED-${t}`, nameAr: `KPROOF سرير ${t}`, itemGroupId: g, stockUomId: piece, attributeIds: [size.id], description: null, isLendable: true, defaultLoanDays: 30,
    })).id;
    const [bedLarge] = (await api('POST', `${ITEMS}/${bed}/variants`, manager, { combos: [[size.values.L]] })).ids;
    await api('POST', '/api/inventory/lendable-units/register', admin, {
      productId: bedLarge, warehouseId: a, count: 1, condition: 'Good', serialNumbers: null, notes: null, acquiredOn: null, unitValue: 100,
    });
    await api('PUT', `${ITEMS}/${bed}/lendable`, manager, { isLendable: true, defaultLoanDays: 60 }, [204]);
    for (const id of [bed, bedLarge]) eq((await api('GET', `${ITEMS}/${id}`, manager)).item.defaultLoanDays, 60, 'the item and its variant');
    await expectError('PUT', `${ITEMS}/${bed}/lendable`, manager, { isLendable: false, defaultLoanDays: null }, 409, 'Item.LendableLocked');
    await expectError('PUT', `${ITEMS}/${bed}/lendable`, keeper, { isLendable: true, defaultLoanDays: 10 }, 403);
  });

  await s.proof('236.2', 'a reorder level of 0 is no level: nothing is under it; InventoryManager sets it, Storekeeper is 403', async () => {
    const set = (minQty) => api('PUT', `${ITEMS}/${oil}/reorder-levels`, manager, { warehouseId: b, minQty }, [204]);
    const low = async () => (await api('GET', `${LOW}?itemIds=${oil}`, manager)).length;
    await set(5); // oil was never received there
    eq(await low(), 1, 'under a level of 5');
    await set(0);
    eq(await low(), 0, 'not under 0');
    ok(!(await api('GET', `${ITEMS}?${mine}&belowMinimum=true`, manager)).some((r) => r.id === oil), 'nor on the ready list');
    eq((await api('GET', `${ITEMS}/${oil}/reorder-levels`, manager)).find((l) => l.warehouseId === b).minQty, 0, 'the row stays, with 0');
    await expectError('PUT', `${ITEMS}/${oil}/reorder-levels`, keeper, { warehouseId: b, minQty: 3 }, 403);
  });

  // association_docs#242: «شراء» asks for «حد الطلب» less the balance less what is on order.
  await s.proof('242.1', 'low stock sends what is on order for each item and warehouse, in the stock unit, confirmed orders only (InventoryManager, Storekeeper)', async () => {
    const sack = await unit(admin, 'جوال', 'sack', false);
    const sugar = await plainItem(admin, `KPROOF سكر ${t}`, g, piece, `KI-SUGAR-${t}`);
    await api('POST', `${ITEMS}/${sugar}/uoms`, admin, { uomId: sack, factor: 5 }, [200, 201, 204]);
    await level(sugar, a, 100);
    await level(sugar, b, 40);
    const says = async (inA, inB, what) => {
      for (const [who, token] of [['InventoryManager', manager], ['Storekeeper', keeper]]) {
        const on = Object.fromEntries((await api('GET', `${LOW}?itemIds=${sugar}`, token)).map((r) => [r.warehouseId, Number(r.onOrder)]));
        eq(`${on[a]} ${on[b]}`, `${inA} ${inB}`, `${who}: ${what}`);
      }
    };
    const write = async (warehouseId, quantity, uomId = null) => {
      const id = (await api('POST', POS, manager, { warehouseId, supplierId: vendor, notes: 'KPROOF 242' })).id;
      const lineId = (await api('POST', `${POS}/${id}/lines`, manager, { productId: sugar, quantity, notes: null, uomId })).id;
      return { id, lineId };
    };
    const confirm = (id) => api('PUT', `${POS}/${id}/send`, manager, {}, [204]);
    const receive = async (order, qty, uomId = null) => {
      const doc = await api('POST', '/api/inventory/purchase-receipts', manager, {
        header: header({ targetWarehouseId: a, receiptKind: 'Purchase', supplierId: vendor, purchaseOrderId: order.id }),
        lines: [line(sugar, qty, { rate: 5, uomId, purchaseOrderLineId: order.lineId })],
      });
      await api('POST', `/api/inventory/purchase-receipts/${doc.id}/submit`, manager, {});
    };

    await says(0, 0, 'nothing was ordered');
    const sacks = await write(a, 4, sack);
    await says(0, 0, 'a draft is not on order');
    await confirm(sacks.id);
    await says(20, 0, 'four sacks of five, in the stock unit, in their own warehouse only');
    await receive(sacks, 1, sack);
    await says(15, 0, 'what a partial receipt left');
    const more = await write(a, 7);
    await confirm(more.id);
    await says(22, 0, 'two orders together');
    await api('PUT', `${POS}/${more.id}/cancel`, manager, { reason: 'KPROOF 242' }, [204]);
    await says(15, 0, 'a cancelled order brings nothing');
    const over = await write(a, 2);
    await confirm(over.id);
    await receive(over, 3);
    await says(15, 0, 'an order received beyond its quantity hides nothing of another');
    await api('POST', `${POS}/${sacks.id}/close-short`, manager, { reason: 'KPROOF 242' }, [204]);
    await says(0, 0, 'nor does a closed one');
    const elsewhere = await write(b, 6);
    await confirm(elsewhere.id);
    await says(0, 6, 'the other warehouse');
  });

  await s.proof('242.2', 'the drafts that already hold the item are listed for one warehouse (InventoryManager, Storekeeper)', async () => {
    const tea = await plainItem(admin, `KPROOF شاي ${t}`, g, piece, `KI-TEA-${t}`);
    const write = async (warehouseId) => {
      const id = (await api('POST', POS, manager, { warehouseId, supplierId: vendor, notes: 'KPROOF 242' })).id;
      await api('POST', `${POS}/${id}/lines`, manager, { productId: tea, quantity: 2, notes: null });
      return id;
    };
    const [draft, sent, other] = [await write(a), await write(a), await write(b)];
    await api('PUT', `${POS}/${sent}/send`, manager, {}, [204]);
    for (const [who, token] of [['InventoryManager', manager], ['Storekeeper', keeper]]) {
      const drafts = (warehouse) => api('GET', `${POS}?kind=All&status=Draft&itemId=${tea}&warehouseId=${warehouse}`, token);
      eq(ids(await drafts(a)), draft, `${who}: the draft, and not the confirmed order`);
      eq(ids(await drafts(b)), other, `${who}: the other warehouse has its own`);
    }
  });

  return s.results;
}
