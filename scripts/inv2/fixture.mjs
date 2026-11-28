// INV2-S0 (owner amendments A1/A2): the old-document fixture, built through the OLD API before any code change, so the
// S5 migration has every old document kind in every status to move. Synthetic KPROOF data only. Idempotency is per run
// (a fresh tag); run it once per database. Writes the created ids to $INV2_FIXTURE_OUT (outside the repo) and prints
// counts. Usage (cloud): . $HOME/.inv2-env && node scripts/inv2/fixture.mjs
import { writeFileSync } from 'node:fs';
import { api, fixture, log, sql, sql1, today, dayOffset, familyHead, fail, waitFor, familyBody } from '../kproof/proofs/lib.mjs';
import { uploadPledge } from '../../tools/proofs/lending/upload.mjs';

const f = await fixture();
const { tokens: t, ids } = f;
const A = t.admin;
const out = { tag: f.tag, ids: { ...ids } };
const note = (k, v) => { out[k] = v; log(`  ${k}: ${typeof v === 'string' ? v : JSON.stringify(v)}`); };
const vendor = ids.vendor;
const donor = ids.donor;

// ---- master data: products ----
const tracked = await f.product('INV2 متتبع', { tracked: true });
const untracked = await f.product('INV2 غير متتبع');
const tracked2 = await f.product('INV2 متتبع 2', { tracked: true });
const lendable = await f.product('INV2 كرسي');
note('products', { tracked, untracked, tracked2, lendable });

// second main warehouse for transfers (admin = keeper not needed: OperateAll)
const wh2 = (await api('POST', '/api/inventory/warehouses', A, { code: `KPR-W2-${f.tag}`, nameAr: `KPROOF-INV2 مخزن ثان ${f.tag}`, warehouseType: 'Main', address: null, notes: 'KPROOF INV2' })).id;
note('wh2', wh2);
const main = ids.main;

// ---- receipts ----
const R = {};
// two lines on one batch (tracked, same batch number + expiry), plus an untracked line without value
R.twoLinesOneBatch = await f.receipt(main, [[tracked, 30, 5, `INV2-B1-${f.tag}`, dayOffset(200)], [tracked, 20, 5, `INV2-B1-${f.tag}`, dayOffset(200)], [untracked, 40, null]], { supplierId: donor });
// a second, later batch of the tracked product (FEFO split source)
R.secondBatch = await f.receipt(main, [[tracked, 25, 6, `INV2-B2-${f.tag}`, dayOffset(400)], [tracked2, 15, 3, `INV2-C1-${f.tag}`, dayOffset(300)]], { supplierId: vendor });
// untracked from the donor with a value (DS source = Supplier)
R.donorValued = await f.receipt(main, [[untracked, 20, 2]], { supplierId: donor });
// stock in warehouse 2 for its own movements
R.wh2 = await f.receipt(wh2, [[untracked, 10, 2]], { supplierId: donor });
R.draft = await f.receipt(main, [[untracked, 5, 1], [tracked, 3, 5, `INV2-DRAFT-${f.tag}`, dayOffset(100)]], { confirm: false });
R.cancelled = await f.receipt(main, [[untracked, 7, 1]], { supplierId: donor });
await api('PUT', `/api/inventory/receipts/${R.cancelled}/cancel`, A, { reason: 'KPROOF INV2 إلغاء استلام' }, [204]);
R.cancelledDraft = await f.receipt(main, [[untracked, 2, 1]], { confirm: false });
await api('PUT', `/api/inventory/receipts/${R.cancelledDraft}/cancel`, A, { reason: 'KPROOF INV2 إلغاء مسودة' }, [204]);

// vendor receipt on a PO, then the PO closed short (ClosedShort)
const po = (await api('POST', '/api/inventory/purchase-orders', A, { warehouseId: main, supplierId: vendor, notes: 'KPROOF INV2' })).id;
await api('POST', `/api/inventory/purchase-orders/${po}/lines`, A, { productId: untracked, quantity: 10, notes: null });
await api('PUT', `/api/inventory/purchase-orders/${po}/send`, A, undefined, [204]);
R.onPo = await f.receipt(main, [[untracked, 6, 3]], { supplierId: vendor, purchaseOrderId: po });
await api('POST', `/api/inventory/purchase-orders/${po}/close-short`, A, { reason: 'KPROOF INV2 إغلاق ناقص' }, [204, 200]);
note('po', po);
note('poStatus', sql1(`select "Status" from inv."PurchaseOrders" where "Id"='${po}'`));

