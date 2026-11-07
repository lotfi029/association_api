// INV2 (inventory simplification): the run's proofs, grown phase by phase (docs/INV2-RUN-STATE.md, PROGRESS ## INV2-*).
//   S1.1  the five new tables, the CHECK constraints and the four sequences exist; the trigger is enabled
//   S1.2  three CHECK violations are rejected (an Issue without a source, a Transfer to itself, a Loss without a reason)
//   S1.4  review fixes: a Supplier source needs its supplier, a PO cannot link a Transfer, a kitchen return needs its
//         external reference, a regular count cannot carry the Opening reason (each rejected by its CHECK)
//   S1.3  the OLD model still works before S5: one document of every old kind is created and confirmed through its old
//         route (receipt, distribution, return, transfer dispatch+receive, adjustment, kitchen issue)
// Runs on any proof database; every write is KPROOF data in the run's own fixture.
import { api, eq, fail, ok, sql, sql1, suite, today } from './lib.mjs';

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

  return s.results;
}

export { fail };
