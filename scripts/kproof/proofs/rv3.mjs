// RV3 (API review): Inventory integrity - INV-F1, F2, F3, F4, F5, F6, F8, F9, F11, F13, F14. One case per finding: the
// exploit or bug refused with its status and code, and the legitimate path still working. Fresh KPROOF products and
// warehouses per run; drafts left by a case are discarded (status Cancelled - BR-007).

import { api, eq, log, ok, sql1, suite, today, userToken } from './lib.mjs';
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
    const id = (await api('POST', '/api/inventory/products', admin, { sku: null, nameAr, nameEn: null, categoryId: category, unitOfMeasureId: unitId, isBatchTracked: false, shelfLifeDays: null, description: null })).id;
    return { id, nameAr, unitId };
  };
  const warehouse = async (label) => (await api('POST', '/api/inventory/warehouses', admin, { code: `RV3-${label}-${f.tag}`.slice(0, 30), nameAr: `KPROOF-RV3 مخزن ${label} ${f.tag}`, nameEn: null, warehouseType: 'Main', address: null, notes: 'KPROOF RV3' })).id;
  const distribute = async (productId, quantity, { confirm = true, token = admin, needId = null } = {}) => {
    const d = (await api('POST', '/api/inventory/distributions', admin, { beneficiaryId: beneficiary, warehouseId: main, distributionDate: today(), notes: 'KPROOF RV3', source: 'Any', supplierId: null })).id;
    await api('POST', `/api/inventory/distributions/${d}/items`, admin, { productId, quantity, needId, overrideBatchId: null });
    // The dev DB may require a proof of receipt (Inventory.RequireDistributionProof) - attach one, as ds.mjs does.
    if (sql1(`select "Value" from inv."Settings" where "Key"='Inventory.RequireDistributionProof'`).toLowerCase() === 'true') await f.distributionProof(d);
    if (confirm) await api('PUT', `/api/inventory/distributions/${d}/confirm`, token, { entitlementOverrideReason: null }, [204]);
    return d;
  };
  const beneficiaryReturn = async (sourceDistributionId) => (await api('POST', '/api/inventory/returns', admin, {
    direction: 'FromBeneficiary', beneficiaryId: beneficiary, supplierId: null, warehouseId: main, returnDate: today(),
    reason: 'KPROOF RV3', sourceDistributionId, notes: null })).id;

  await s.proof(1, 'INV-F1/F8 distribute 10, return 10, then cancelling the distribution gets 409; a distribution with no returns cancels', async () => {
    const p = await product('F1');
    await f.receipt(main, [[p.id, 10, 5]]);
    const d = await distribute(p.id, 10);
    const r = await beneficiaryReturn(d);
    await api('POST', `/api/inventory/returns/${r}/items`, admin, { productId: p.id, quantity: 10, batchId: null });
    await api('PUT', `/api/inventory/returns/${r}/confirm`, admin, undefined, [204]);
    eq(stockOf(p.id, main), 10, 'stock after the return');
    await expectError('PUT', `/api/inventory/distributions/${d}/cancel`, admin, { reason: 'RV3 exploit' }, 409, 'Distribution.HasReturns');
    eq(stockOf(p.id, main), 10, 'stock unchanged (no phantom +10)');
    const p2 = await product('F1b');
    await f.receipt(main, [[p2.id, 5, 5]]);
    const d2 = await distribute(p2.id, 5);
    await api('PUT', `/api/inventory/distributions/${d2}/cancel`, admin, { reason: 'RV3 legit' }, [204]);
    eq(stockOf(p2.id, main), 5, 'stock restored by the legit cancel');
  });

  await s.proof(2, 'INV-F1/F6 a return against a cancelled distribution gets 409; the Draft return is then discarded', async () => {
    const p = await product('F1c');
    await f.receipt(main, [[p.id, 6, 5]]);
    const d = await distribute(p.id, 6);
    const r = await beneficiaryReturn(d); // Draft, no lines: does not block the cancel
    await api('PUT', `/api/inventory/distributions/${d}/cancel`, admin, { reason: 'RV3' }, [204]);
    eq(stockOf(p.id, main), 6, 'stock restored by the cancel');
    await api('POST', `/api/inventory/returns/${r}/items`, admin, { productId: p.id, quantity: 6, batchId: null });
    await expectError('PUT', `/api/inventory/returns/${r}/confirm`, admin, undefined, 409, 'Return.SourceNotConfirmed');
    eq(stockOf(p.id, main), 6, 'stock unchanged (no phantom +6)');
    await api('PUT', `/api/inventory/returns/${r}/cancel`, admin, { reason: 'RV3 discard draft' }, [204]);
    eq(sql1(`select "Status" from inv."StockReturns" where "Id"='${r}'`), 3, 'Draft return Cancelled');
  });

  await s.proof(3, 'INV-F2 a unit change after stock gets 409 (product and unit fractions); a product with no stock can change unit', async () => {
    const fracUnit = (await api('POST', '/api/inventory/units-of-measure', admin, { nameAr: `KPROOF-RV3 كجم ${f.tag}`, nameEn: null, symbol: null, allowsFractions: true }, [201])).id;
    const otherUnit = (await api('POST', '/api/inventory/units-of-measure', admin, { nameAr: `KPROOF-RV3 كرتونة ${f.tag}`, nameEn: null, symbol: null, allowsFractions: false }, [201])).id;
    const stocked = await product('F2', fracUnit);
    await f.receipt(main, [[stocked.id, 12.5, 5]]);
    const body = (p, unitOfMeasureId) => ({ nameAr: p.nameAr, nameEn: null, categoryId: category, unitOfMeasureId, shelfLifeDays: null, description: null });
    await expectError('PUT', `/api/inventory/products/${stocked.id}`, admin, body(stocked, otherUnit), 409, 'Product.UnitLocked');
    await expectError('PUT', `/api/inventory/units-of-measure/${fracUnit}`, admin, { nameAr: `KPROOF-RV3 كجم ${f.tag}`, nameEn: null, symbol: null, allowsFractions: false }, 409, 'UnitOfMeasure.FractionsLocked');
    const fresh = await product('F2b', fracUnit);
    await api('PUT', `/api/inventory/products/${fresh.id}`, admin, body(fresh, otherUnit), [204]);
    eq(sql1(`select "UnitOfMeasureId" from inv."Products" where "Id"='${fresh.id}'`), otherUnit, 'unit changed for a product with no stock');
  });

  await s.proof(4, 'INV-F4 a line without NeedId on a need-tracked product is guarded (409); within the need it confirms and is attached', async () => {
    const p = await product('F4');
    await f.receipt(main, [[p.id, 20, 5]]);
    const need = (await api('POST', '/api/needs', admin, { beneficiaryId: beneficiary, productId: p.id, requiredQuantity: 5, frequency: 'Monthly', startDate: today(), endDate: null, notes: 'KPROOF RV3' })).id;
    const sk = await userToken(admin, f.users.sk); // keeps main; holds Distributions.Confirm but not OverrideEntitlement
    const over = await distribute(p.id, 8, { confirm: false });
    const r = await attempt('PUT', `/api/inventory/distributions/${over}/confirm`, sk, { entitlementOverrideReason: null });
    eq(r.status, 409, 'over-entitlement without NeedId');
    eq(r.code, 'Distribution.EntitlementExceeded', 'code');
    eq(stockOf(p.id, main), 20, 'no stock moved');
    await api('PUT', `/api/inventory/distributions/${over}/cancel`, admin, { reason: 'RV3 discard draft' }, [204]);
    const within = await distribute(p.id, 4, { token: sk });
    eq(sql1(`select "NeedId" from inv."DistributionItems" where "DistributionId"='${within}'`), need, 'the line was attached to the need');
  });

  await s.proof(5, 'INV-F5 2.5 pieces on a transfer, return, adjustment or PO line gets 400; whole quantities pass', async () => {
    const pieceUnit = (await api('POST', '/api/inventory/units-of-measure', admin, { nameAr: `KPROOF-RV3 قطعة ${f.tag}`, nameEn: null, symbol: null, allowsFractions: false }, [201])).id;
    const p = await product('F5', pieceUnit);
    await f.receipt(main, [[p.id, 10, 5]]);
    const w2 = await warehouse('F5');
    const t = (await api('POST', '/api/inventory/transfers', admin, { sourceWarehouseId: main, destinationWarehouseId: w2, notes: 'KPROOF RV3' })).id;
    await expectError('POST', `/api/inventory/transfers/${t}/items`, admin, { productId: p.id, quantity: 2.5 }, 400, 'Transfer.QuantityMustBeInteger');
    await api('POST', `/api/inventory/transfers/${t}/items`, admin, { productId: p.id, quantity: 2 });
    const ret = (await api('POST', '/api/inventory/returns', admin, { direction: 'ToSupplier', beneficiaryId: null, supplierId: vendor, warehouseId: main, returnDate: today(), reason: 'KPROOF RV3', sourceDistributionId: null, notes: null })).id;
    await expectError('POST', `/api/inventory/returns/${ret}/items`, admin, { productId: p.id, quantity: 2.5, batchId: null }, 400, 'Return.QuantityMustBeInteger');
    await api('POST', `/api/inventory/returns/${ret}/items`, admin, { productId: p.id, quantity: 2, batchId: null });
    const adj = (await api('POST', '/api/inventory/adjustments', admin, { warehouseId: main, adjustmentDate: today(), reason: 'PhysicalCountDifference', reasonText: null })).id;
    await expectError('POST', `/api/inventory/adjustments/${adj}/items`, admin, { productId: p.id, batchId: null, countedQuantity: 9.5 }, 400, 'Adjustment.QuantityMustBeInteger');
    await api('POST', `/api/inventory/adjustments/${adj}/items`, admin, { productId: p.id, batchId: null, countedQuantity: 9 });
    const po = (await api('POST', '/api/inventory/purchase-orders', admin, { warehouseId: main, supplierId: vendor, notes: 'KPROOF RV3' })).id;
    await expectError('POST', `/api/inventory/purchase-orders/${po}/lines`, admin, { productId: p.id, quantity: 2.5, notes: null }, 400, 'PurchaseOrder.QuantityMustBeInteger');
    await api('POST', `/api/inventory/purchase-orders/${po}/lines`, admin, { productId: p.id, quantity: 3, notes: null });
    eq(stockOf(p.id, main), 10, 'no fractional stock anywhere');
    // Discard every draft (status changes only).
    await api('PUT', `/api/inventory/transfers/${t}/cancel`, admin, { reason: 'RV3 discard draft' }, [204]);
    await api('PUT', `/api/inventory/returns/${ret}/cancel`, admin, { reason: 'RV3 discard draft' }, [204]);
    await api('PUT', `/api/inventory/adjustments/${adj}/cancel`, admin, undefined, [204]);
    await api('PUT', `/api/inventory/purchase-orders/${po}/cancel`, admin, { reason: 'RV3 discard draft' }, [204]);
  });

  await s.proof(6, 'INV-F3 a kitchen-store permission on a MAIN warehouse gets 403; on the kitchen store it still works', async () => {
    const w3 = await warehouse('F3');
    await api('POST', `/api/inventory/warehouses/${w3}/keepers`, admin, { employeeId: f.users.km.id }, [200, 201, 204]);
    try {
      const km = await userToken(admin, f.users.km); // KitchenManager: Kitchen.Store.Operate, no Inventory.Adjustments.*
      await expectError('POST', '/api/inventory/adjustments', km, { warehouseId: w3, adjustmentDate: today(), reason: 'PhysicalCountDifference', reasonText: null }, 403, 'Warehouse.InventoryPermissionRequired');
      eq(sql1(`select count(*) from inv."StockAdjustments" where "WarehouseId"='${w3}'`), 0, 'no adjustment on the main warehouse');
      // A warehouse the caller doesn't keep stays 404 (scope first).
      const w4 = await warehouse('F3b');
      await expectError('POST', '/api/inventory/adjustments', km, { warehouseId: w4, adjustmentDate: today(), reason: 'PhysicalCountDifference', reasonText: null }, 404, 'Warehouse.NotFound');
      // Legitimate: the kitchen side of the kitchen's own store (the fixture sets managed-from Both).
      const ok201 = (await api('POST', '/api/inventory/adjustments', km, { warehouseId: store, adjustmentDate: today(), reason: 'PhysicalCountDifference', reasonText: null })).id;
      await api('PUT', `/api/inventory/adjustments/${ok201}/cancel`, km, undefined, [204]);
    } finally {
      await api('DELETE', `/api/inventory/warehouses/${w3}/keepers/${f.users.km.id}`, admin, undefined, [204]);
    }
  });

  await s.proof(7, 'INV-F6 discarding a Draft unblocks the warehouse\'s kitchen link', async () => {
    const k2 = (await api('POST', '/api/kitchens', admin, { nameAr: `KPROOF-RV3 مطبخ ${f.tag}`, nameEn: null, location: null })).id;
    const w = await warehouse('F6');
    const code = `RV3-F6-${f.tag}`.slice(0, 30);
    const update = (kitchenId) => ({ code, nameAr: `KPROOF-RV3 مخزن F6 ${f.tag}`, nameEn: null, warehouseType: 'Main', address: null, notes: 'KPROOF RV3', kitchenId });
    const adj = (await api('POST', '/api/inventory/adjustments', admin, { warehouseId: w, adjustmentDate: today(), reason: 'PhysicalCountDifference', reasonText: null })).id;
    await expectError('PUT', `/api/inventory/warehouses/${w}`, admin, update(k2), 409, 'Warehouse.KitchenLinkLocked');
    await api('PUT', `/api/inventory/adjustments/${adj}/cancel`, admin, undefined, [204]);
    eq(sql1(`select "Status" from inv."StockAdjustments" where "Id"='${adj}'`), 3, 'adjustment Cancelled (not deleted)');
    await expectError('PUT', `/api/inventory/adjustments/${adj}/cancel`, admin, undefined, 409, 'Adjustment.NotDraft');
    await api('PUT', `/api/inventory/warehouses/${w}`, admin, update(k2), [204]);
    eq(sql1(`select "KitchenId" from inv."Warehouses" where "Id"='${w}'`), k2, 'linked after the discard');
  });

  await s.proof(8, 'INV-F9 two concurrent need creates for the same beneficiary and product: one 201, one 409 Need.Overlap', async () => {
    const p = await product('F9');
    const body = { beneficiaryId: beneficiary, productId: p.id, requiredQuantity: 3, frequency: 'Monthly', startDate: today(), endDate: null, notes: 'KPROOF RV3 race' };
    const [a, b] = await Promise.all([attempt('POST', '/api/needs', admin, body), attempt('POST', '/api/needs', admin, body)]);
    eq([a.status, b.status].sort().join(','), '201,409', 'statuses');
    eq([a, b].find((x) => x.status === 409).code, 'Need.Overlap', 'code');
    eq(sql1(`select count(*) from ben."BeneficiaryNeeds" where "BeneficiaryId"='${beneficiary}' and "ProductId"='${p.id}' and "Status"=1`), 1, 'one Active need');
  });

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
    await api('PUT', `/api/inventory/receipts/${receipt}/cancel`, admin, { reason: 'RV3 discard draft' }, [204]);
    await api('PUT', `/api/inventory/purchase-orders/${po}/cancel`, token, { reason: 'RV3 legit' }, [204]);
  });

  await s.proof(11, 'INV-F14 same-warehouse transfer 400; two blank national ids both register; a % search is literal', async () => {
    await expectError('POST', '/api/inventory/transfers', admin, { sourceWarehouseId: main, destinationWarehouseId: main, notes: null }, 400, 'Transfer.SameWarehouse');
    const social = sql1(`select "SocialStatusId" from ben."Beneficiaries" where "Id"='${beneficiary}'`);
    const caseType = sql1(`select "CaseTypeId" from ben."Beneficiaries" where "Id"='${beneficiary}'`);
    const b1 = (await api('POST', '/api/beneficiaries', admin, { fullNameAr: `KPROOF-RV3 بلا رقم ${f.tag}-1`, nationalId: '  ', socialStatusId: social, caseTypeId: caseType })).id;
    const b2 = (await api('POST', '/api/beneficiaries', admin, { fullNameAr: `KPROOF-RV3 بلا رقم ${f.tag}-2`, nationalId: ' ', socialStatusId: social, caseTypeId: caseType })).id;
    eq(sql1(`select count(*) from ben."Beneficiaries" where "Id" in ('${b1}','${b2}') and "NationalId" is null`), 2, 'blank ids stored as null');
    const all = (await api('GET', '/api/beneficiaries', admin)).length;
    const pct = (await api('GET', '/api/beneficiaries?searchText=%25', admin)).length;
    const literal = Number(sql1(`select count(*) from ben."Beneficiaries" where "IsActive" and ("FullNameAr" like '%\\%%' or "BeneficiaryNumber" like '%\\%%')`));
    log(`  search "%": ${pct} rows (all ${all}, literal matches ${literal})`);
    eq(pct, literal, 'a % search matches only a literal %');
    ok(all > pct, 'the wildcard no longer returns everything');
  });

  return s.results;
}