// lendable receipt with units (one lent)
await api('PUT', `/api/inventory/products/${lendable}/lendable`, A, { isLendable: true, defaultLoanDays: null, registerExisting: false }, [204, 200]);
const lr = (await api('POST', '/api/inventory/receipts', A, { supplierId: donor, warehouseId: main, contributionKindId: ids.goods, receiptDate: today(), referenceNumber: `KPROOF-${f.tag}`, notes: null, purchaseOrderId: null })).id;
await api('POST', `/api/inventory/receipts/${lr}/items`, A, { productId: lendable, quantity: 3, batchNumber: null, expiryDate: null, unitValue: 100, notes: null, serialNumbers: [`INV2-SN1-${f.tag}`, `INV2-SN2-${f.tag}`, `INV2-SN3-${f.tag}`] });
await api('PUT', `/api/inventory/receipts/${lr}/confirm`, A, undefined, [204]);
R.lendable = lr;
note('receipts', R);

// ---- families ----
const family = ids.beneficiary;
const social2 = (await api('POST', '/api/social-statuses', A, { nameAr: `KPROOF-INV2 حالة ${f.tag}` })).id;
const case2 = (await api('POST', '/api/case-types', A, { nameAr: `KPROOF-INV2 نوع ${f.tag}` })).id;
const fam2 = (await api('POST', '/api/families', A, familyBody({ fullNameAr: `KPROOF-INV2 أسرة مدمجة ${f.tag}`, socialStatusId: social2, caseTypeIds: [case2], head: familyHead(`KPROOF-INV2 رب مدمج ${f.tag}`) }))).id;
note('families', { family, fam2 });

// lend one unit to the family
const unit = sql1(`select "Id" from inv."LendableUnits" where "ProductId"='${lendable}' and "Status"=1 order by "UnitNumber" limit 1`);
const lending = (await api('POST', '/api/inventory/lendings', A, {
  familyId: family, beneficiaryId: null, needLineId: null, warehouseId: main, purpose: 'KPROOF INV2 إعارة', periodType: 'Fixed',
  lentOn: null, expectedReturnDate: dayOffset(30), receiverName: 'KPROOF مستلم', receiverNationalId: null, receiverPhone: '01000000001',
  isHistorical: false, notes: null, unitIds: [unit] }, [201])).id;
await uploadPledge(A, lending);
await api('PUT', `/api/inventory/lendings/${lending}/handover`, A, {}, [204]);
note('lending', lending);

// ---- distributions ----
const D = {};
const dist = async (familyId, lines, { source = 'Any', supplierId = null, confirm = true, proof = false } = {}) => {
  const id = (await api('POST', '/api/inventory/distributions', A, { familyId, warehouseId: main, distributionDate: today(), notes: 'KPROOF INV2', source, supplierId })).id;
  for (const [productId, quantity, overrideBatchId = null] of lines) await api('POST', `/api/inventory/distributions/${id}/items`, A, { productId, quantity, overrideBatchId });
  if (proof) await f.distributionProof(id);
  if (confirm) await api('PUT', `/api/inventory/distributions/${id}/confirm`, A, undefined, [204]);
  return id;
};
D.draft = await dist(family, [[untracked, 2]], { confirm: false });
D.withProof = await dist(family, [[untracked, 3]], { proof: true });
D.fefoSplit = await dist(family, [[tracked, 55]]); // batch B1 holds 50, so FEFO splits into B1 + B2
const b2 = sql1(`select "Id" from inv."ProductBatches" where "BatchNumber"='INV2-B2-${f.tag}'`);
D.override = await dist(family, [[tracked, 4, b2]]);
D.sourceSupplier = await dist(family, [[untracked, 5]], { source: 'Supplier', supplierId: donor });
D.cancelled = await dist(family, [[untracked, 1]]);
await api('PUT', `/api/inventory/distributions/${D.cancelled}/cancel`, A, { reason: 'KPROOF INV2 إلغاء صرف' }, [204]);
D.merged = await dist(fam2, [[untracked, 2]]); // on the family that is merged below
note('distributions', D);

