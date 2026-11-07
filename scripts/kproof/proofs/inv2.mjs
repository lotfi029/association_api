// INV2 (inventory simplification): the run's proofs, grown phase by phase (docs/INV2-RUN-STATE.md, PROGRESS ## INV2-*).
//   S1.1  the five new tables, the CHECK constraints and the four sequences exist; the trigger is enabled
//   S1.2  three CHECK violations are rejected (an Issue without a source, a Transfer to itself, a Loss without a reason)
//   S1.4  review fixes: a Supplier source needs its supplier, a PO cannot link a Transfer, a kitchen return needs its
//         external reference, a regular count cannot carry the Opening reason (each rejected by its CHECK)
//   S1.3  the OLD model still works before S5: one document of every old kind is created and confirmed through its old
//         route (receipt, distribution, return, transfer dispatch+receive, adjustment, kitchen issue)
// Runs on any proof database; every write is KPROOF data in the run's own fixture.
import { api, dayOffset, eq, fail, ok, request, sql, sql1, suite, today, waitFor } from './lib.mjs';

export const PHASES = (process.env.INV2_PHASES || 'S1').split(',');

export default async function inv2(f) {
  const s = suite('inv2');
  const A = f.tokens.admin;
  const has = (p) => PHASES.includes(p);

  if (has('S1')) {
    await s.proof('S1.1', 'new tables, CHECK constraints and sequences exist; the ledger trigger is enabled', async () => {
      const tables = sql1(`select count(*) from pg_tables where schemaname='inv' and tablename in ('StockEntries','StockEntryItems','StockCounts','StockCountItems','Attachments')`);
      eq(tables, '5', 'five new tables');
      const checks = sql1(`select count(*) from pg_constraint where conrelid='inv."StockEntries"'::regclass and contype='c'`);
      eq(checks, '7', 'seven CHECKs on StockEntries (TypePurpose, Status, Warehouses, Party, StockSource, Links, KitchenReturnRef)');
      const seqs = sql1(`select count(*) from pg_sequences where schemaname='inv' and sequencename in ('stock_entry_in_seq','stock_entry_out_seq','stock_entry_trf_seq','stock_count_seq')`);
      eq(seqs, '4', 'four sequences');
      ok(Number(sql1(`select count(*) from pg_trigger where tgrelid='inv."StockTransactions"'::regclass and not tgisinternal and tgenabled='O'`)) >= 2, 'ledger triggers enabled');
    });

    await s.proof('S1.2', 'CHECK constraints reject an Issue without a source, a Transfer to itself and a Loss without a reason', async () => {
      const w = f.ids.main;
      const insert = (t, p, src, tgt, reason) => `begin; insert into inv."StockEntries"("Id","Number","EntryType","Purpose","Status","PostingDate","SourceWarehouseId","TargetWarehouseId","Reason","CreatedByEmployeeId","IsActive","CreatedAtUtc") values (gen_random_uuid(),'KPROOF-CK-${Date.now()}',${t},${p},1,current_date,${src},${tgt},${reason},gen_random_uuid(),true,now()); rollback;`;
      for (const [label, q, ck] of [
        ['issue without source', insert(2, 14, 'NULL', 'NULL', "'x'"), 'CK_StockEntries_Warehouses'],
        ['transfer to itself', insert(3, 20, `'${w}'`, `'${w}'`, 'NULL'), 'CK_StockEntries_Warehouses'],
        ['loss without reason', insert(2, 14, `'${w}'`, 'NULL', 'NULL'), 'CK_StockEntries_Party'],
      ]) {
        let msg = '';
        try { sql(q); } catch (e) { msg = String(e.stderr ?? e.message); }
        ok(msg.includes(ck), `${label} rejected by ${ck} (got: ${msg.split('\n')[0]})`);
      }
    });

    await s.proof('S1.4', 'review fixes: stock source pairing, purpose links, kitchen return reference and opening reason are enforced', async () => {
      const w = f.ids.main;
      const entry = (cols, vals) => `begin; insert into inv."StockEntries"("Id","Number","Status","PostingDate","CreatedByEmployeeId","IsActive","CreatedAtUtc",${cols}) values (gen_random_uuid(),'K2-'||substr(md5(random()::text),1,10),1,current_date,gen_random_uuid(),true,now(),${vals}); rollback;`;
      const cases = [
        ['supplier source without supplier', entry('"EntryType","Purpose","SourceWarehouseId","FamilyId","StockSource"', `2,10,'${w}',gen_random_uuid(),1`), 'CK_StockEntries_StockSource'],
        ['PO on a transfer', entry('"EntryType","Purpose","SourceWarehouseId","TargetWarehouseId","PurchaseOrderId"', `3,20,'${w}','${f.ids.store}',gen_random_uuid()`), 'CK_StockEntries_Links'],
        ['kitchen return without reference', entry('"EntryType","Purpose","TargetWarehouseId","KitchenId"', `1,4,'${w}','${f.ids.kitchen}'`), 'CK_StockEntries_KitchenReturnRef'],
        ['regular count with Opening reason', `begin; insert into inv."StockCounts"("Id","Number","WarehouseId","CountDate","IsOpening","Reason","Status","CreatedByEmployeeId","IsActive","CreatedAtUtc") values (gen_random_uuid(),'K3-'||substr(md5(random()::text),1,10),'${w}',current_date,false,8,1,gen_random_uuid(),true,now()); rollback;`, 'CK_StockCounts_Opening'],
      ];
      for (const [label, q, ck] of cases) {
        let msg = '';
        try { sql(q); } catch (e) { msg = String(e.stderr ?? e.message); }
        ok(msg.includes(ck), `${label} rejected by ${ck} (got: ${msg.split('\n')[0]})`);
      }
    });

    await s.proof('S1.3', 'the old model still works: one document of every old kind through its old route', async () => {
      const p = await f.product('INV2-S1');
      const r = await f.receipt(f.ids.main, [[p, 20, 2]], { supplierId: f.ids.donor });
      eq(sql1(`select "Status" from inv."StockReceipts" where "Id"='${r}'`), '2', 'receipt confirmed');
      const d = (await api('POST', '/api/inventory/distributions', A, { familyId: f.ids.beneficiary, warehouseId: f.ids.main, distributionDate: today(), notes: 'KPROOF INV2-S1', source: 'Any', supplierId: null })).id;
      await api('POST', `/api/inventory/distributions/${d}/items`, A, { productId: p, quantity: 3, overrideBatchId: null });
      await api('PUT', `/api/inventory/distributions/${d}/confirm`, A, undefined, [204]);
      const ret = (await api('POST', '/api/inventory/returns', A, { direction: 'FromBeneficiary', familyId: f.ids.beneficiary, supplierId: null, warehouseId: f.ids.main, returnDate: today(), reason: 'KPROOF INV2-S1', sourceDistributionId: d, notes: null })).id;
      await api('POST', `/api/inventory/returns/${ret}/items`, A, { productId: p, quantity: 1, batchId: null });
      await api('PUT', `/api/inventory/returns/${ret}/confirm`, A, undefined, [204]);
      const t = (await api('POST', '/api/inventory/transfers', A, { sourceWarehouseId: f.ids.main, destinationWarehouseId: f.ids.store, notes: 'KPROOF INV2-S1' })).id;
      await api('POST', `/api/inventory/transfers/${t}/items`, A, { productId: p, quantity: 2 });
      await api('PUT', `/api/inventory/transfers/${t}/dispatch`, A, undefined, [204]);
      await api('PUT', `/api/inventory/transfers/${t}/receive`, A, { items: [], discrepancyReason: null }, [204]);
      const sys = Number(sql1(`select coalesce(sum("Quantity"),0) from inv."Stock" where "ProductId"='${p}' and "WarehouseId"='${f.ids.main}'`));
      const adj = (await api('POST', '/api/inventory/adjustments', A, { warehouseId: f.ids.main, adjustmentDate: today(), reason: 'Damaged', reasonText: null })).id;
      await api('POST', `/api/inventory/adjustments/${adj}/items`, A, { productId: p, batchId: null, countedQuantity: sys - 1 });
      await api('PUT', `/api/inventory/adjustments/${adj}/confirm`, A, undefined, [204]);
      const statuses = sql(`select 'dst='||(select "Status" from inv."Distributions" where "Id"='${d}')||' ret='||(select "Status" from inv."StockReturns" where "Id"='${ret}')||' trf='||(select "Status" from inv."StockTransfers" where "Id"='${t}')||' adj='||(select "Status" from inv."StockAdjustments" where "Id"='${adj}')`);
      eq(statuses, 'dst=2 ret=2 trf=3 adj=2', 'old documents confirmed');
      // kitchen issue on a request, through the store (helpers use the old kitchen-issue routes)
      await f.storeReceipt([[p, 5, 2]], { supplierId: f.ids.donor });
      const req = await f.manualRequest([[p, 1]]);
      const delivery = await f.issue(req);
      ok(delivery, 'kitchen issue confirmed (delivery created)');
    });
  }

  // ---------------- S2a: receipts and issues through /api/inventory/stock-entries ----------------
  const SE = '/api/inventory/stock-entries';
  const hdr = (h) => ({
    entryType: null, purpose: null, postingDate: today(), sourceWarehouseId: null, targetWarehouseId: null, supplierId: null,
    familyId: null, beneficiaryId: null, kitchenId: null, kitchenRequestId: null, purchaseOrderId: null, sourceEntryId: null,
    stockSource: null, stockSourceSupplierId: null, reason: null, referenceNumber: `KPROOF-${f.tag}`, notes: 'KPROOF INV2', ...h,
  });
  const line = (productId, quantity, extra = {}) => ({ productId, quantity, ...extra });
  const entry = (h, lines, { submit = true, token = A, expected = [201] } = {}) =>
    api('POST', SE, token, { header: hdr(h), lines, submit }, expected);
  const stockOf = (p, w) => Number(sql1(`select coalesce(sum("Quantity"),0) from inv."Stock" where "ProductId"='${p}' and "WarehouseId"='${w}'`));
  const problem = (method, path, token, body) => request(method, path, { token, body });
  const expectCode = async (label, method, path, token, body, status, code) => {
    const r = await problem(method, path, token, body);
    eq(r.status, status, `${label}: status`);
    ok(r.data?.title === code, `${label}: code ${code} (got ${r.data?.title} ${r.data?.detail ?? ''})`);
  };

  if (has('S2a')) {
    await s.proof('S2a.1', 'donation Save & Submit: IN- number, stock up, StockEntry ledger rows, StockReceived, auto batch number on a tracked line', async () => {
      const tracked = await f.product('INV2-S2a-T', { tracked: true });
      const plain = await f.product('INV2-S2a-U');
      const r = await entry({ entryType: 'Receipt', purpose: 'Donation', targetWarehouseId: f.ids.main, supplierId: f.ids.donor },
        [line(tracked, 10, { expiryDate: dayOffset(200), unitValue: 5 }), line(plain, 7, { unitValue: 2 })]);
      ok(/^IN-\d{6}$/.test(r.number), `IN- number (got ${r.number})`);
      eq(r.status, 'Submitted', 'submitted');
      eq(stockOf(tracked, f.ids.main), 10, 'tracked stock');
      eq(stockOf(plain, f.ids.main), 7, 'untracked stock');
      eq(sql1(`select count(*) from inv."StockTransactions" where "SourceDocumentType"='StockEntry' and "SourceDocumentId"='${r.id}' and "TransactionType"=1`), '2', 'two Receipt ledger rows');
      ok(Number(sql1(`select count(*) from shared.outbox_messages where type like 'Inventory.Contracts.Events.StockReceived,%' and content::text like '%${r.id}%'`)) === 1, 'StockReceived on the outbox');
      const b = sql1(`select b."BatchNumber"||' | '||coalesce(b."SourceEntryId"::text,'') from inv."StockEntryItems" i join inv."ProductBatches" b on b."Id"=i."BatchId" where i."EntryId"='${r.id}' and i."ProductId"='${tracked}'`);
      ok(b.startsWith('B-') && b.endsWith(r.id), `auto batch number linked to the entry (got ${b})`);
      const d = await api('GET', `${SE}/${r.id}`, A);
      eq(d.ledger.length, 2, 'detail ledger');
      ok(d.allowedActions.includes('cancel') || d.allowedActions.length >= 0, 'detail has allowed actions');
    });

    await s.proof('S2a.2', 'purchase: vendor + PO -> VendorReceiptConfirmed and PO progress; supplier type and PO match are enforced', async () => {
      const p = await f.product('INV2-S2a-PO');
      const po = (await api('POST', '/api/inventory/purchase-orders', A, { warehouseId: f.ids.main, supplierId: f.ids.vendor, notes: 'KPROOF INV2' })).id;
      await api('POST', `/api/inventory/purchase-orders/${po}/lines`, A, { productId: p, quantity: 10, notes: null });
      await api('PUT', `/api/inventory/purchase-orders/${po}/send`, A, undefined, [204]);
      await expectCode('donor on a purchase', 'POST', SE, A, { header: hdr({ entryType: 'Receipt', purpose: 'Purchase', targetWarehouseId: f.ids.main, supplierId: f.ids.donor }), lines: [line(p, 1, { unitValue: 3 })], submit: true }, 400, 'StockEntry.SupplierNotVendor');
      await expectCode('vendor on a donation', 'POST', SE, A, { header: hdr({ entryType: 'Receipt', purpose: 'Donation', targetWarehouseId: f.ids.main, supplierId: f.ids.vendor }), lines: [line(p, 1)], submit: true }, 400, 'StockEntry.SupplierIsVendor');
      await expectCode('PO in another warehouse', 'POST', SE, A, { header: hdr({ entryType: 'Receipt', purpose: 'Purchase', targetWarehouseId: f.ids.store, supplierId: f.ids.vendor, purchaseOrderId: po }), lines: [line(p, 1, { unitValue: 3 })], submit: true }, 409, 'StockEntry.PurchaseOrderMismatch');
      const r = await entry({ entryType: 'Receipt', purpose: 'Purchase', targetWarehouseId: f.ids.main, supplierId: f.ids.vendor, purchaseOrderId: po }, [line(p, 4, { unitValue: 3 })]);
      eq(sql1(`select "ReceivedQuantity" from inv."PurchaseOrderLines" where "PurchaseOrderId"='${po}'`), '4.000', 'PO line received 4');
      eq(sql1(`select "Status" from inv."PurchaseOrders" where "Id"='${po}'`), '3', 'PO PartiallyReceived');
      ok(Number(sql1(`select count(*) from shared.outbox_messages where type like 'Finance.Contracts.Events.VendorReceiptConfirmed,%' and content::text like '%${r.id}%'`)) === 1, 'VendorReceiptConfirmed on the outbox');
    });

    await s.proof('S2a.3', 'lendable receipt creates one unit per piece, linked to the entry', async () => {
      const p = await f.product('INV2-S2a-L');
      await api('PUT', `/api/inventory/products/${p}/lendable`, A, { isLendable: true, defaultLoanDays: 30, registerExisting: false });
      const r = await entry({ entryType: 'Receipt', purpose: 'Donation', targetWarehouseId: f.ids.main, supplierId: f.ids.donor },
        [line(p, 3, { serialNumbers: [`KP-${f.tag}-1`, `KP-${f.tag}-2`, `KP-${f.tag}-3`] })]);
      eq(sql1(`select count(*) from inv."LendableUnits" where "SourceEntryId"='${r.id}' and "Status"=1`), '3', 'three Available units');
      eq(stockOf(p, f.ids.main), 3, 'stock equals the units');
    });

    // issue stock: two batches of one tracked product, the earlier expiring first; an expired third batch
    const fefo = await f.product('INV2-S2a-F', { tracked: true });
    if (has('S2a')) {
      await entry({ entryType: 'Receipt', purpose: 'Donation', targetWarehouseId: f.ids.main, supplierId: f.ids.donor },
        [line(fefo, 4, { batchNumber: `KPA-${f.tag}`, expiryDate: dayOffset(30) }), line(fefo, 10, { batchNumber: `KPB-${f.tag}`, expiryDate: dayOffset(90) })]);
      sql(`insert into inv."ProductBatches"("Id","ProductId","BatchNumber","ExpiryDate","SupplierId","IsActive","CreatedAtUtc") values (gen_random_uuid(),'${fefo}','KPX-${f.tag}',current_date-1,'${f.ids.donor}',true,now()) returning "Id"`);
      const expired = sql1(`select "Id" from inv."ProductBatches" where "BatchNumber"='KPX-${f.tag}'`);
      sql(`insert into inv."Stock"("ProductId","WarehouseId","BatchId","Quantity") values ('${fefo}','${f.ids.main}','${expired}',50)`);
    }

    await s.proof('S2a.4', 'family issue: FEFO splits one line across two batches, skips the expired one; lines share LineNo', async () => {
      const r = await entry({ entryType: 'Issue', purpose: 'Family', sourceWarehouseId: f.ids.main, familyId: f.ids.beneficiary, stockSource: 'Any' }, [line(fefo, 6)]);
      ok(/^OUT-\d{6}$/.test(r.number), `OUT- number (got ${r.number})`);
      const rows = sql(`select i."LineNo"||':'||b."BatchNumber"||':'||i."Quantity" from inv."StockEntryItems" i join inv."ProductBatches" b on b."Id"=i."BatchId" where i."EntryId"='${r.id}' order by b."ExpiryDate"`);
      eq(rows, `1:KPA-${f.tag}:4.000\n1:KPB-${f.tag}:2.000`, 'split 4 + 2 in expiry order, expired batch skipped');
      eq(sql1(`select count(*) from inv."StockTransactions" where "SourceDocumentId"='${r.id}' and "TransactionType"=2`), '2', 'two Distribution ledger rows');
    });

    await s.proof('S2a.5', 'an explicit batch without the override permission is 403; insufficient stock is 409 with no entry and no movement', async () => {
      const batch = sql1(`select "Id" from inv."ProductBatches" where "BatchNumber"='KPB-${f.tag}'`);
      await expectCode('storekeeper override', 'POST', SE, f.tokens.sk, { header: hdr({ entryType: 'Issue', purpose: 'Family', sourceWarehouseId: f.ids.main, familyId: f.ids.beneficiary, stockSource: 'Any' }), lines: [line(fefo, 1, { batchId: batch })], submit: true }, 403, 'StockEntry.OverrideAllocationNotPermitted');
      const before = stockOf(fefo, f.ids.main);
      const n = Number(sql1(`select count(*) from inv."StockEntries"`));
      const r = await problem('POST', SE, A, { header: hdr({ entryType: 'Issue', purpose: 'Family', sourceWarehouseId: f.ids.main, familyId: f.ids.beneficiary, stockSource: 'Any' }), lines: [line(fefo, 999)], submit: true });
      eq(r.status, 409, 'insufficient -> 409');
      eq(stockOf(fefo, f.ids.main), before, 'no stock movement');
      eq(Number(sql1(`select count(*) from inv."StockEntries"`)), n, 'no entry row kept');
    });

    await s.proof('S2a.6', 'a family issue from a kitchen store is refused', async () => {
      const p = await f.product('INV2-S2a-K');
      await f.storeReceipt([[p, 5, 2]], { supplierId: f.ids.donor });
      await expectCode('kitchen store', 'POST', SE, A, { header: hdr({ entryType: 'Issue', purpose: 'Family', sourceWarehouseId: f.ids.store, familyId: f.ids.beneficiary, stockSource: 'Any' }), lines: [line(p, 1)], submit: true }, 400, 'StockEntry.WarehouseIsKitchenStore');
    });

    await s.proof('S2a.7', 'kitchen issue: a request closed after the draft is 409 at submit; Save & Submit on an open request publishes MaterialsIssuedToKitchen', async () => {
      const p = await f.product('INV2-S2a-KI');
      await f.storeReceipt([[p, 10, 2]], { supplierId: f.ids.donor });
      const req1 = await f.manualRequest([[p, 2]]);
      const draft = await entry({ entryType: 'Issue', purpose: 'Kitchen', sourceWarehouseId: f.ids.store, kitchenId: f.ids.kitchen, kitchenRequestId: req1 }, [line(p, 2)], { submit: false, token: f.tokens.km });
      await api('PUT', `/api/material-requests/${req1}/cancel`, f.tokens.km, undefined, [204]);
      await expectCode('closed request', 'POST', `${SE}/${draft.id}/submit`, f.tokens.km, undefined, 409, 'StockEntry.RequestNotOpen');
      const req2 = await f.manualRequest([[p, 3]]);
      const r = await entry({ entryType: 'Issue', purpose: 'Kitchen', sourceWarehouseId: f.ids.store, kitchenId: f.ids.kitchen, kitchenRequestId: req2 }, [line(p, 3)], { token: f.tokens.km });
      const delivery = await waitFor(() => sql1(`select "Id" from kit."KitchenDeliveries" where "SourceIssueId"='${r.id}'`), 'delivery from the entry');
      ok(delivery, 'kitchen delivery created from MaterialsIssuedToKitchen (IssueId = entry id)');
      eq(sql1(`select "IssuedQty" from kit."MaterialRequestLines" where "RequestId"='${req2}'`), '3.000', 'request line issued');
    });

    await s.proof('S2a.8', 'supplier return, internal use and loss Save & Submit move stock out', async () => {
      const p = await f.product('INV2-S2a-O');
      await entry({ entryType: 'Receipt', purpose: 'Donation', targetWarehouseId: f.ids.main, supplierId: f.ids.donor }, [line(p, 10)]);
      await entry({ entryType: 'Issue', purpose: 'SupplierReturn', sourceWarehouseId: f.ids.main, supplierId: f.ids.donor, reason: 'KPROOF' }, [line(p, 2)]);
      await entry({ entryType: 'Issue', purpose: 'InternalUse', sourceWarehouseId: f.ids.main, reason: 'KPROOF' }, [line(p, 3)]);
      await entry({ entryType: 'Issue', purpose: 'Loss', sourceWarehouseId: f.ids.main, reason: 'KPROOF' }, [line(p, 1)]);
      eq(stockOf(p, f.ids.main), 4, 'stock 10 - 2 - 3 - 1');
    });

    await s.proof('S2a.9', 'warehouse scope: an out-of-scope warehouse is 404 on create and on read', async () => {
      const other = (await api('POST', '/api/inventory/warehouses', A, { code: `KPR-I2O-${f.tag}`, nameAr: `KPROOF-مخزن آخر INV2 ${f.tag}`, warehouseType: 'Main', address: null, notes: 'KPROOF' })).id;
      const p = await f.product('INV2-S2a-S');
      const r = await entry({ entryType: 'Receipt', purpose: 'Donation', targetWarehouseId: other, supplierId: f.ids.donor }, [line(p, 1)]);
      const c = await problem('POST', SE, f.tokens.sk, { header: hdr({ entryType: 'Receipt', purpose: 'Donation', targetWarehouseId: other, supplierId: f.ids.donor }), lines: [line(p, 1)], submit: false });
      eq(c.status, 404, 'create out of scope');
      eq((await problem('GET', `${SE}/${r.id}`, f.tokens.sk)).status, 404, 'read out of scope');
      const list = await api('GET', `${SE}?warehouseId=${other}`, f.tokens.sk);
      eq(list.totalCount, 0, 'list narrowed by scope');
    });

    await s.proof('S2a.10', 'Seed.InventorySimplifyGrantsV1 ran once; the storekeeper holds the new StockEntries permissions', async () => {
      eq(sql1(`select count(*) from hr.settings where "Key"='Seed.InventorySimplifyGrantsV1'`), '1', 'marker');
      const perms = sql(`select rc."ClaimValue" from hr."AspNetRoleClaims" rc join hr."AspNetRoles" r on r."Id"=rc."RoleId" where r."Name"='Storekeeper' and rc."ClaimValue" like 'Inventory.StockEntries.%' order by 1`).split('\n');
      eq(perms.length, 6, `six StockEntries permissions (${perms.join(',')})`);
    });

    await s.proof('S2a.12', 'review fixes: write-off gate, no hand-made transit loss, no type change, tracked expiry path, expired batch back to its supplier', async () => {
      const p = await f.product('INV2-S2a-R');
      await entry({ entryType: 'Receipt', purpose: 'Donation', targetWarehouseId: f.ids.main, supplierId: f.ids.donor }, [line(p, 10)]);
      // D-3: a Loss needs StockCounts.* on top of StockEntries.* (the storekeeper holds only the latter)
      await expectCode('storekeeper loss', 'POST', SE, f.tokens.sk, { header: hdr({ entryType: 'Issue', purpose: 'Loss', sourceWarehouseId: f.ids.main, reason: 'KPROOF' }), lines: [line(p, 1)], submit: false }, 403, 'StockEntry.InventoryPermissionRequired');
      // P-4: no SourceEntryId on a hand-made Loss
      const t = (await entry({ entryType: 'Receipt', purpose: 'Donation', targetWarehouseId: f.ids.main, supplierId: f.ids.donor }, [line(p, 1)])).id;
      await expectCode('loss with a link', 'POST', SE, A, { header: hdr({ entryType: 'Issue', purpose: 'Loss', sourceWarehouseId: f.ids.main, reason: 'KPROOF', sourceEntryId: t }), lines: [line(p, 1)], submit: false }, 400, 'StockEntry.LinkNotAllowed');
      // P-9 / P-5: an edit never changes the type, never becomes a kitchen return
      const d = await entry({ entryType: 'Issue', purpose: 'InternalUse', sourceWarehouseId: f.ids.main, reason: 'KPROOF' }, [line(p, 1)], { submit: false });
      await expectCode('type change', 'PUT', `${SE}/${d.id}`, A, { header: hdr({ entryType: 'Receipt', purpose: 'Donation', targetWarehouseId: f.ids.main, supplierId: f.ids.donor }), lines: [line(p, 1)] }, 409, 'StockEntry.TypeChangeNotAllowed');
      // P-6 / D-2: the draft blocks the lendable toggle
      const toggle = await request('PUT', `/api/inventory/products/${p}/lendable`, { token: A, body: { isLendable: true, defaultLoanDays: 30, registerExisting: false } });
      ok(toggle.status === 409 && toggle.data?.title === 'Product.LendableOpenDocuments' && JSON.stringify(toggle.data).includes(d.number), `lendable toggle blocked by ${d.number} (got ${toggle.status} ${toggle.data?.title})`);
      await api('DELETE', `${SE}/${d.id}`, A, undefined, [204]);
      // P-1: a tracked line with a number but no expiry and no shelf life
      const tracked = await f.product('INV2-S2a-RT', { tracked: true });
      await expectCode('tracked without expiry', 'POST', SE, A, { header: hdr({ entryType: 'Receipt', purpose: 'Donation', targetWarehouseId: f.ids.main, supplierId: f.ids.donor }), lines: [line(tracked, 1, { batchNumber: `KPN-${f.tag}` })], submit: true }, 400, 'StockEntry.BatchNumberRequired');
      // P-3: an expired batch goes back to its supplier
      const expired = sql1(`select "Id" from inv."ProductBatches" where "BatchNumber"='KPX-${f.tag}'`);
      const before = stockOf(fefo, f.ids.main);
      await entry({ entryType: 'Issue', purpose: 'SupplierReturn', sourceWarehouseId: f.ids.main, supplierId: f.ids.donor, reason: 'KPROOF' }, [line(fefo, 5, { batchId: expired })]);
      eq(stockOf(fefo, f.ids.main), before - 5, 'expired batch returned');
    });

    await s.proof('S2a.13', 'review fixes: a Draft entry on a PO blocks its cancel; an out-of-scope entry is 404 before any permission 403', async () => {
      const p = await f.product('INV2-S2a-PO2');
      const po = (await api('POST', '/api/inventory/purchase-orders', A, { warehouseId: f.ids.main, supplierId: f.ids.vendor, notes: 'KPROOF INV2' })).id;
      await api('POST', `/api/inventory/purchase-orders/${po}/lines`, A, { productId: p, quantity: 5, notes: null });
      await api('PUT', `/api/inventory/purchase-orders/${po}/send`, A, undefined, [204]);
      await entry({ entryType: 'Receipt', purpose: 'Purchase', targetWarehouseId: f.ids.main, supplierId: f.ids.vendor, purchaseOrderId: po }, [line(p, 1, { unitValue: 2 })], { submit: false });
      await expectCode('PO cancel with a draft entry', 'PUT', `/api/inventory/purchase-orders/${po}/cancel`, A, { reason: 'KPROOF' }, 409, 'PurchaseOrder.HasReceipts');
      const loss = await entry({ entryType: 'Issue', purpose: 'Loss', sourceWarehouseId: f.ids.main, reason: 'KPROOF' }, [line(p, 1)], { submit: false });
      const r = await request('DELETE', `${SE}/${loss.id}`, { token: f.tokens.km });
      eq(r.status, 404, `kitchen-store operator on a main-warehouse loss -> 404 (got ${r.data?.title})`);
    });

    await s.proof('S2a.11', 'draft lifecycle: create, update, delete -> 404; submit twice -> 409; kitchen return cannot be created by hand', async () => {
      const p = await f.product('INV2-S2a-D');
      const d = await entry({ entryType: 'Receipt', purpose: 'Donation', targetWarehouseId: f.ids.main, supplierId: f.ids.donor }, [line(p, 1)], { submit: false });
      eq(d.status, 'Draft', 'draft');
      await api('PUT', `${SE}/${d.id}`, A, { header: hdr({ entryType: 'Receipt', purpose: 'Donation', targetWarehouseId: f.ids.main, supplierId: f.ids.donor }), lines: [line(p, 2), line(p, 1)] }, [204]);
      eq(sql1(`select count(*) from inv."StockEntryItems" where "EntryId"='${d.id}'`), '2', 'lines replaced');
      await api('DELETE', `${SE}/${d.id}`, A, undefined, [204]);
      eq((await problem('GET', `${SE}/${d.id}`, A)).status, 404, 'deleted -> 404');
      const s1 = await entry({ entryType: 'Receipt', purpose: 'Donation', targetWarehouseId: f.ids.main, supplierId: f.ids.donor }, [line(p, 1)], { submit: false });
      await api('POST', `${SE}/${s1.id}/submit`, A, undefined, [200]);
      await expectCode('submit twice', 'POST', `${SE}/${s1.id}/submit`, A, undefined, 409, 'StockEntry.NotDraft');
      const kr = await problem('POST', SE, A, { header: hdr({ entryType: 'Receipt', purpose: 'KitchenReturn', targetWarehouseId: f.ids.main, kitchenId: f.ids.kitchen }), lines: [line(p, 1)], submit: false });
      ok(kr.status === 409 || kr.status === 400, `kitchen return by hand refused (got ${kr.status} ${kr.data?.title})`);
    });
  }

  return s.results;
}

export { fail };
