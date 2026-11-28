// RV3 (API review): Inventory integrity - INV-F1, F2, F3, F4, F5, F6, F8, F9, F11, F13, F14. One case per finding: the
// exploit or bug refused with its status and code, and the legitimate path still working. Fresh KPROOF products and
// warehouses per run; drafts left by a case are discarded (status Cancelled - BR-007).

import { api, eq, familyHead, log, ok, sql1, suite, today, userToken, familyBody } from './lib.mjs';
import { expectError, grantPermission } from './finlib.mjs';
import { attempt, newUser, refreshTokens } from './rvlib.mjs';

const stockOf = (productId, warehouseId) =>
  Number(sql1(`select coalesce(sum("Quantity"),0) from inv."Stock" where "ProductId"='${productId}' and "WarehouseId"='${warehouseId}'`));

export default async function rv3(f) {
  const s = suite('rv3');
  await refreshTokens(f); // the fixture tokens are past their 15-minute life by now (helpers read them too)
  const { admin } = f.tokens;
  const { main, beneficiary, vendor, store, category } = f.ids;
  let n = 0;
  const product = async (label, unitId = f.ids.unit) => {
    n += 1;
    const nameAr = `KPROOF-RV3 ${label} ${f.tag}-${n}`;
    const id = (await api('POST', '/api/inventory/products', admin, { sku: null, nameAr, categoryId: category, unitOfMeasureId: unitId, isBatchTracked: false, shelfLifeDays: null, description: null })).id;
    return { id, nameAr, unitId };
  };
  const warehouse = async (label) => (await api('POST', '/api/inventory/warehouses', admin, { code: `RV3-${label}-${f.tag}`.slice(0, 30), nameAr: `KPROOF-RV3 مخزن ${label} ${f.tag}`, warehouseType: 'Main', address: null, notes: 'KPROOF RV3' })).id;
  // INV2-S5: a distribution is an Issue / Family entry, a beneficiary return a Receipt / FamilyReturn entry linked to it.
  const SE = '/api/inventory/stock-entries';
  const distribute = async (productId, quantity, { confirm = true, token = admin } = {}) => {
    const d = (await f.familyIssue(beneficiary, [[productId, quantity]], { submit: false })).id;
    // The dev DB may require a proof of receipt (Inventory.RequireDistributionProof) - attach one, as ds.mjs does.
    if (sql1(`select "Value" from inv."Settings" where "Key"='Inventory.RequireDistributionProof'`).toLowerCase() === 'true') await f.distributionProof(d);
    if (confirm) await api('POST', `${SE}/${d}/submit`, token, undefined, [200]);
    return d;
  };
  const beneficiaryReturn = async (sourceEntryId, lines, { submit = false } = {}) =>
    (await f.entry({ entryType: 'Receipt', purpose: 'FamilyReturn', targetWarehouseId: main, familyId: beneficiary, sourceEntryId, reason: 'KPROOF RV3' }, lines, { submit })).id;

  await s.proof(1, 'INV-F1/F8 distribute 10, return 10, then cancelling the distribution gets 409; a distribution with no returns cancels', async () => {
    const p = await product('F1');
    await f.receipt(main, [[p.id, 10, 5]]);
    const d = await distribute(p.id, 10);
    await beneficiaryReturn(d, [[p.id, 10]], { submit: true });
    eq(stockOf(p.id, main), 10, 'stock after the return');
    await expectError('POST', `${SE}/${d}/cancel`, admin, { reason: 'RV3 exploit' }, 409, 'StockEntry.HasReturns');
    eq(stockOf(p.id, main), 10, 'stock unchanged (no phantom +10)');
    const p2 = await product('F1b');
    await f.receipt(main, [[p2.id, 5, 5]]);
    const d2 = await distribute(p2.id, 5);
    await api('POST', `${SE}/${d2}/cancel`, admin, { reason: 'RV3 legit' }, [204]);
    eq(stockOf(p2.id, main), 5, 'stock restored by the legit cancel');
  });

  await s.proof(2, 'INV-F1/F6 a Draft return with lines blocks the cancel; discarded, the cancel passes; a return against the cancelled issue gets 409', async () => {
    const p = await product('F1c');
    await f.receipt(main, [[p.id, 6, 5]]);
    const d = await distribute(p.id, 6);
    // INV2: a Draft always has a line (create requires one) - the old "empty Draft" case no longer exists.
    const r = await beneficiaryReturn(d, [[p.id, 6]]);
    await expectError('POST', `${SE}/${d}/cancel`, admin, { reason: 'RV3' }, 409, 'StockEntry.HasReturns');
    await api('DELETE', `${SE}/${r}`, admin, undefined, [204]);
    eq(sql1(`select "IsActive" from inv."StockEntries" where "Id"='${r}'`), 'f', 'Draft return discarded (soft delete)');
    await api('POST', `${SE}/${d}/cancel`, admin, { reason: 'RV3' }, [204]);
    eq(stockOf(p.id, main), 6, 'stock restored by the cancel');
    const again = await f.entry({ entryType: 'Receipt', purpose: 'FamilyReturn', targetWarehouseId: main, familyId: beneficiary, sourceEntryId: d, reason: 'KPROOF RV3' }, [[p.id, 6]], { submit: false, raw: true });
    eq(again.status, 409, 'return against a cancelled issue'); eq(again.data.title, 'StockEntry.SourceEntryInvalid', 'code');
    eq(stockOf(p.id, main), 6, 'stock unchanged (no phantom +6)');
  });

  await s.proof(3, 'INV-F2 a unit change after stock gets 409 (product and unit fractions); a product with no stock can change unit', async () => {
    const fracUnit = (await api('POST', '/api/inventory/units-of-measure', admin, { nameAr: `KPROOF-RV3 كجم ${f.tag}`, symbol: null, allowsFractions: true }, [201])).id;
    const otherUnit = (await api('POST', '/api/inventory/units-of-measure', admin, { nameAr: `KPROOF-RV3 كرتونة ${f.tag}`, symbol: null, allowsFractions: false }, [201])).id;
    const stocked = await product('F2', fracUnit);
    await f.receipt(main, [[stocked.id, 12.5, 5]]);
    const body = (p, unitOfMeasureId) => ({ nameAr: p.nameAr, categoryId: category, unitOfMeasureId, shelfLifeDays: null, description: null });
    await expectError('PUT', `/api/inventory/products/${stocked.id}`, admin, body(stocked, otherUnit), 409, 'Product.UnitLocked');
    await expectError('PUT', `/api/inventory/units-of-measure/${fracUnit}`, admin, { nameAr: `KPROOF-RV3 كجم ${f.tag}`, symbol: null, allowsFractions: false }, 409, 'UnitOfMeasure.FractionsLocked');
    const fresh = await product('F2b', fracUnit);
    await api('PUT', `/api/inventory/products/${fresh.id}`, admin, body(fresh, otherUnit), [204]);
    eq(sql1(`select "UnitOfMeasureId" from inv."Products" where "Id"='${fresh.id}'`), otherUnit, 'unit changed for a product with no stock');
  });

  // Proof 4 retired in BS-A1: the Needs feature (and its entitlement guard) was removed.

  await s.proof(5, 'INV-F5 2.5 pieces on a transfer, return, adjustment or PO line gets 400; whole quantities pass', async () => {
    const pieceUnit = (await api('POST', '/api/inventory/units-of-measure', admin, { nameAr: `KPROOF-RV3 قطعة ${f.tag}`, symbol: null, allowsFractions: false }, [201])).id;
    const p = await product('F5', pieceUnit);
    await f.receipt(main, [[p.id, 10, 5]]);
    const w2 = await warehouse('F5');
    // INV2-S5: a transfer entry, a supplier-return entry and a count.
    const transfer = { entryType: 'Transfer', purpose: 'Transfer', sourceWarehouseId: main, targetWarehouseId: w2 };
    const supplierReturn = { entryType: 'Issue', purpose: 'SupplierReturn', sourceWarehouseId: main, supplierId: vendor, reason: 'KPROOF RV3' };
    const bad = async (h) => { const r = await f.entry(h, [[p.id, 2.5]], { submit: false, raw: true }); eq(r.status, 400, 'status'); eq(r.data.title, 'StockEntry.QuantityMustBeInteger', 'code'); };
    await bad(transfer);
    const t = (await f.entry(transfer, [[p.id, 2]], { submit: false })).id;
    await bad(supplierReturn);
    const ret = (await f.entry(supplierReturn, [[p.id, 2]], { submit: false })).id;
    const adj = await f.count(main, [[p.id, 9]], { submit: false });
    const items = (await api('GET', `/api/inventory/stock-counts/${adj}`, admin)).items;
    await expectError('PUT', `/api/inventory/stock-counts/${adj}`, admin, { countDate: today(), reason: 'Periodic', reasonText: null, notes: null, lines: [{ itemId: items.find((i) => i.productId === p.id).id, countedQuantity: 9.5 }], removeItemIds: null }, 400, 'StockCount.QuantityMustBeInteger');
    const po = (await api('POST', '/api/inventory/purchase-orders', admin, { warehouseId: main, supplierId: vendor, notes: 'KPROOF RV3' })).id;
    await expectError('POST', `/api/inventory/purchase-orders/${po}/lines`, admin, { productId: p.id, quantity: 2.5, notes: null }, 400, 'PurchaseOrder.QuantityMustBeInteger');
    await api('POST', `/api/inventory/purchase-orders/${po}/lines`, admin, { productId: p.id, quantity: 3, notes: null });
    eq(stockOf(p.id, main), 10, 'no fractional stock anywhere');
    // Discard every draft (status changes only).
    await api('DELETE', `${SE}/${t}`, admin, undefined, [204]);
    await api('DELETE', `${SE}/${ret}`, admin, undefined, [204]);
    await api('DELETE', `/api/inventory/stock-counts/${adj}`, admin, undefined, [204]);
    await api('PUT', `/api/inventory/purchase-orders/${po}/cancel`, admin, { reason: 'RV3 discard draft' }, [204]);
  });

  await s.proof(6, 'INV-F3 a kitchen-store permission on a MAIN warehouse gets 403; on the kitchen store it still works', async () => {
    const w3 = await warehouse('F3');
    await api('POST', `/api/inventory/warehouses/${w3}/keepers`, admin, { employeeId: f.users.km.id }, [200, 201, 204]);
    try {
      const km = await userToken(admin, f.users.km); // KitchenManager: Kitchen.Store.Operate, no Inventory.StockCounts.*
      const countBody = (warehouseId) => ({ warehouseId, countDate: today(), isOpening: false, reason: 'Periodic', reasonText: null, notes: 'KPROOF RV3' });
      await expectError('POST', '/api/inventory/stock-counts', km, countBody(w3), 403, 'Warehouse.InventoryPermissionRequired');
      eq(sql1(`select count(*) from inv."StockCounts" where "WarehouseId"='${w3}'`), 0, 'no count on the main warehouse');
      // A warehouse the caller doesn't keep stays 404 (scope first).
      const w4 = await warehouse('F3b');
      await expectError('POST', '/api/inventory/stock-counts', km, countBody(w4), 404, 'Warehouse.NotFound');
      // Legitimate: the kitchen side of the kitchen's own store (the fixture sets managed-from Both).
      const ok201 = (await api('POST', '/api/inventory/stock-counts', km, countBody(store))).id;
      await api('DELETE', `/api/inventory/stock-counts/${ok201}`, km, undefined, [204]);
    } finally {
      await api('DELETE', `/api/inventory/warehouses/${w3}/keepers/${f.users.km.id}`, admin, undefined, [204]);
    }
  });

  await s.proof(7, 'INV-F6 discarding a Draft unblocks the warehouse\'s kitchen link', async () => {
    const k2 = (await api('POST', '/api/kitchens', admin, { nameAr: `KPROOF-RV3 مطبخ ${f.tag}`, location: null })).id;
    const w = await warehouse('F6');
    const code = `RV3-F6-${f.tag}`.slice(0, 30);
    const update = (kitchenId) => ({ code, nameAr: `KPROOF-RV3 مخزن F6 ${f.tag}`, warehouseType: 'Main', address: null, notes: 'KPROOF RV3', kitchenId });
    const adj = (await api('POST', '/api/inventory/stock-counts', admin, { warehouseId: w, countDate: today(), isOpening: false, reason: 'Periodic', reasonText: null, notes: 'KPROOF RV3' })).id;
    await expectError('PUT', `/api/inventory/warehouses/${w}`, admin, update(k2), 409, 'Warehouse.KitchenLinkLocked');
    await api('DELETE', `/api/inventory/stock-counts/${adj}`, admin, undefined, [204]);
    eq(sql1(`select "IsActive" from inv."StockCounts" where "Id"='${adj}'`), 'f', 'count discarded (soft delete, not deleted)');
    await expectError('DELETE', `/api/inventory/stock-counts/${adj}`, admin, undefined, 404, 'StockCount.NotFound');
    await api('PUT', `/api/inventory/warehouses/${w}`, admin, update(k2), [204]);
    eq(sql1(`select "KitchenId" from inv."Warehouses" where "Id"='${w}'`), k2, 'linked after the discard');
  });

  // Proof 8 retired in BS-A1: the Needs feature (and its entitlement guard) was removed.

  await s.proof(9, 'INV-F11 setting an unlinked (inactive) link preferred gets 409 and keeps the real preferred supplier', async () => {
    const p = await product('F11');
    const live = (await api('POST', '/api/supplier-products', admin, { supplierId: vendor, productId: p.id, supplierSku: null, lastKnownUnitValue: null, notes: 'KPROOF RV3' }, [201])).id;
    const dead = (await api('POST', '/api/supplier-products', admin, { supplierId: f.ids.donor, productId: p.id, supplierSku: null, lastKnownUnitValue: null, notes: 'KPROOF RV3' }, [201])).id;
    await api('PUT', `/api/supplier-products/${live}/preferred`, admin, undefined, [204]);
    await api('DELETE', `/api/supplier-products/${dead}`, admin, undefined, [204]);
    await expectError('PUT', `/api/supplier-products/${dead}/preferred`, admin, undefined, 409, 'SupplierProduct.Inactive');
    eq(sql1(`select "IsPreferred" from sup."SupplierProducts" where "Id"='${live}'`), 't', 'the real preferred link is untouched');
  });

  await s.proof(10, 'INV-F13 cancelling a PO with a receipt the caller can\'t view gets 409; one with no receipt cancels', async () => {
    const w = await warehouse('F13');
    const op = await newUser(admin, 'rv3op', ['Employee']);
    for (const perm of ['Inventory.Warehouses.OperateAll', 'Inventory.PurchaseOrders.Manage', 'Inventory.PurchaseOrders.View']) await grantPermission(admin, op, perm);
    const token = await userToken(admin, op); // OperateAll without Stock.ViewAllWarehouses, and not a keeper
    const p = await product('F13');
    const po = (await api('POST', '/api/inventory/purchase-orders', admin, { warehouseId: w, supplierId: vendor, notes: 'KPROOF RV3' })).id;
    await api('POST', `/api/inventory/purchase-orders/${po}/lines`, admin, { productId: p.id, quantity: 4, notes: null });
    await api('PUT', `/api/inventory/purchase-orders/${po}/send`, admin, undefined, [204]);
    const receipt = await f.receipt(w, [[p.id, 4, 5]], { purchaseOrderId: po, confirm: false });
    await expectError('PUT', `/api/inventory/purchase-orders/${po}/cancel`, token, { reason: 'RV3 exploit' }, 409, 'PurchaseOrder.HasReceipts');
    await api('DELETE', `/api/inventory/stock-entries/${receipt}`, admin, undefined, [204]); // INV2: discard the Draft
    await api('PUT', `/api/inventory/purchase-orders/${po}/cancel`, token, { reason: 'RV3 legit' }, [204]);
  });

  await s.proof(11, 'INV-F14 same-warehouse transfer 400; two blank national ids are refused (FC A1); a % search is literal', async () => {
    const same = await f.entry({ entryType: 'Transfer', purpose: 'Transfer', sourceWarehouseId: main, targetWarehouseId: main }, [], { submit: false, raw: true });
    eq(same.status, 400, 'same-warehouse transfer'); eq(same.data.title, 'StockEntry.SameWarehouse', 'code');
    const caseType = sql1(`select "CaseTypeId" from ben."FamilyCaseTypes" where "FamilyId"='${beneficiary}' order by "CaseTypeId" limit 1`); // BS-A2: the join table
    // FC A1 (ERD rule 3): the national id is REQUIRED now - a blank one (twice) is refused, nothing is registered.
    for (const blank of ['  ', ' ']) {
      await expectError('POST', '/api/families', admin, familyBody({ fullNameAr: `KPROOF-RV3 بلا رقم ${f.tag}`, head: familyHead(`KPROOF-RV3 بلا رقم ${f.tag}`, { nationalId: blank }), caseTypeIds: [caseType] }), 400, 'Beneficiary.IdNumberRequired');
    }
    eq(sql1(`select count(*) from ben."Families" where "NameAr"='KPROOF-RV3 بلا رقم ${f.tag}'`), '0', 'no family registered without an id');
    const all = (await api('GET', '/api/families', admin)).length;
    const pct = (await api('GET', '/api/families?searchText=%25', admin)).map(legacyFamily).length;
    const literal = Number(sql1(`select count(*) from ben."Families" where "IsActive" and ("NameAr" like '%\\%%' or "FamilyNumber" like '%\\%%')`));
    log(`  search "%": ${pct} rows (all ${all}, literal matches ${literal})`);
    eq(pct, literal, 'a % search matches only a literal %');
    ok(all > pct, 'the wildcard no longer returns everything');
  });

  return s.results;
}