// ---- returns ----
const T = {};
const ret = async (body, lines, confirm = true) => {
  const id = (await api('POST', '/api/inventory/returns', A, { warehouseId: main, returnDate: today(), notes: 'KPROOF INV2', reason: 'KPROOF INV2 مرتجع', familyId: null, supplierId: null, sourceDistributionId: null, ...body })).id;
  for (const [productId, quantity, batchId = null] of lines) await api('POST', `/api/inventory/returns/${id}/items`, A, { productId, quantity, batchId });
  if (confirm) await api('PUT', `/api/inventory/returns/${id}/confirm`, A, undefined, [204]);
  return id;
};
T.fromFamilyLinked = await ret({ direction: 'FromBeneficiary', familyId: family, sourceDistributionId: D.fefoSplit }, [[tracked, 2]]);
T.toSupplier = await ret({ direction: 'ToSupplier', supplierId: vendor }, [[tracked2, 2]]);
T.cancelled = await ret({ direction: 'ToSupplier', supplierId: vendor }, [[tracked2, 1]]);
await api('PUT', `/api/inventory/returns/${T.cancelled}/cancel`, A, { reason: 'KPROOF INV2 إلغاء مرتجع' }, [204]);
note('returns', T);

// ---- transfers ----
const X = {};
const trf = async (from, to, lines) => {
  const id = (await api('POST', '/api/inventory/transfers', A, { sourceWarehouseId: from, destinationWarehouseId: to, notes: 'KPROOF INV2' })).id;
  for (const [productId, quantity] of lines) await api('POST', `/api/inventory/transfers/${id}/items`, A, { productId, quantity });
  return id;
};
const items = (id) => sql(`select "Id","DispatchedQuantity" from inv."StockTransferItems" where "TransferId"='${id}'`).split('\n').filter(Boolean).map((l) => l.split(' | '));
X.draft = await trf(main, wh2, [[untracked, 1]]);
X.dispatched = await trf(main, wh2, [[untracked, 3]]);
await api('PUT', `/api/inventory/transfers/${X.dispatched}/dispatch`, A, undefined, [204]);
X.receivedFull = await trf(main, wh2, [[untracked, 4]]);
await api('PUT', `/api/inventory/transfers/${X.receivedFull}/dispatch`, A, undefined, [204]);
await api('PUT', `/api/inventory/transfers/${X.receivedFull}/receive`, A, { items: [], discrepancyReason: null }, [204]);
X.receivedShort = await trf(main, wh2, [[tracked2, 5]]);
await api('PUT', `/api/inventory/transfers/${X.receivedShort}/dispatch`, A, undefined, [204]);
await api('PUT', `/api/inventory/transfers/${X.receivedShort}/receive`, A, { items: items(X.receivedShort).map(([id, q]) => ({ transferItemId: id, receivedQuantity: Number(q) - 2 })), discrepancyReason: 'KPROOF INV2 فقد أثناء النقل' }, [204]);
X.cancelledAfterDispatch = await trf(wh2, main, [[untracked, 2]]);
await api('PUT', `/api/inventory/transfers/${X.cancelledAfterDispatch}/dispatch`, A, undefined, [204]);
await api('PUT', `/api/inventory/transfers/${X.cancelledAfterDispatch}/cancel`, A, undefined, [204]);
note('transfers', X);
note('transitLossAdjustment', sql1(`select "Id" from inv."StockAdjustments" where "Reason"=6 and "ReasonText" like '%${sql1(`select "TransferNumber" from inv."StockTransfers" where "Id"='${X.receivedShort}'`)}%'`));

// ---- adjustments ----
const J = {};
const adj = async (warehouseId, reason, reasonText, lines, confirm = true) => {
  const id = (await api('POST', '/api/inventory/adjustments', A, { warehouseId, adjustmentDate: today(), reason, reasonText })).id;
  for (const [productId, batchId, countedQuantity] of lines) await api('POST', `/api/inventory/adjustments/${id}/items`, A, { productId, batchId, countedQuantity });
  if (confirm) await api('PUT', `/api/inventory/adjustments/${id}/confirm`, A, undefined, [204]);
  return id;
};
const stockOf = (p, w, b = null) => Number(sql1(`select coalesce(sum("Quantity"),0) from inv."Stock" where "ProductId"='${p}' and "WarehouseId"='${w}'${b ? ` and "BatchId"='${b}'` : ''}`));
J.draft = await adj(main, 'PhysicalCountDifference', null, [[untracked, null, stockOf(untracked, main) - 1]], false);
J.trackedConfirmed = await adj(main, 'Damaged', null, [[tracked2, sql1(`select "Id" from inv."ProductBatches" where "BatchNumber"='INV2-C1-${f.tag}'`), stockOf(tracked2, main) - 1]]);
J.untrackedPlus = await adj(main, 'PhysicalCountDifference', null, [[untracked, null, stockOf(untracked, main) + 3]]);
J.untrackedMinus = await adj(main, 'PhysicalCountDifference', null, [[untracked, null, stockOf(untracked, main) - 4]]);
J.otherWithText = await adj(wh2, 'Other', 'KPROOF INV2 سبب آخر', [[untracked, null, stockOf(untracked, wh2) - 1]]);
note('adjustments', J);

