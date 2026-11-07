// DS-A regression: beneficiary distribution by supplier/donor source (DIST-BY-SOURCE-PLAN §2.4), plus FIX-3 C1 (sources and
// available-stock show only batches not expired today) and C2 (a warehouse change re-checks overridden batches; a batch that
// is there but ran short gets its own code, the FIX-3 follow-up).
// INV2-S5: ported to stock entries - a distribution is an Issue / Family entry; its batches are chosen at submit (FEFO
// through the source filter) unless a line names one (override); the reads are /stock-entries/sources and /available-stock.
import { api, dayOffset, eq, ok, sql, sql1, suite, today } from './lib.mjs';

export default async function ds(f) {
  const s = suite('ds');
  const { admin, sk } = f.tokens;
  const W = f.ids.main;
  const B = f.ids.vendor;
  const A = f.ids.donor;
  const BEN = f.ids.beneficiary;
  const SE = '/api/inventory/stock-entries';
  const TOM = await f.product('طماطم DS', { tracked: true });
  const ONI = await f.product('بصل DS');
  const batchA = `KPR-DSA-${f.tag}`; const batchB = `KPR-DSB-${f.tag}`;
  await f.receipt(W, [[TOM, 30, 5, batchA, dayOffset(30)], [ONI, 20, 5]], { supplierId: A });
  await f.receipt(W, [[TOM, 30, 5, batchB, dayOffset(90)]], { supplierId: B });
  const onHand = Number(sql1(`select coalesce(sum("Quantity"),0) from inv."Stock" where "WarehouseId"='${W}' and "ProductId"='${ONI}'`));
  await f.count(W, [[ONI, onHand + 10]]); // the surplus goes to the unattributed (association) batch
  const BA = sql1(`select "Id" from inv."ProductBatches" where "BatchNumber"='${batchA}'`);
  const BB = sql1(`select "Id" from inv."ProductBatches" where "BatchNumber"='${batchB}'`);
  const header = (source, supplierId, warehouseId = W) => ({
    entryType: 'Issue', purpose: 'Family', postingDate: today(), sourceWarehouseId: warehouseId, targetWarehouseId: null, supplierId: null,
    familyId: BEN, beneficiaryId: null, kitchenId: null, kitchenRequestId: null, purchaseOrderId: null, sourceEntryId: null,
    stockSource: source, stockSourceSupplierId: supplierId, reason: null, referenceNumber: null, notes: 'KPROOF DS',
  });
  const lineOf = ([productId, quantity, batchId = null]) => ({ productId, quantity, batchId });
  const create = async (source, supplierId, lines, expected = [201], warehouseId = W) => {
    const r = await api('POST', SE, admin, { header: header(source, supplierId, warehouseId), lines: lines.map(lineOf), submit: false }, expected);
    return expected.includes(201) ? r?.id : r;
  };
  const update = (id, source, supplierId, lines, expected = [204], warehouseId = W) =>
    api('PUT', `${SE}/${id}`, admin, { header: header(source, supplierId, warehouseId), lines: lines.map(lineOf) }, expected);
  const proofIfNeeded = async (id) => {
    if (sql1(`select "Value" from inv."Settings" where "Key"='Inventory.RequireDistributionProof'`).toLowerCase() === 'true') await f.distributionProof(id);
  };
  const submit = async (id, expected = [200]) => { await proofIfNeeded(id); return api('POST', `${SE}/${id}/submit`, admin, undefined, expected); };
  const ledgerBatches = (id) => sql(`select b."BatchNumber" from inv."StockTransactions" t join inv."ProductBatches" b on b."Id"=t."BatchId" where t."SourceDocumentId"='${id}' and t."ReversalOfTransactionId" is null order by 1`);

  await s.proof(1, 'sources: A, B and the association, with quantities', async () => {
    const src = await api('GET', `${SE}/sources?warehouseId=${W}`, admin);
    ok(src.some((x) => x.supplierId === A) && src.some((x) => x.supplierId === B) && src.some((x) => !x.supplierId), 'three sources');
  });

  await s.proof(2, 'source = B: the B batch although A expires first; submit leaves A untouched', async () => {
    const d = await create('Supplier', B, [[TOM, 5]]);
    const aBefore = sql1(`select "Quantity" from inv."Stock" where "BatchId"='${BA}' and "WarehouseId"='${W}'`);
    await submit(d);
    eq(ledgerBatches(d), batchB, 'issued batch');
    eq(sql1(`select "Quantity" from inv."Stock" where "BatchId"='${BA}' and "WarehouseId"='${W}'`), aBefore, 'A unchanged');
  });

  await s.proof(3, 'source = Any: FEFO takes A first', async () => {
    const d = await create('Any', null, [[TOM, 5]]);
    await submit(d);
    eq(ledgerBatches(d), batchA, 'issued batch');
  });

  await s.proof(4, 'source = Association: only the unattributed batch', async () => {
    const d = await create('Association', null, [[ONI, 3]]);
    await submit(d);
    eq(sql1(`select bool_and(b."SupplierId" is null) from inv."StockTransactions" t join inv."ProductBatches" b on b."Id"=t."BatchId" where t."SourceDocumentId"='${d}'`), 't', 'unattributed');
  });

  await s.proof(5, 'not enough from B → 409 InsufficientStockFromSource at submit; an A batch forced under source B → 409', async () => {
    const d = await create('Supplier', B, [[TOM, 100]]);
    eq((await submit(d, [409])).title, 'StockEntry.InsufficientStockFromSource', 'code');
    const r = await create('Supplier', B, [[TOM, 1, BA]], [409]);
    eq(r.title, 'StockEntry.OverrideBatchNotFromSource', 'override code');
  });

  await s.proof(7, 'header change B → A takes A at submit; a conflicting override → 409 and the header stays', async () => {
    const d = await create('Supplier', B, [[TOM, 2]]);
    await update(d, 'Supplier', A, [[TOM, 2]]);
    await submit(d);
    eq(ledgerBatches(d), batchA, 'taken from A');
    const d2 = await create('Supplier', A, [[TOM, 1, BA]]);
    await update(d2, 'Supplier', B, [[TOM, 1, BA]], [409]);
    eq(sql1(`select "StockSourceSupplierId"='${A}' from inv."StockEntries" where "Id"='${d2}'`), 't', 'header unchanged');
  });

  await s.proof(8, 'validation: Supplier without supplierId, Any with a supplier, an inactive supplier, an unknown source → 400', async () => {
    const inactive = (await api('POST', '/api/suppliers', admin, { nameAr: `KPROOF-مورد موقوف ${f.tag}`, supplierType: 'Vendor', phone: null, email: null, address: null, contactPerson: null, taxNumber: null, notes: null })).id;
    await api('PUT', `/api/suppliers/${inactive}/active`, admin, { isActive: false }, [204]);
    await create('Supplier', null, [[TOM, 1]], [400]);
    await create('Any', A, [[TOM, 1]], [400]);
    await create('Supplier', inactive, [[TOM, 1]], [400]);
    await create('Warehouse', null, [[TOM, 1]], [400]);
  });

  await s.proof(10, 'Storekeeper: sources of a kept warehouse 200, of another 404', async () => {
    const other = (await api('POST', '/api/inventory/warehouses', admin, { code: `KPR-DSO-${f.tag}`, nameAr: `KPROOF-مخزن آخر ${f.tag}`, warehouseType: 'Main', address: null, notes: null })).id;
    await api('GET', `${SE}/sources?warehouseId=${W}`, sk, undefined, [200]);
    await api('GET', `${SE}/sources?warehouseId=${other}`, sk, undefined, [404]);
  });

  await s.proof('C1', 'FIX-3: sources and available-stock leave out a batch expired as of today', async () => {
    const P = await f.product('معلبات DS', { tracked: true });
    await f.receipt(W, [[P, 7, 5, `KPR-DSX-${f.tag}`, dayOffset(10)], [P, 3, 5, `KPR-DSY-${f.tag}`, dayOffset(40)]], { supplierId: B });
    sql(`update inv."ProductBatches" set "ExpiryDate"='${dayOffset(-1)}' where "BatchNumber"='KPR-DSX-${f.tag}'`); // time shift (KPROOF batch)
    const rows = await api('GET', `${SE}/available-stock?warehouseId=${W}&productId=${P}`, admin);
    eq(rows.length, 1, 'rows'); eq(rows[0].quantity, 3, 'only the unexpired batch');
    const src = await api('GET', `${SE}/sources?warehouseId=${W}`, admin);
    const b = src.find((x) => x.supplierId === B);
    const expected = Number(sql1(`select coalesce(sum(st."Quantity"),0) from inv."Stock" st join inv."ProductBatches" pb on pb."Id"=st."BatchId" where st."WarehouseId"='${W}' and pb."SupplierId"='${B}' and (pb."ExpiryDate" is null or pb."ExpiryDate" >= '${today()}')`));
    ok(b && b.availableQuantity === expected, `B available = ${expected} (the expired batch left out), got ${b?.availableQuantity}`);
  });

  await s.proof('C2', 'FIX-3: a Draft with an overridden batch moved to a warehouse without it → 409 OverrideBatchNotInWarehouse at submit', async () => {
    const other = (await api('POST', '/api/inventory/warehouses', admin, { code: `KPR-C2-${f.tag}`, nameAr: `KPROOF-مخزن ثانٍ ${f.tag}`, warehouseType: 'Main', address: null, notes: null })).id;
    await f.receipt(other, [[ONI, 5, 5]], { supplierId: A });
    const d = await create('Any', null, [[TOM, 1, BB]]);
    const moved = await update(d, 'Any', null, [[TOM, 1, BB]], [204, 409], other);
    const r = moved?.title ? moved : await submit(d, [409]);
    eq(r.title, 'StockEntry.OverrideBatchNotInWarehouse', 'error code');
  });

  await s.proof('C2b', 'FIX-3 follow-up: an overridden batch that another issue drew down → 409 OverrideBatchInsufficient', async () => {
    const P = await f.product('فول DS', { tracked: true });
    const batch = `KPR-DSC-${f.tag}`;
    await f.receipt(W, [[P, 5, 5, batch, dayOffset(60)]], { supplierId: B });
    const PB = sql1(`select "Id" from inv."ProductBatches" where "BatchNumber"='${batch}'`);
    const d1 = await create('Any', null, [[P, 4, PB]]);
    const d2 = await create('Any', null, [[P, 3, PB]]);
    await submit(d2);
    eq((await submit(d1, [409])).title, 'StockEntry.OverrideBatchInsufficient', 'error code');
    eq(sql1(`select "Quantity" from inv."Stock" where "BatchId"='${PB}' and "WarehouseId"='${W}'`), 2, 'batch left at 5 − 3');
  });

  return s.results;
}
