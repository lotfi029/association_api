// DS-A regression: beneficiary distribution by supplier/donor source (DIST-BY-SOURCE-PLAN §2.4), plus FIX-3 C1 (sources and
// available-stock show only batches not expired today) and C2 (a warehouse change re-checks overridden batches; a batch that
// is there but ran short gets its own code, the FIX-3 follow-up).
import { api, dayOffset, eq, ok, sql, sql1, suite, today } from './lib.mjs';

export default async function ds(f) {
  const s = suite('ds');
  const { admin, sk } = f.tokens;
  const W = f.ids.main;
  const B = f.ids.vendor;
  const A = f.ids.donor;
  const BEN = f.ids.beneficiary;
  const TOM = await f.product('طماطم DS', { tracked: true });
  const ONI = await f.product('بصل DS');
  const batchA = `KPR-DSA-${f.tag}`; const batchB = `KPR-DSB-${f.tag}`;
  await f.receipt(W, [[TOM, 30, 5, batchA, dayOffset(30)], [ONI, 20, 5]], { supplierId: A });
  await f.receipt(W, [[TOM, 30, 5, batchB, dayOffset(90)]], { supplierId: B });
  const onHand = Number(sql1(`select coalesce(sum("Quantity"),0) from inv."Stock" where "WarehouseId"='${W}' and "ProductId"='${ONI}'`));
  const adj = (await api('POST', '/api/inventory/adjustments', admin, { warehouseId: W, adjustmentDate: today(), reason: 'PhysicalCountDifference', reasonText: 'KPROOF جرد' })).id;
  await api('POST', `/api/inventory/adjustments/${adj}/items`, admin, { productId: ONI, batchId: null, countedQuantity: onHand + 10 });
  await api('PUT', `/api/inventory/adjustments/${adj}/confirm`, admin, undefined, [204]);
  const BA = sql1(`select "Id" from inv."ProductBatches" where "BatchNumber"='${batchA}'`);
  const BB = sql1(`select "Id" from inv."ProductBatches" where "BatchNumber"='${batchB}'`);
  const create = async (source, supplierId, expected = [201], warehouseId = W) =>
    (await api('POST', '/api/inventory/distributions', admin, { beneficiaryId: BEN, warehouseId, distributionDate: today(), notes: 'KPROOF DS', source, supplierId }, expected))?.id;
  const addLine = (d, productId, quantity, overrideBatchId = null, expected = [200, 201]) =>
    api('POST', `/api/inventory/distributions/${d}/items`, admin, { productId, quantity, needId: null, overrideBatchId }, expected);
  const lineBatches = (d) => sql(`select b."BatchNumber" from inv."DistributionItems" i join inv."ProductBatches" b on b."Id"=i."BatchId" where i."DistributionId"='${d}' order by 1`);

  await s.proof(1, 'sources: A, B and the association, with quantities', async () => {
    const src = await api('GET', `/api/inventory/distributions/sources?warehouseId=${W}`, admin);
    ok(src.some((x) => x.supplierId === A) && src.some((x) => x.supplierId === B) && src.some((x) => !x.supplierId), 'three sources');
  });

  await s.proof(2, 'source = B: the B batch although A expires first; confirm leaves A untouched', async () => {
    const d = await create('Supplier', B);
    await addLine(d, TOM, 5);
    eq(lineBatches(d), batchB, 'line batch');
    const aBefore = sql1(`select "Quantity" from inv."Stock" where "BatchId"='${BA}' and "WarehouseId"='${W}'`);
    if (sql1(`select "Value" from inv."Settings" where "Key"='Inventory.RequireDistributionProof'`).toLowerCase() === 'true') await f.distributionProof(d);
    await api('PUT', `/api/inventory/distributions/${d}/confirm`, admin, { entitlementOverrideReason: null }, [204]);
    eq(sql1(`select "Quantity" from inv."Stock" where "BatchId"='${BA}' and "WarehouseId"='${W}'`), aBefore, 'A unchanged');
  });

  await s.proof(3, 'source = Any: FEFO takes A first', async () => {
    const d = await create('Any', null);
    await addLine(d, TOM, 5);
    eq(lineBatches(d), batchA, 'line batch');
  });

  await s.proof(4, 'source = Association: only the unattributed batch', async () => {
    const d = await create('Association', null);
    await addLine(d, ONI, 3);
    eq(sql1(`select b."SupplierId" is null from inv."DistributionItems" i join inv."ProductBatches" b on b."Id"=i."BatchId" where i."DistributionId"='${d}'`), 't', 'unattributed');
  });

  await s.proof(5, 'not enough from B → 409; an A batch forced under source B → 409', async () => {
    const d = await create('Supplier', B);
    await addLine(d, TOM, 100, null, [409]);
    await addLine(d, TOM, 1, BA, [409]);
  });

  await s.proof(7, 'header change B → A re-allocates; a conflicting override → 409 and the header stays', async () => {
    const d = await create('Supplier', B);
    await addLine(d, TOM, 2);
    await api('PUT', `/api/inventory/distributions/${d}`, admin, { beneficiaryId: BEN, warehouseId: W, distributionDate: today(), notes: 'KPROOF', source: 'Supplier', supplierId: A }, [204]);
    eq(lineBatches(d), batchA, 're-allocated to A');
    const d2 = await create('Supplier', A);
    await addLine(d2, TOM, 1, BA);
    await api('PUT', `/api/inventory/distributions/${d2}`, admin, { beneficiaryId: BEN, warehouseId: W, distributionDate: today(), notes: 'KPROOF', source: 'Supplier', supplierId: B }, [409]);
    eq(sql1(`select "SourceSupplierId"='${A}' from inv."Distributions" where "Id"='${d2}'`), 't', 'header unchanged');
  });

  await s.proof(8, 'validation: Supplier without supplierId, Any with a supplier, an inactive supplier, an unknown source → 400', async () => {
    const inactive = (await api('POST', '/api/suppliers', admin, { nameAr: `KPROOF-مورد موقوف ${f.tag}`, nameEn: null, supplierType: 'Vendor', phone: null, email: null, address: null, contactPerson: null, taxNumber: null, notes: null })).id;
    await api('PUT', `/api/suppliers/${inactive}/active`, admin, { isActive: false }, [204]);
    await create('Supplier', null, [400]);
    await create('Any', A, [400]);
    await create('Supplier', inactive, [400]);
    await create('Warehouse', null, [400]);
  });

  await s.proof(10, 'Storekeeper: sources of a kept warehouse 200, of another 404', async () => {
    const other = (await api('POST', '/api/inventory/warehouses', admin, { code: `KPR-O-${f.tag}`, nameAr: `KPROOF-مخزن آخر ${f.tag}`, nameEn: null, warehouseType: 'Main', address: null, notes: null })).id;
    await api('GET', `/api/inventory/distributions/sources?warehouseId=${W}`, sk, undefined, [200]);
    await api('GET', `/api/inventory/distributions/sources?warehouseId=${other}`, sk, undefined, [404]);
  });

  await s.proof('C1', 'FIX-3: sources and available-stock leave out a batch expired as of today', async () => {
    const P = await f.product('معلبات DS', { tracked: true });
    await f.receipt(W, [[P, 7, 5, `KPR-DSX-${f.tag}`, dayOffset(10)], [P, 3, 5, `KPR-DSY-${f.tag}`, dayOffset(40)]], { supplierId: B });
    sql(`update inv."ProductBatches" set "ExpiryDate"='${dayOffset(-1)}' where "BatchNumber"='KPR-DSX-${f.tag}'`); // time shift (KPROOF batch)
    const rows = await api('GET', `/api/inventory/distributions/available-stock?warehouseId=${W}&productId=${P}`, admin);
    eq(rows.length, 1, 'rows'); eq(rows[0].quantity, 3, 'only the unexpired batch');
    const src = await api('GET', `/api/inventory/distributions/sources?warehouseId=${W}`, admin);
    const b = src.find((x) => x.supplierId === B);
    ok(b && b.availableQuantity === 30 - 5 + 3, `B available = 28 (the expired 7 left out), got ${b?.availableQuantity}`);
  });

  await s.proof('C2', 'FIX-3: a Draft with an overridden batch moved to a warehouse without it → 409 OverrideBatchNotInWarehouse', async () => {
    const other = (await api('POST', '/api/inventory/warehouses', admin, { code: `KPR-C2-${f.tag}`, nameAr: `KPROOF-مخزن ثانٍ ${f.tag}`, nameEn: null, warehouseType: 'Main', address: null, notes: null })).id;
    await f.receipt(other, [[ONI, 5, 5]], { supplierId: A });
    const d = await create('Any', null);
    await addLine(d, TOM, 1, BB);
    const r = await api('PUT', `/api/inventory/distributions/${d}`, admin, { beneficiaryId: BEN, warehouseId: other, distributionDate: today(), notes: 'KPROOF', source: 'Any', supplierId: null }, [409]);
    eq(r.title, 'Distribution.OverrideBatchNotInWarehouse', 'error code');
    eq(sql1(`select "WarehouseId"='${W}' from inv."Distributions" where "Id"='${d}'`), 't', 'header unchanged');
  });

  await s.proof('C2b', 'FIX-3 follow-up: an overridden batch that another distribution drew down → 409 OverrideBatchInsufficient', async () => {
    const P = await f.product('فول DS', { tracked: true });
    const batch = `KPR-DSC-${f.tag}`;
    await f.receipt(W, [[P, 5, 5, batch, dayOffset(60)]], { supplierId: B });
    const PB = sql1(`select "Id" from inv."ProductBatches" where "BatchNumber"='${batch}'`);
    const d1 = await create('Any', null);
    await addLine(d1, P, 4, PB);
    const d2 = await create('Any', null);
    await addLine(d2, P, 3, PB);
    const proof = sql1(`select "Value" from inv."Settings" where "Key"='Inventory.RequireDistributionProof'`).toLowerCase() === 'true';
    if (proof) { await f.distributionProof(d2); await f.distributionProof(d1); }
    await api('PUT', `/api/inventory/distributions/${d2}/confirm`, admin, { entitlementOverrideReason: null }, [204]);
    const r = await api('PUT', `/api/inventory/distributions/${d1}/confirm`, admin, { entitlementOverrideReason: null }, [409]);
    eq(r.title, 'Distribution.OverrideBatchInsufficient', 'error code');
    eq(sql1(`select "Quantity" from inv."Stock" where "BatchId"='${PB}' and "WarehouseId"='${W}'`), 2, 'batch left at 5 − 3');
  });

  return s.results;
}