// ---- kitchen issue on a request (Confirmed) + Draft; kitchen return receipt Pending + Received short ----
await f.storeReceipt([[untracked, 30, 2], [tracked2, 10, 3, `INV2-K1-${f.tag}`, dayOffset(250)]], { supplierId: donor });
const req = await f.manualRequest([[untracked, 8], [tracked2, 4]]);
const delivery = await f.issue(req); // Confirmed kitchen issue
await f.receive(delivery);
const issueConfirmed = sql1(`select "SourceIssueId" from kit."KitchenDeliveries" where "Id"='${delivery}'`);
const req2 = await f.manualRequest([[untracked, 2]]);
const issueDraft = (await api('POST', '/api/inventory/kitchen-issues', t.km, { warehouseId: ids.store, kitchenId: ids.kitchen, requestId: req2 })).id;
await api('POST', `/api/inventory/kitchen-issues/${issueDraft}/items`, t.km, { productId: untracked, quantity: 1, overrideBatchId: null });
note('kitchenIssues', { confirmed: issueConfirmed, draft: issueDraft, request: req, request2: req2 });

const lots = sql(`select "ProductId","SourceBatchId","WarehouseId","Quantity" from kit."KitchenStock" where "KitchenId"='${ids.kitchen}' and "Quantity">0`).split('\n').filter(Boolean).map((l) => l.split(' | '));
const lotOf = (p) => lots.find((l) => l[0] === p) ?? fail(`no kitchen lot for ${p}`);
const materialReturn = async (lines) => {
  const id = (await api('POST', '/api/material-returns', t.km, { kitchenId: ids.kitchen })).id;
  for (const [productId, qty] of lines) { const [, batch, wh] = lotOf(productId); await api('POST', `/api/material-returns/${id}/lines`, t.km, { productId, sourceBatchId: batch, warehouseId: wh, quantity: qty }); }
  await api('PUT', `/api/material-returns/${id}/confirm`, t.km, undefined, [204]);
  return id;
};
const kr1 = await materialReturn([[untracked, 2]]); // stays Pending in Inventory
const kr2 = await materialReturn([[untracked, 1], [tracked2, 2]]); // received short
const krrOf = (src) => waitFor(() => sql1(`select "Id" from inv."KitchenReturnReceipts" where "SourceReturnId"='${src}'`), 'kitchen return receipt');
const krrPending = await krrOf(kr1);
const krrShort = await krrOf(kr2);
const krItems = sql(`select "Id","ReturnedQty" from inv."KitchenReturnReceiptItems" where "ReceiptId"='${krrShort}'`).split('\n').filter(Boolean).map((l) => l.split(' | '));
await api('PUT', `/api/inventory/kitchen-return-receipts/${krrShort}/receive`, A, { items: krItems.map(([id, q], i) => ({ itemId: id, receivedQty: i === 0 ? Number(q) - 1 : Number(q) })), discrepancyReason: 'KPROOF INV2 نقص في المرتجع' }, [204]);
note('kitchenReturnReceipts', { pending: krrPending, receivedShort: krrShort });

// ---- merged family with a distribution ----
const head2 = sql1(`select "Id" from ben."Beneficiaries" where "FamilyId"='${fam2}' and "IsHead"`);
const mergeR = await api('POST', `/api/families/${fam2}/merge`, A, { intoFamilyId: family, relations: [{ beneficiaryId: head2, relation: 'Brother' }], reasonKind: 'Other', reasonText: 'KPROOF INV2 دمج أسرة' }, [204, 409]);
note('merge', mergeR ? `refused: ${JSON.stringify(mergeR).slice(0, 200)}` : `merged ${fam2} → ${family}`);

const file = process.env.INV2_FIXTURE_OUT || `/home/user/backups/inv2-fixture-${f.tag}.json`;
writeFileSync(file, JSON.stringify(out, null, 2));
log(`INV2 fixture ${f.tag} written to ${file}`);
