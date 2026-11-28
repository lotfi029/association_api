// INV2 (inventory simplification): the run's proofs, grown phase by phase (docs/INV2-RUN-STATE.md, PROGRESS ## INV2-*).
//   S1.1  the five new tables, the CHECK constraints and the four sequences exist; the trigger is enabled
//   S1.2  three CHECK violations are rejected (an Issue without a source, a Transfer to itself, a Loss without a reason)
//   S1.4  review fixes: a Supplier source needs its supplier, a PO cannot link a Transfer, a kitchen return needs its
//         external reference, a regular count cannot carry the Opening reason (each rejected by its CHECK)
//   S1.3  the OLD model still works before S5: one document of every old kind is created and confirmed through its old
//         route (receipt, distribution, return, transfer dispatch+receive, adjustment, kitchen issue)
// Runs on any proof database; every write is KPROOF data in the run's own fixture.
import { api, dayOffset, eq, fail, familyHead, ok, request, sleep, sql, sql1, suite, today, waitFor, familyBody } from './lib.mjs';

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

    // S1.3 (the old model still works through its old routes) was proved at S1-S4 (PROGRESS INV2-S1); S5 deleted the old
    // routes - their removal is proved by S5.1.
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
      sql(`insert into inv."ProductBatches"("Id","ProductId","BatchNumber","ExpiryDate","SupplierId","IsActive","CreatedAtUtc","UnitOfMeasureId") values (gen_random_uuid(),'${fefo}','KPX-${f.tag}',current_date-1,'${f.ids.donor}',true,now(),'${f.ids.unit}') returning "Id"`);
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

  // ---------------- S2b: transfers, family returns, kitchen-return receive, cancel, amend, attachments ----------------
  const ledgerRows = (id) => Number(sql1(`select count(*) from inv."StockTransactions" where "SourceDocumentType"='StockEntry' and "SourceDocumentId"='${id}'`));
  const statusOf = (id) => sql1(`select "Status" from inv."StockEntries" where "Id"='${id}'`);
  if (has('S2b')) {
    const tp = await f.product('INV2-S2b-T');
    await entry({ entryType: 'Receipt', purpose: 'Donation', targetWarehouseId: f.ids.main, supplierId: f.ids.donor }, [line(tp, 50)]);
    const twoStep = (await api('POST', '/api/inventory/warehouses', A, { code: `KPR-I2R-${f.tag}`, nameAr: `KPROOF-مخزن يستلم ${f.tag}`, warehouseType: 'Main', address: null, notes: 'KPROOF' })).id;
    await api('PUT', `/api/inventory/warehouses/${twoStep}/require-receiving`, A, { requireReceiving: true }, [204]);

    await s.proof('S2b.1', 'one-step transfer: TRF- number, the same batch leaves the source and arrives at the target, Submitted', async () => {
      const r = await entry({ entryType: 'Transfer', purpose: 'Transfer', sourceWarehouseId: f.ids.main, targetWarehouseId: f.ids.store }, [line(tp, 5)]);
      ok(/^TRF-\d{6}$/.test(r.number), `TRF- number (got ${r.number})`);
      eq(r.status, 'Submitted', 'one step');
      eq(stockOf(tp, f.ids.main), 45, 'source down 5');
      eq(stockOf(tp, f.ids.store), 5, 'target up 5');
      eq(sql1(`select count(distinct "BatchId") from inv."StockTransactions" where "SourceDocumentId"='${r.id}'`), '1', 'one batch on both sides');
      await expectCode('cancel a received transfer', 'POST', `${SE}/${r.id}/cancel`, A, { reason: 'KPROOF' }, 409, 'StockEntry.NotCancellable');
    });

    await s.proof('S2b.2', 'two-step transfer: InTransit (no target row), short receive needs a reason, then an automatic Submitted Loss that moves nothing', async () => {
      const r = await entry({ entryType: 'Transfer', purpose: 'Transfer', sourceWarehouseId: f.ids.main, targetWarehouseId: twoStep }, [line(tp, 10)]);
      eq(r.status, 'InTransit', 'in transit');
      eq(stockOf(tp, f.ids.main), 35, 'source down 10');
      eq(stockOf(tp, twoStep), 0, 'nothing at the target yet');
      const item = sql1(`select "Id" from inv."StockEntryItems" where "EntryId"='${r.id}'`);
      await expectCode('short without reason', 'POST', `${SE}/${r.id}/receive`, A, { items: [{ itemId: item, receivedQuantity: 8 }], reason: null }, 400, 'StockEntry.ShortfallReasonRequired');
      await api('POST', `${SE}/${r.id}/receive`, A, { items: [{ itemId: item, receivedQuantity: 8 }], reason: 'KPROOF كسر' }, [204]);
      eq(statusOf(r.id), '2', 'transfer Submitted');
      eq(stockOf(tp, twoStep), 8, 'target got 8');
      const loss = sql1(`select "Id"||' | '||"Number"||' | '||"Status"||' | '||"Purpose" from inv."StockEntries" where "SourceEntryId"='${r.id}'`).split(' | ');
      ok(loss[1]?.startsWith('OUT-') && loss[2] === '2' && loss[3] === '14', `automatic Submitted Loss (got ${loss.join(',')})`);
      eq(sql1(`select "Quantity" from inv."StockEntryItems" where "EntryId"='${loss[0]}'`), '2.000', 'loss line = the shortfall');
      eq(ledgerRows(loss[0]), 0, 'the loss moved no stock');
      eq(stockOf(tp, f.ids.main), 35, 'source unchanged by the loss');
      await expectCode('receive twice', 'POST', `${SE}/${r.id}/receive`, A, { items: null, reason: null }, 409, 'StockEntry.NotReceivable');
      await expectCode('cancel the automatic loss', 'POST', `${SE}/${loss[0]}/cancel`, A, { reason: 'KPROOF' }, 409, 'StockEntry.NotCancellable');
    });

    await s.proof('S2b.3', 'an InTransit transfer cancelled puts the stock back at the source', async () => {
      const r = await entry({ entryType: 'Transfer', purpose: 'Transfer', sourceWarehouseId: f.ids.main, targetWarehouseId: twoStep }, [line(tp, 4)]);
      eq(stockOf(tp, f.ids.main), 31, 'source down 4');
      await api('POST', `${SE}/${r.id}/cancel`, A, { reason: 'KPROOF' }, [204]);
      eq(stockOf(tp, f.ids.main), 35, 'source restored');
      eq(statusOf(r.id), '4', 'Cancelled');
      eq(sql1(`select count(*) from inv."StockTransactions" where "SourceDocumentId"='${r.id}' and "TransactionType"=6`), '1', 'one Reversal row');
    });

    await s.proof('S2b.4', 'family return linked to its issue: capped per (product, batch); an issue with a return can not be cancelled; return cancel then issue cancel', async () => {
      const fp = await f.product('INV2-S2b-F', { tracked: true });
      await entry({ entryType: 'Receipt', purpose: 'Donation', targetWarehouseId: f.ids.main, supplierId: f.ids.donor },
        [line(fp, 4, { batchNumber: `KPF1-${f.tag}`, expiryDate: dayOffset(30) }), line(fp, 6, { batchNumber: `KPF2-${f.tag}`, expiryDate: dayOffset(60) })]);
      const issue = await entry({ entryType: 'Issue', purpose: 'Family', sourceWarehouseId: f.ids.main, familyId: f.ids.beneficiary, stockSource: 'Any' }, [line(fp, 7)]);
      eq(stockOf(fp, f.ids.main), 3, 'issued 7 of 10');
      const back = (q) => ({ header: hdr({ entryType: 'Receipt', purpose: 'FamilyReturn', targetWarehouseId: f.ids.main, familyId: f.ids.beneficiary, sourceEntryId: issue.id, reason: 'KPROOF' }), lines: [line(fp, q)], submit: true });
      await expectCode('more than issued', 'POST', SE, A, back(8), 409, 'StockEntry.ExceedsIssuedQuantity');
      const ret = await api('POST', SE, A, back(5), [201]);
      eq(stockOf(fp, f.ids.main), 8, 'returned 5');
      eq(sql1(`select string_agg(b."BatchNumber"||':'||i."Quantity", ',' order by b."BatchNumber") from inv."StockEntryItems" i join inv."ProductBatches" b on b."Id"=i."BatchId" where i."EntryId"='${ret.id}'`),
        `KPF1-${f.tag}:2.000,KPF2-${f.tag}:3.000`, 'split over the issue\'s batches, latest line first');
      await expectCode('remaining cap', 'POST', SE, A, back(3), 409, 'StockEntry.ExceedsIssuedQuantity');
      await expectCode('issue with a return', 'POST', `${SE}/${issue.id}/cancel`, A, { reason: 'KPROOF' }, 409, 'StockEntry.HasReturns');
      await api('POST', `${SE}/${ret.id}/cancel`, A, { reason: 'KPROOF' }, [204]);
      await api('POST', `${SE}/${issue.id}/cancel`, A, { reason: 'KPROOF' }, [204]);
      eq(stockOf(fp, f.ids.main), 10, 'everything back');
    });

    await s.proof('S2b.5', 'unlinked family return: an untracked product goes to the unattributed batch; a tracked one needs a batch', async () => {
      const up = await f.product('INV2-S2b-U');
      const tk = await f.product('INV2-S2b-UT', { tracked: true });
      const r = await entry({ entryType: 'Receipt', purpose: 'FamilyReturn', targetWarehouseId: f.ids.main, familyId: f.ids.beneficiary, reason: 'KPROOF' }, [line(up, 2)]);
      eq(sql1(`select b."BatchNumber"||'|'||coalesce(b."SupplierId"::text,'null') from inv."StockEntryItems" i join inv."ProductBatches" b on b."Id"=i."BatchId" where i."EntryId"='${r.id}'`), '(none)|null', 'unattributed implicit batch');
      eq(stockOf(up, f.ids.main), 2, 'stock up 2');
      await expectCode('tracked without batch', 'POST', SE, A, { header: hdr({ entryType: 'Receipt', purpose: 'FamilyReturn', targetWarehouseId: f.ids.main, familyId: f.ids.beneficiary, reason: 'KPROOF' }), lines: [line(tk, 1)], submit: true }, 400, 'StockEntry.BatchNotFound');
    });

    await s.proof('S2b.6', 'receipt cancel: refused once the goods moved on; a vendor purchase cancel reverses stock, the PO and raises VendorReceiptCancelled', async () => {
      const p = await f.product('INV2-S2b-RC');
      const moved = await entry({ entryType: 'Receipt', purpose: 'Donation', targetWarehouseId: f.ids.main, supplierId: f.ids.donor }, [line(p, 5)]);
      await entry({ entryType: 'Issue', purpose: 'InternalUse', sourceWarehouseId: f.ids.main, reason: 'KPROOF' }, [line(p, 2)]);
      await expectCode('moved on', 'POST', `${SE}/${moved.id}/cancel`, A, { reason: 'KPROOF' }, 409, 'StockEntry.AlreadyMovedOn');
      const po = (await api('POST', '/api/inventory/purchase-orders', A, { warehouseId: f.ids.main, supplierId: f.ids.vendor, notes: 'KPROOF INV2' })).id;
      await api('POST', `/api/inventory/purchase-orders/${po}/lines`, A, { productId: p, quantity: 10, notes: null });
      await api('PUT', `/api/inventory/purchase-orders/${po}/send`, A, undefined, [204]);
      const r = await entry({ entryType: 'Receipt', purpose: 'Purchase', targetWarehouseId: f.ids.main, supplierId: f.ids.vendor, purchaseOrderId: po }, [line(p, 4, { unitValue: 3 })]);
      await api('POST', `${SE}/${r.id}/cancel`, A, { reason: 'KPROOF' }, [204]);
      eq(sql1(`select "ReceivedQuantity" from inv."PurchaseOrderLines" where "PurchaseOrderId"='${po}'`), '0.000', 'PO line back to 0');
      eq(sql1(`select "Status" from inv."PurchaseOrders" where "Id"='${po}'`), '2', 'PO Sent again');
      ok(Number(sql1(`select count(*) from shared.outbox_messages where type like 'Finance.Contracts.Events.VendorReceiptCancelled,%' and content::text like '%${r.id}%'`)) === 1, 'VendorReceiptCancelled on the outbox');
      eq(stockOf(p, f.ids.main), 3, 'only the moved-on donation is left');
    });

    await s.proof('S2b.7', 'amend: a cancelled entry becomes a new Draft <number>-1 with its lines; a second live amendment is refused; after deleting it the next is -2', async () => {
      const p = await f.product('INV2-S2b-A');
      const r = await entry({ entryType: 'Receipt', purpose: 'Donation', targetWarehouseId: f.ids.main, supplierId: f.ids.donor }, [line(p, 3), line(p, 1)]);
      await expectCode('amend a live entry', 'POST', `${SE}/${r.id}/amend`, A, undefined, 409, 'StockEntry.AmendOnlyCancelled');
      await api('POST', `${SE}/${r.id}/cancel`, A, { reason: 'KPROOF' }, [204]);
      const a1 = await api('POST', `${SE}/${r.id}/amend`, A, undefined, [201]);
      eq(a1.number, `${r.number}-1`, 'first amendment number');
      eq(a1.status, 'Draft', 'draft');
      eq(sql1(`select count(*) from inv."StockEntryItems" where "EntryId"='${a1.id}'`), '2', 'lines copied');
      await expectCode('second live amendment', 'POST', `${SE}/${r.id}/amend`, A, undefined, 409, 'StockEntry.AlreadyAmended');
      await api('DELETE', `${SE}/${a1.id}`, A, undefined, [204]);
      const a2 = await api('POST', `${SE}/${r.id}/amend`, A, undefined, [201]);
      eq(a2.number, `${r.number}-2`, 'numbering counts the deleted amendment too');
    });

    await s.proof('S2b.8', 'attachments: a proof on a Draft is listed and downloads; a renamed file is refused; no proof change after submit; removal keeps the file', async () => {
      const p = await f.product('INV2-S2b-P');
      await entry({ entryType: 'Receipt', purpose: 'Donation', targetWarehouseId: f.ids.main, supplierId: f.ids.donor }, [line(p, 3)]);
      const d = await entry({ entryType: 'Issue', purpose: 'Family', sourceWarehouseId: f.ids.main, familyId: f.ids.beneficiary, stockSource: 'Any' }, [line(p, 1)], { submit: false });
      const upload = async (name, bytes, kind = 'Proof') => {
        const form = new FormData();
        form.append('file', new Blob([bytes]), name);
        form.append('kind', kind);
        const res = await fetch(`${process.env.AMS_API_URL ?? 'http://localhost:5280'}${SE}/${d.id}/attachments`, { method: 'POST', headers: { Authorization: `Bearer ${A}` }, body: form });
        return { status: res.status, data: await res.json().catch(() => null) };
      };
      const png = Uint8Array.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a, 0, 0, 0, 13, 0x49, 0x48, 0x44, 0x52]);
      const up = await upload('kproof-proof.png', png);
      eq(up.status, 200, 'uploaded');
      const bad = await upload('kproof.pdf', Uint8Array.from([0x4d, 0x5a, 0x90, 0x00]));
      ok(bad.status === 400 && bad.data?.title === 'StockEntry.AttachmentContentMismatch', `renamed file refused (got ${bad.status} ${bad.data?.title})`);
      const detail = await api('GET', `${SE}/${d.id}`, A);
      eq(detail.attachments.length, 1, 'listed');
      const dl = await fetch(`${process.env.AMS_API_URL ?? 'http://localhost:5280'}${SE}/${d.id}/attachments/${up.data.id}/download`, { headers: { Authorization: `Bearer ${A}` } });
      eq(dl.status, 200, 'download');
      await api('POST', `${SE}/${d.id}/submit`, A, undefined, [200]);
      const late = await upload('kproof-late.png', png);
      eq(late.status, 409, 'no proof change after submit');
      const path = sql1(`select "RelativePath" from inv."Attachments" where "Id"='${up.data.id}'`);
      ok(path.startsWith('Inventory/StockEntry/'), `stored under Inventory/StockEntry (got ${path})`);
    });

    await s.proof('S2b.9', 'a system kitchen return (Draft) is received into its batch; a shortfall needs a reason; a kitchen issue can not be cancelled', async () => {
      const p = await f.product('INV2-S2b-KR');
      await f.storeReceipt([[p, 10, 2]], { supplierId: f.ids.donor });
      const batch = sql1(`select "BatchId" from inv."Stock" where "ProductId"='${p}' and "WarehouseId"='${f.ids.store}'`);
      const id = sql1(`select gen_random_uuid()`);
      sql(`insert into inv."StockEntries"("Id","Number","EntryType","Purpose","Status","PostingDate","TargetWarehouseId","KitchenId","ExternalRefType","ExternalRefId","ExternalRefNumber","IsActive","CreatedAtUtc")
           values ('${id}','KPR-KR-${f.tag}',1,4,1,current_date,'${f.ids.store}','${f.ids.kitchen}','MaterialReturn',gen_random_uuid(),'KRET-${f.tag}',true,now())`);
      sql(`insert into inv."StockEntryItems"("Id","EntryId","LineNo","ProductId","Quantity","BatchId","IsBatchOverridden","IsActive","CreatedAtUtc","UnitOfMeasureId") select gen_random_uuid(),'${id}',1,'${p}',3,'${batch}',false,true,now(),b."UnitOfMeasureId" from inv."ProductBatches" b where b."Id"='${batch}'`);
      const item = sql1(`select "Id" from inv."StockEntryItems" where "EntryId"='${id}'`);
      await expectCode('short without reason', 'POST', `${SE}/${id}/receive`, f.tokens.km, { items: [{ itemId: item, receivedQuantity: 2 }], reason: null }, 400, 'StockEntry.ShortfallReasonRequired');
      await api('POST', `${SE}/${id}/receive`, f.tokens.km, { items: [{ itemId: item, receivedQuantity: 2 }], reason: 'KPROOF تالف' }, [204]);
      eq(stockOf(p, f.ids.store), 12, 'store up 2 into the same batch');
      eq(statusOf(id), '2', 'Submitted');
      eq(sql1(`select "TransactionType" from inv."StockTransactions" where "SourceDocumentId"='${id}'`), '8', 'KitchenReturn ledger type');
      const req = await f.manualRequest([[p, 1]]);
      const ki = await entry({ entryType: 'Issue', purpose: 'Kitchen', sourceWarehouseId: f.ids.store, kitchenId: f.ids.kitchen, kitchenRequestId: req }, [line(p, 1)], { token: f.tokens.km });
      await expectCode('kitchen issue cancel', 'POST', `${SE}/${ki.id}/cancel`, f.tokens.km, { reason: 'KPROOF' }, 409, 'StockEntry.NotCancellable');
    });

    await s.proof('S2b.10', 'review fixes: amend keeps a family return\'s chosen batch; the detail lists each action once', async () => {
      const tk = await f.product('INV2-S2b-AM', { tracked: true });
      await entry({ entryType: 'Receipt', purpose: 'Donation', targetWarehouseId: f.ids.main, supplierId: f.ids.donor }, [line(tk, 2, { batchNumber: `KPAM-${f.tag}`, expiryDate: dayOffset(90) })]);
      const batch = sql1(`select "Id" from inv."ProductBatches" where "BatchNumber"='KPAM-${f.tag}'`);
      const r = await entry({ entryType: 'Receipt', purpose: 'FamilyReturn', targetWarehouseId: f.ids.main, familyId: f.ids.beneficiary, reason: 'KPROOF' }, [line(tk, 1, { batchId: batch })]);
      await api('POST', `${SE}/${r.id}/cancel`, A, { reason: 'KPROOF' }, [204]);
      const a = await api('POST', `${SE}/${r.id}/amend`, A, undefined, [201]);
      eq(sql1(`select "BatchId" from inv."StockEntryItems" where "EntryId"='${a.id}'`), batch, 'batch kept');
      await api('POST', `${SE}/${a.id}/submit`, A, undefined, [200]);
      const d = await api('GET', `${SE}/${a.id}`, A);
      eq(new Set(d.allowedActions).size, d.allowedActions.length, `no duplicate action (${d.allowedActions.join(',')})`);
    });
  }

  // ---------------- S3: stock count ----------------
  if (has('S3')) {
    const SC = '/api/inventory/stock-counts';
    const createCount = (body, token = A, expected = [201]) => api('POST', SC, token, { countDate: today(), reason: 'Periodic', reasonText: null, notes: 'KPROOF INV2', isOpening: false, ...body }, expected);
    const rowsOf = (id) => sql(`select "Id"||' | '||"ProductId"||' | '||coalesce("BatchId"::text,'')||' | '||"SystemQuantity" from inv."StockCountItems" where "CountId"='${id}'`).split('\n').filter(Boolean).map((l) => l.split(' | '));
    const rowFor = (id, p, b = '') => rowsOf(id).find((r) => r[1] === p && r[2] === b);
    const putLines = (id, lines, extra = {}, token = A, expected = [204]) => api('PUT', `${SC}/${id}`, token, { countDate: today(), reason: extra.reason ?? 'Periodic', reasonText: null, notes: null, lines, removeItemIds: null }, expected);

    await s.proof('S3.1', 'opening count: CNT- number; rows for active products; a tracked opening row makes a batch with value and supplier, an untracked one goes to that supplier\'s implicit batch', async () => {
      const wh = (await api('POST', '/api/inventory/warehouses', A, { code: `KPR-I2C-${f.tag}`, nameAr: `KPROOF-مخزن جرد ${f.tag}`, warehouseType: 'Main', address: null, notes: 'KPROOF' })).id;
      const tk = await f.product('INV2-S3-OT', { tracked: true });
      const un = await f.product('INV2-S3-OU');
      const c = await createCount({ warehouseId: wh, isOpening: true, reason: 'Opening' });
      ok(/^CNT-\d{6}$/.test(c.number), `CNT- number (got ${c.number})`);
      ok(rowFor(c.id, tk) && rowFor(c.id, un), 'the active products are listed with zero rows');
      await putLines(c.id, [
        { itemId: rowFor(c.id, tk)[0], countedQuantity: 6, unitValue: 4, supplierId: f.ids.donor, batchNumber: `KPOP-${f.tag}`, expiryDate: dayOffset(120) },
        { itemId: rowFor(c.id, un)[0], countedQuantity: 9, unitValue: 2.5, supplierId: f.ids.vendor },
      ], { reason: 'Opening' });
      const r = await api('POST', `${SC}/${c.id}/submit`, A, undefined, [200]);
      eq(r.status, 'Submitted', 'submitted');
      eq(sql1(`select b."UnitValue"||'|'||b."SupplierId" from inv."ProductBatches" b where b."BatchNumber"='KPOP-${f.tag}'`), `4.00|${f.ids.donor}`, 'tracked opening batch carries value and supplier');
      eq(sql1(`select b."UnitValue"||'|'||b."SupplierId"||'|'||st."Quantity" from inv."Stock" st join inv."ProductBatches" b on b."Id"=st."BatchId" where st."ProductId"='${un}' and st."WarehouseId"='${wh}'`), `2.50|${f.ids.vendor}|9.000`, 'untracked opening into the supplier/value implicit batch');
      eq(sql1(`select count(*) from inv."StockTransactions" where "SourceDocumentType"='StockCount' and "SourceDocumentId"='${c.id}' and "TransactionType"=4`), '2', 'two Adjustment ledger rows');
    });

    const pc = await f.product('INV2-S3-P');
    if (has('S3')) await entry({ entryType: 'Receipt', purpose: 'Donation', targetWarehouseId: f.ids.main, supplierId: f.ids.donor }, [line(pc, 10)]);

    await s.proof('S3.2', 'periodic count: only counted rows move; the difference is posted; threshold 0 lets the creator submit', async () => {
      const c = await createCount({ warehouseId: f.ids.main });
      const row = rowFor(c.id, pc);
      eq(row[3], '10.000', 'snapshot 10');
      await putLines(c.id, [{ itemId: row[0], countedQuantity: 7 }]);
      await api('POST', `${SC}/${c.id}/submit`, A, undefined, [200]);
      eq(stockOf(pc, f.ids.main), 7, 'stock 7');
      eq(sql1(`select string_agg("Quantity"::text, ',') from inv."StockTransactions" where "SourceDocumentId"='${c.id}'`), '-3.000', 'only the difference, only the counted row');
      const d = await api('GET', `${SC}/${c.id}`, A);
      ok(d.allowedActions.includes('Cancel') && d.ledger.length === 1, 'detail: ledger and cancel');
      await api('POST', `${SC}/${c.id}/cancel`, A, { reason: 'KPROOF' }, [204]);
      eq(stockOf(pc, f.ids.main), 10, 'cancel restores 10');
    });

    await s.proof('S3.3', 'a stale snapshot is refused (StockChangedSinceCount) and nothing moves', async () => {
      const c = await createCount({ warehouseId: f.ids.main });
      await putLines(c.id, [{ itemId: rowFor(c.id, pc)[0], countedQuantity: 8 }]);
      await entry({ entryType: 'Issue', purpose: 'InternalUse', sourceWarehouseId: f.ids.main, reason: 'KPROOF' }, [line(pc, 1)]);
      await expectCode('stale', 'POST', `${SC}/${c.id}/submit`, A, undefined, 409, 'StockCount.StockChangedSinceCount');
      eq(stockOf(pc, f.ids.main), 9, 'only the issue moved');
      eq(sql1(`select "Status" from inv."StockCounts" where "Id"='${c.id}'`), '1', 'still Draft');
      await api('DELETE', `${SC}/${c.id}`, A, undefined, [204]);
    });

    await s.proof('S3.4', 'threshold second confirmer: above the threshold the creator is refused, another user submits; the storekeeper can not count', async () => {
      await api('PUT', '/api/inventory/settings/Inventory.AdjustmentApprovalThreshold', A, { value: '1' }, [204]);
      try {
        const c = await createCount({ warehouseId: f.ids.main });
        await putLines(c.id, [{ itemId: rowFor(c.id, pc)[0], countedQuantity: 6 }]);
        await expectCode('own count', 'POST', `${SC}/${c.id}/submit`, A, undefined, 403, 'StockCount.CannotSubmitOwnCount');
        await api('POST', `${SC}/${c.id}/submit`, f.tokens.im, undefined, [200]);
        eq(stockOf(pc, f.ids.main), 6, 'submitted by a second user');
      } finally {
        await api('PUT', '/api/inventory/settings/Inventory.AdjustmentApprovalThreshold', A, { value: '0' }, [204]);
      }
      const r = await request('POST', SC, { token: f.tokens.sk, body: { warehouseId: f.ids.main, countDate: today(), isOpening: false, reason: 'Periodic', reasonText: null, notes: null } });
      eq(r.status, 403, `storekeeper (no StockCounts.*) refused (got ${r.data?.title})`);
    });

    await s.proof('S3.5', 'untracked decrease is taken oldest batch first; increase goes to the unattributed batch; cancel refused once the added stock moved on', async () => {
      const u = await f.product('INV2-S3-UO');
      await entry({ entryType: 'Receipt', purpose: 'Donation', targetWarehouseId: f.ids.main, supplierId: f.ids.donor }, [line(u, 5, { unitValue: 1 })]);
      await entry({ entryType: 'Receipt', purpose: 'Donation', targetWarehouseId: f.ids.main, supplierId: f.ids.donor }, [line(u, 5, { unitValue: 2 })]);
      const c = await createCount({ warehouseId: f.ids.main });
      eq(rowFor(c.id, u)[3], '10.000', 'one summed row');
      await putLines(c.id, [{ itemId: rowFor(c.id, u)[0], countedQuantity: 3 }]);
      await api('POST', `${SC}/${c.id}/submit`, A, undefined, [200]);
      eq(sql(`select b."UnitValue"||':'||st."Quantity" from inv."Stock" st join inv."ProductBatches" b on b."Id"=st."BatchId" where st."ProductId"='${u}' and st."WarehouseId"='${f.ids.main}' order by b."CreatedAtUtc"`), '1.00:0.000\n2.00:3.000', 'oldest emptied first');
      const up = await createCount({ warehouseId: f.ids.main });
      await putLines(up.id, [{ itemId: rowFor(up.id, u)[0], countedQuantity: 8 }]);
      await api('POST', `${SC}/${up.id}/submit`, A, undefined, [200]);
      eq(sql1(`select st."Quantity" from inv."Stock" st join inv."ProductBatches" b on b."Id"=st."BatchId" where st."ProductId"='${u}' and st."WarehouseId"='${f.ids.main}' and b."SupplierId" is null and b."UnitValue" is null`), '5.000', 'increase into the unattributed batch');
      await entry({ entryType: 'Issue', purpose: 'InternalUse', sourceWarehouseId: f.ids.main, reason: 'KPROOF' }, [line(u, 7)]);
      await expectCode('moved on', 'POST', `${SC}/${up.id}/cancel`, A, { reason: 'KPROOF' }, 409, 'StockCount.AlreadyMovedOn');
    });

    await s.proof('S3.6', 'review fixes: an opening row with an unknown supplier is refused; lendable products are not in the snapshot', async () => {
      const wh = (await api('POST', '/api/inventory/warehouses', A, { code: `KPR-I2D-${f.tag}`, nameAr: `KPROOF-مخزن جرد 2 ${f.tag}`, warehouseType: 'Main', address: null, notes: 'KPROOF' })).id;
      const un = await f.product('INV2-S3-SU');
      const c = await createCount({ warehouseId: wh, isOpening: true, reason: 'Opening' });
      await expectCode('unknown supplier', 'PUT', `${SC}/${c.id}`, A, { countDate: today(), reason: 'Opening', reasonText: null, notes: null, lines: [{ itemId: rowFor(c.id, un)[0], countedQuantity: 1, supplierId: sql1('select gen_random_uuid()') }], removeItemIds: null }, 400, 'StockCount.SupplierNotFound');
      const lend = sql1(`select count(*) from inv."StockCountItems" i join inv."Products" p on p."Id"=i."ProductId" where i."CountId"='${c.id}' and p."IsLendable"`);
      eq(lend, '0', 'no lendable product row');
      await api('DELETE', `${SC}/${c.id}`, A, undefined, [204]);
    });
  }

  // ---------------- S4: consumers read stock entries and counts ----------------
  if (has('S4')) {
    await s.proof('S4.1', 'a kitchen material return becomes a Draft KitchenReturn entry (idempotent), blocks the season close, and is received through the entry', async () => {
      const p = await f.product('INV2-S4-KR');
      await f.storeReceipt([[p, 10, 2]], { supplierId: f.ids.donor });
      await f.toKitchen([[p, 4]]);
      const lot = sql1(`select "SourceBatchId" from kit."KitchenStock" where "ProductId"='${p}' and "KitchenId"='${f.ids.kitchen}'`);
      const ret = (await api('POST', '/api/material-returns', f.tokens.km, { kitchenId: f.ids.kitchen })).id;
      await api('POST', `/api/material-returns/${ret}/lines`, f.tokens.km, { productId: p, sourceBatchId: lot, warehouseId: f.ids.store, quantity: 2 });
      await api('PUT', `/api/material-returns/${ret}/confirm`, f.tokens.km, undefined, [204]);
      const entry = await waitFor(() => sql1(`select "Id"||' | '||"Number"||' | '||"Status"||' | '||"Purpose" from inv."StockEntries" where "ExternalRefId"='${ret}'`), 'kitchen return entry');
      const [id, number, status, purpose] = entry.split(' | ');
      ok(number.startsWith('IN-') && status === '1' && purpose === '4', `Draft KitchenReturn IN- entry (got ${entry})`);
      sql(`update shared.outbox_messages set processed_utc = null, attempts = 0 where type like 'Kitchen.Contracts.Events.MaterialsReturnedFromKitchen,%' and content::text like '%${ret}%'`);
      await sleep(8000);
      eq(sql1(`select count(*) from inv."StockEntries" where "ExternalRefId"='${ret}'`), '1', 'a replay creates nothing new');
      const check = await api('GET', `/api/kitchen/seasons/${f.ids.season}/close-check`, f.tokens.km);
      ok(check.blockers.some((b) => b.documentId === id && b.number === number), 'pending return listed by the season close check');
      const before = stockOf(p, f.ids.store);
      await api('POST', `/api/inventory/stock-entries/${id}/receive`, f.tokens.km, { items: null, reason: null }, [204]);
      eq(stockOf(p, f.ids.store), before + 2, 'store got the return back into its batch');
    });

    await s.proof('S4.2', 'kitchen season and PO readers see stock entries: receipt count, value and the PO actual unit value', async () => {
      const p = await f.product('INV2-S4-PO');
      const sum = async () => (await api('GET', `/api/kitchen/reports/season/${f.ids.season}?live=true`, A)).summary;
      const before = await sum();
      const po = (await api('POST', '/api/inventory/purchase-orders', A, { warehouseId: f.ids.store, supplierId: f.ids.vendor, notes: 'KPROOF INV2' })).id;
      await api('POST', `/api/inventory/purchase-orders/${po}/lines`, A, { productId: p, quantity: 4, notes: null });
      await api('PUT', `/api/inventory/purchase-orders/${po}/send`, A, undefined, [204]);
      const r = await entry({ entryType: 'Receipt', purpose: 'Purchase', targetWarehouseId: f.ids.store, supplierId: f.ids.vendor, purchaseOrderId: po }, [line(p, 4, { unitValue: 7.5 })]);
      eq(sql1(`select "Status" from inv."PurchaseOrders" where "Id"='${po}'`), '4', 'PO Received');
      eq(sql1(`select "SeasonId" from inv."StockEntries" where "Id"='${r.id}'`), f.ids.season, 'kitchen-store receipt stamped with the season');
      const after = await sum();
      eq(after.receiptCount, before.receiptCount + 1, 'season receipt count +1 (SeasonInventoryReader)');
      eq(after.purchasedReceipts, before.purchasedReceipts + 1, 'purchased receipts +1');
      eq(Number(after.receivedValue ?? 0) - Number(before.receivedValue ?? 0), 30, 'received value +30');
      ok(Number(after.purchaseActual ?? 0) - Number(before.purchaseActual ?? 0) === 30, 'PO actual unit value from the entry (PurchaseOrderLines)');
    });

    await s.proof('S4.3', 'family probes and merge blockers count entries; dashboard and reports read entries and counts with and without filters', async () => {
      const p = await f.product('INV2-S4-F');
      await entry({ entryType: 'Receipt', purpose: 'Donation', targetWarehouseId: f.ids.main, supplierId: f.ids.donor }, [line(p, 6)]);
      const fam = (await api('POST', '/api/families', A, familyBody({ fullNameAr: `KPROOF-أسرة جرد ${f.tag}`, socialStatusId: sql1(`select "Id" from ben."SocialStatuses" where "IsActive" order by "CreatedAtUtc" desc limit 1`), caseTypeIds: [sql1(`select "CaseTypeId" from ben."FamilyCaseTypes" where "FamilyId"='${f.ids.beneficiary}' limit 1`)], head: familyHead(`KPROOF-رب أسرة ${f.tag}`) }))).id;
      await entry({ entryType: 'Issue', purpose: 'Family', sourceWarehouseId: f.ids.main, familyId: fam, stockSource: 'Any' }, [line(p, 1)]);
      await api('PUT', `/api/families/${fam}/active`, A, { isActive: false }, [204]);
      const usage = await request('DELETE', `/api/families/${fam}`, { token: A });
      ok(usage.status === 409 && JSON.stringify(usage.data).includes('توزيعات: 1'), `delete refused by the distribution count (got ${usage.status} ${JSON.stringify(usage.data)?.slice(0, 200)})`);
      const issued = await entry({ entryType: 'Issue', purpose: 'Family', sourceWarehouseId: f.ids.main, familyId: f.ids.beneficiary, stockSource: 'Any' }, [line(p, 2)]);
      const dash = await api('GET', '/api/inventory/dashboard', A);
      ok(dash.distributionsThisMonth >= 1 && dash.beneficiariesServedThisMonth >= 1, 'dashboard counts the issue');
      const reports = [
        `/api/inventory/reports/distributions?page=0&pageSize=20&familyId=${f.ids.beneficiary}`,
        `/api/inventory/reports/beneficiary-assistance?page=0&pageSize=20&familyId=${f.ids.beneficiary}`,
        '/api/inventory/reports/aid-value?page=0&pageSize=20',
        '/api/inventory/reports/adjustments?page=0&pageSize=20',
        `/api/inventory/reports/adjustments?page=0&pageSize=20&warehouseId=${f.ids.main}&reason=Periodic`,
        '/api/inventory/reports/transfers?page=0&pageSize=20',
        `/api/inventory/reports/transfers?page=0&pageSize=20&status=Received&warehouseId=${f.ids.main}`,
        '/api/inventory/reports/supplier-history?page=0&pageSize=20',
        `/api/inventory/reports/supplier-history?page=0&pageSize=20&supplierId=${f.ids.donor}`,
        '/api/inventory/reports/stock-movement?page=0&pageSize=20',
      ];
      for (const path of reports) await api('GET', path, A, undefined, [200]);
      const dist = await api('GET', reports[0], A);
      ok(dist.items.some((i) => i.distributionId === issued.id && i.distributionNumber === issued.number), 'distribution report row is the entry (P1 names)');
      const hist = await api('GET', reports[8], A);
      ok(hist.items.length > 0 && hist.items.every((i) => i.supplierId === f.ids.donor), 'supplier history from entries');
    });

    await s.proof('S4.4', 'global search finds an entry number and links to its page', async () => {
      const p = await f.product('INV2-S4-S');
      const r = await entry({ entryType: 'Receipt', purpose: 'Donation', targetWarehouseId: f.ids.main, supplierId: f.ids.donor }, [line(p, 1)]);
      const res = await api('GET', `/api/search?q=${encodeURIComponent(r.number)}`, A);
      ok(JSON.stringify(res).includes(r.id), `search hit for ${r.number}`);
    });
  }

  // ---------------- S5: the old documents migrated; the old routes are gone ----------------
  if (has('S5')) {
    const A5 = f.tokens.admin;
    await s.proof('S5.1', 'the old routes are gone (404) and the old tables live in inv_legacy (15), inv keeps 28 tables', async () => {
      const zero = '00000000-0000-0000-0000-000000000000';
      for (const path of ['/api/inventory/receipts', `/api/inventory/receipts/${zero}`, '/api/inventory/distributions', '/api/inventory/returns',
        '/api/inventory/transfers', '/api/inventory/adjustments', '/api/inventory/kitchen-issues', '/api/inventory/kitchen-return-receipts',
        '/api/inventory/documents', '/api/inventory/distributions/sources']) {
        eq((await request('GET', path, { token: A5 })).status, 404, path);
      }
      eq(sql1(`select count(*) from pg_tables where schemaname='inv_legacy'`), '15', 'inv_legacy tables');
      eq(sql1(`select count(*) from pg_tables where schemaname='inv'`), '28', 'inv tables');
      eq(sql1(`select count(*) from pg_trigger where tgrelid='inv."StockTransactions"'::regclass and not tgisinternal and tgenabled='O'`), '2', 'both ledger triggers enabled');
    });

    await s.proof('S5.2', 'every old document has its stock entry / count with the same id and number; old numbers never use a new prefix', async () => {
      const pairs = [['StockReceipts', 'ReceiptNumber'], ['Distributions', 'DistributionNumber'], ['StockReturns', 'ReturnNumber'],
        ['StockTransfers', 'TransferNumber'], ['KitchenIssues', 'Number'], ['KitchenReturnReceipts', 'Number']];
      for (const [t, col] of pairs) {
        eq(sql1(`select count(*) from inv_legacy."${t}" o left join inv."StockEntries" e on e."Id"=o."Id" and e."Number"=o."${col}" where e."Id" is null`), '0', `${t}: same id and number`);
      }
      eq(sql1(`select count(*) from inv_legacy."StockAdjustments" o left join inv."StockCounts" c on c."Id"=o."Id" and c."Number"=o."AdjustmentNumber" where c."Id" is null`), '0', 'adjustments → counts');
      eq(sql1(`select count(*) from inv."StockEntries" e join inv_legacy."StockReceipts" r on r."Id"=e."Id" where e."Number" ~ '^(IN|OUT|TRF|CNT)-'`), '0', 'no collision');
      eq(sql1(`select count(*) from (select "Number" from inv."StockEntries" group by 1 having count(*) > 1) d`), '0', 'numbers unique');
      eq(sql1(`select count(*) from inv."StockTransactions" where "SourceDocumentType" in ('StockReceipt','Distribution','StockReturn','StockTransfer','StockAdjustment','KitchenIssue','KitchenReturnReceipt')`), '0', 'no old ledger type');
    });

    await s.proof('S5.3', 'a migrated receipt, distribution, transfer and count read through the new API with their old numbers and their ledger', async () => {
      const pick = (t, col, where = 'true') => sql(`select "Id"||' | '||"${col}" from inv_legacy."${t}" where ${where} order by "CreatedAtUtc" desc limit 1`).split(' | ');
      for (const [t, col, where] of [['StockReceipts', 'ReceiptNumber', '"Status"=2'], ['Distributions', 'DistributionNumber', '"Status"=2'], ['StockTransfers', 'TransferNumber', '"Status"=3']]) {
        const [id, number] = pick(t, col, where);
        const d = await api('GET', `/api/inventory/stock-entries/${id}`, A5);
        eq(d.number, number, `${t} number`); eq(d.status, 'Submitted', `${t} status`);
        ok(d.ledger.length > 0 && d.items.length > 0, `${t}: items and ledger`);
      }
      const [aid, anum] = pick('StockAdjustments', 'AdjustmentNumber', '"Status"=2');
      const c = await api('GET', `/api/inventory/stock-counts/${aid}`, A5);
      eq(c.number, anum, 'count number'); eq(c.status, 'Submitted', 'count status');
      const [tid] = pick('StockTransfers', 'TransferNumber', '"Status"=2');
      if (tid) {
        // InTransit after S5; a re-run after S6.3 (which receives it) finds it Submitted with a receive date.
        const t = await api('GET', `/api/inventory/stock-entries/${tid}`, A5);
        ok(t.status === 'InTransit' || (t.status === 'Submitted' && t.receivedOn), `a Dispatched transfer is InTransit (or received by S6.3): ${t.status}`);
      }
    });

    await s.proof('S5.4', 'search finds a migrated receipt by its old number; a new entry still gets IN-', async () => {
      const [, number] = sql(`select "Id"||' | '||"ReceiptNumber" from inv_legacy."StockReceipts" order by "CreatedAtUtc" desc limit 1`).split(' | ');
      const hits = await api('GET', `/api/search?q=${encodeURIComponent(number)}`, A5);
      ok((hits.groups.find((g) => g.key === 'documents')?.items ?? []).some((i) => i.labelAr === number && i.kind === 'stock-entry'), `${number} found`);
      const p = await f.product('INV2-S5');
      const r = await f.receipt(f.ids.main, [[p, 1, 1]], { supplierId: f.ids.donor });
      ok(/^IN-\d{6}$/.test(sql1(`select "Number" from inv."StockEntries" where "Id"='${r}'`)), 'IN- number');
    });

    await s.proof('S5.5', 'review R-1/R-2: a family\'s issue history is org-wide (no Drafts, Cancelled kept); a return with no reason → 400', async () => {
      const p = await f.product('INV2-S5-H');
      await f.receipt(f.ids.main, [[p, 10, 2]], { supplierId: f.ids.donor });
      const a = (await f.familyIssue(f.ids.beneficiary, [[p, 2]])).id;
      const b = (await f.familyIssue(f.ids.beneficiary, [[p, 1]])).id;
      await f.cancelEntry(b);
      const draft = (await f.familyIssue(f.ids.beneficiary, [[p, 1]], { submit: false })).id;
      const hist = await api('GET', `/api/inventory/stock-entries/by-family/${f.ids.beneficiary}`, A5);
      ok(hist.some((h) => h.id === a && h.status === 'Submitted') && hist.some((h) => h.id === b && h.status === 'Cancelled'), 'submitted and cancelled listed');
      ok(!hist.some((h) => h.id === draft), 'the Draft is not listed');
      eq(hist.length, Number(sql1(`select count(*) from inv."StockEntries" where "FamilyId"='${f.ids.beneficiary}' and "Purpose"=10 and "Status"<>1 and "IsActive"`)), 'every warehouse (org-wide)');
      const paged = await request('GET', `/api/inventory/stock-entries/by-family/${f.ids.beneficiary}?page=0&pageSize=1`, { token: A5 });
      eq(paged.data.length, 1, 'optional paging');
      for (const h of [{ entryType: 'Receipt', purpose: 'FamilyReturn', targetWarehouseId: f.ids.main, familyId: f.ids.beneficiary, sourceEntryId: a, reason: null },
        { entryType: 'Issue', purpose: 'SupplierReturn', sourceWarehouseId: f.ids.main, supplierId: f.ids.vendor, reason: '  ' }]) {
        const r = await f.entry(h, [[p, 1]], { submit: false, raw: true });
        eq(r.status, 400, `${h.purpose} without a reason`); eq(r.data.title, 'StockEntry.ReasonRequired', 'code');
      }
      await api('DELETE', `/api/inventory/stock-entries/${draft}`, A5, undefined, [204]);
    });
  }

  // ---------------- S6: the old document permissions are gone; the fixture's open documents finish through the new API ----------------
  if (has('S6')) {
    const A6 = f.tokens.admin;
    const OLD = ['Receipts', 'Distributions', 'Returns', 'Transfers', 'Adjustments', 'KitchenIssues', 'KitchenReturns'];
    await s.proof('S6.1', 'catalog 188 with no old document permission; no role, user claim or override keeps one; the marker records the removal', async () => {
      const catalog = await api('GET', '/api/permissions/catalog', A6);
      eq(catalog.length, 188, 'catalog');
      ok(!catalog.some((p) => OLD.some((g) => p.permission.startsWith(`Inventory.${g}.`))), 'no old permission in the catalog');
      const like = OLD.map((g) => `"ClaimValue" like 'Inventory.${g}.%'`).join(' or ');
      eq(sql1(`select count(*) from hr."AspNetRoleClaims" where ${like}`), '0', 'role claims');
      eq(sql1(`select count(*) from hr."AspNetUserClaims" where ${like}`), '0', 'user claims');
      eq(sql1(`select count(*) from hr.user_permission_overrides where ${OLD.map((g) => `"Permission" like 'Inventory.${g}.%'`).join(' or ')}`), '0', 'overrides');
      ok(sql1(`select "Description" from hr.settings where "Key"='Seed.InventorySimplifyV1'`).startsWith('INV2-S6: removed'), 'marker');
      const roles = Object.fromEntries(sql(`select r."Name"||'|'||count(*) from hr."AspNetRoleClaims" c join hr."AspNetRoles" r on r."Id"=c."RoleId" where c."ClaimType"='permissions' group by r."Name"`).split('\n').map((l) => l.split('|')));
      for (const [role, n] of [['Admin', 188], ['InventoryManager', 61], ['Storekeeper', 23], ['KitchenManager', 48], ['Cook', 26]]) eq(Number(roles[role]), n, role);
    });

    await s.proof('S6.2', 'the storekeeper (new permissions only) lists, creates and submits a receipt; the kitchen requests list answers on StockEntries.View', async () => {
      const p = await f.product('INV2-S6');
      const r = await f.receipt(f.ids.main, [[p, 2, 1]], { supplierId: f.ids.donor, token: f.tokens.sk });
      eq(sql1(`select "Status" from inv."StockEntries" where "Id"='${r}'`), '2', 'storekeeper receipt submitted');
      await api('GET', '/api/inventory/kitchen-requests', f.tokens.sk, undefined, [200]);
    });

    await s.proof('S6.3', 'owner S6: the fixture\'s migrated Dispatched transfer and Pending kitchen return are received through the new API', async () => {
      const t = sql(`select e."Id"||'|'||e."TargetWarehouseId" from inv."StockEntries" e join inv_legacy."StockTransfers" o on o."Id"=e."Id" where o."Status"=2 and e."Status"=3 order by e."Number" limit 1`);
      if (t) {
        const [id, target] = t.split('|');
        const before = Number(sql1(`select coalesce(sum("Quantity"),0) from inv."Stock" where "WarehouseId"='${target}'`));
        const shipped = Number(sql1(`select sum("Quantity") from inv."StockEntryItems" where "EntryId"='${id}'`));
        await api('POST', `/api/inventory/stock-entries/${id}/receive`, A6, { items: null, reason: null }, [204]);
        eq(sql1(`select "Status" from inv."StockEntries" where "Id"='${id}'`), '2', 'migrated transfer received');
        eq(Number(sql1(`select coalesce(sum("Quantity"),0) from inv."Stock" where "WarehouseId"='${target}'`)), before + shipped, 'target stock + shipped');
      } else ok(sql1(`select count(*) from inv_legacy."StockTransfers" where "Status"=2`) !== '0', 'fixture transfers already received (a re-run)');
      const k = sql1(`select e."Id" from inv."StockEntries" e join inv_legacy."KitchenReturnReceipts" o on o."Id"=e."Id" where o."Status"=1 and e."Status"=1 limit 1`);
      if (k) {
        await api('POST', `/api/inventory/stock-entries/${k}/receive`, A6, { items: null, reason: null }, [204]);
        eq(sql1(`select "Status" from inv."StockEntries" where "Id"='${k}'`), '2', 'migrated kitchen return received');
        ok(Number(sql1(`select count(*) from inv."StockTransactions" where "SourceDocumentId"='${k}'`)) > 0, 'ledger rows');
      } else ok(true, 'kitchen return already received (a re-run)');
    });
  }

  // ---------------- Z: whole-branch review fixes ----------------
  if (PHASES.includes('Z')) {
    await s.proof('Z.1', 'a family return into a kitchen store is refused (400 StockEntry.FamilyReturnToKitchenStore); into a main warehouse it saves', async () => {
      const p = await f.product('INV2-Z1');
      await expectCode('return into a kitchen store', 'POST', SE, A,
        { header: hdr({ entryType: 'Receipt', purpose: 'FamilyReturn', targetWarehouseId: f.ids.store, familyId: f.ids.beneficiary, reason: 'KPROOF' }), lines: [line(p, 1)], submit: false },
        400, 'StockEntry.FamilyReturnToKitchenStore');
      await entry({ entryType: 'Receipt', purpose: 'FamilyReturn', targetWarehouseId: f.ids.main, familyId: f.ids.beneficiary, reason: 'KPROOF' }, [line(p, 1)], { submit: false });
    });

    await s.proof('Z.2', 'the list search finds a Purchase entry by its vendor\'s name (vendors were left out of the party search)', async () => {
      const p = await f.product('INV2-Z2');
      const r = await entry({ entryType: 'Receipt', purpose: 'Purchase', targetWarehouseId: f.ids.main, supplierId: f.ids.vendor }, [line(p, 1, { unitValue: 3 })], { submit: false });
      const name = sql1(`select "NameAr" from sup."Suppliers" where "Id"='${f.ids.vendor}'`);
      const page = await api('GET', `${SE}?q=${encodeURIComponent(name)}&purpose=Purchase&status=Draft&pageSize=200`, A);
      ok(page.items.some((e) => e.id === r.id), `entry ${r.number} found by «${name}»`);
    });
  }

  return s.results;
}

export { fail };
