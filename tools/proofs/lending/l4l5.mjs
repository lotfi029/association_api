// LR L4 + L5 gates (plan §12). L4: lend 2, return 1 → PartiallyReturned, actual_end_date null; return the 2nd → Returned with
// actual_end_date = its date; the 2nd as Lost → Returned + RTR Pending + unit PendingRetirement, stock unchanged; same line
// twice → 409. L5: requester approves → 409; reject → unit back; approve a quantity line after the stock fell → 409;
// approve → stock −, unit Retired, can't be lent.
import { api, expectError, invariantD7, log, replayMismatches, sql1, today, dayOffset } from './lrlib.mjs';
import { eq, ok, suite } from '../../../scripts/kproof/proofs/lib.mjs';
import { uploadPledge, download } from './upload.mjs';

export default async function l4l5(w) {
  const s = suite('l4l5');
  const { ids, tokens: t } = w;
  const crutches = async (n) => (await w.units(ids.crutch)).filter((u) => u.status === 'Available').slice(0, n);
  const lend = async (units, familyId = ids.famA) => {
    const d = await w.draft({ familyId, unitIds: units.map((u) => u.id) });
    await uploadPledge(t.sk, d.id);
    await api('PUT', `/api/inventory/lendings/${d.id}/handover`, t.sk, {}, [204]);
    return { ...d, items: (await api('GET', `/api/inventory/lendings/${d.id}`, t.sk)).items };
  };
  const ret = (lendingId, lines, warehouseId = ids.w1, returnedOn = today(), expected = [201]) =>
    api('POST', `/api/inventory/lendings/${lendingId}/returns`, t.sk, { returnedOn, returnedByName: 'KPROOF معيد', warehouseId, notes: null, lines }, expected);

  await s.proof('4.1', 'lend 2 crutches, return 1 → PartiallyReturned, actual_end_date null, stock +1; return the 2nd to w2 → Returned, actual_end_date', async () => {
    // a crutch was lent in 3.4 / 3.6; receive 2 more so 2 are free
    await w.receipt(ids.w1, ids.d2, [[ids.crutch, 2, 300]]);
    const two = await crutches(2);
    eq(two.length, 2, 'two available crutches');
    const l = await lend(two);
    const s0 = w.stock(ids.crutch, ids.w1);
    const r1 = await ret(l.id, [{ lendingItemId: l.items[0].id, conditionIn: 'Good', outcome: 'ToStock', note: null }]);
    eq(r1.lendingStatus, 'PartiallyReturned', 'PartiallyReturned');
    eq(sql1(`select coalesce("ActualEndDate"::text,'null') from inv."Lendings" where "Id"='${l.id}'`), 'null', 'actual_end_date null');
    eq(w.stock(ids.crutch, ids.w1), s0 + 1, 'stock +1');
    await expectError('POST', `/api/inventory/lendings/${l.id}/returns`, t.sk, { returnedOn: today(), returnedByName: 'x', warehouseId: ids.w1, lines: [{ lendingItemId: l.items[0].id, conditionIn: 'Good', outcome: 'ToStock' }] }, 409, 'LendingReturn.LineNotOpen');
    await expectError('POST', `/api/inventory/lendings/${l.id}/returns`, t.sk, { returnedOn: today(), returnedByName: 'x', warehouseId: ids.w1, lines: [{ lendingItemId: l.items[1].id, conditionIn: 'Good', outcome: 'ToStock' }, { lendingItemId: l.items[1].id, conditionIn: 'Good', outcome: 'ToStock' }] }, 409, 'LendingReturn.DuplicateLine');
    await expectError('POST', `/api/inventory/lendings/${l.id}/returns`, t.sk, { returnedOn: dayOffset(1), returnedByName: 'x', warehouseId: ids.w1, lines: [{ lendingItemId: l.items[1].id, conditionIn: 'Good', outcome: 'ToStock' }] }, 400, 'LendingReturn.InvalidDate');
    const r2 = await ret(l.id, [{ lendingItemId: l.items[1].id, conditionIn: 'Fair', outcome: 'ToStock', note: null }], ids.w2);
    eq(r2.lendingStatus, 'Returned', 'Returned');
    eq(sql1(`select "ActualEndDate"::text from inv."Lendings" where "Id"='${l.id}'`), today(), 'actual_end_date = the return date');
    eq(w.stock(ids.crutch, ids.w2), 1, 'the 2nd crutch is in w2');
    const pdf = await download(t.sk, `/api/inventory/lending-returns/${r2.id}/receipt.pdf`);
    eq(`${pdf.status}/${pdf.body.subarray(0, 4)}`, '200/%PDF', 'return receipt PDF');
  });

  await s.proof('4.2', 'return the 2nd as Lost → Returned + RTR Pending + unit PendingRetirement (no warehouse), stock unchanged', async () => {
    await w.receipt(ids.w1, ids.d2, [[ids.crutch, 2, 300]]);
    const l = await lend(await crutches(2), ids.famB);
    await ret(l.id, [{ lendingItemId: l.items[0].id, conditionIn: 'Good', outcome: 'ToStock', note: null }]);
    const s0 = w.stock(ids.crutch, ids.w1);
    const r = await ret(l.id, [{ lendingItemId: l.items[1].id, conditionIn: 'Damaged', outcome: 'Lost', note: 'KPROOF فُقد' }]);
    eq(r.lendingStatus, 'Returned', 'Returned');
    ok(/^RTR_\d{6}$/.test(r.retirementNumber ?? ''), `auto RTR ${r.retirementNumber}`);
    const rtr = await api('GET', `/api/inventory/retirement-requests/${r.retirementRequestId}`, t.sk);
    eq(`${rtr.request.status}/${rtr.request.reason}`, 'Pending/Lost', 'Pending, reason Lost');
    const unit = await api('GET', `/api/inventory/lendable-units/${l.items[1].unitId}`, t.sk);
    eq(`${unit.unit.status}/${unit.unit.warehouseId}`, 'PendingRetirement/null', 'PendingRetirement, no warehouse');
    eq(w.stock(ids.crutch, ids.w1), s0, 'stock unchanged');
    w.lostRtr = r.retirementRequestId;
    w.lostUnit = l.items[1].unitId;
  });

  await s.proof('5.1', 'the requester approves the lost RTR → 409 Retirement.SelfApproval; InventoryManager approves → Retired, LentUnitRetired', async () => {
    await expectError('PUT', `/api/inventory/retirement-requests/${w.lostRtr}/approve`, t.sk, {}, 403);
    // the Storekeeper requested it (via the return); the manager approves
    await api('PUT', `/api/inventory/retirement-requests/${w.lostRtr}/approve`, t.im, { note: 'KPROOF', disposalMethod: 'Scrap' }, [204]);
    const unit = sql1(`select "Status" from inv."LendableUnits" where "Id"='${w.lostUnit}'`);
    eq(unit, '5', 'unit Retired');
    eq(sql1(`select count(*) from shared.outbox_messages where type like 'Inventory.Contracts.Events.LentUnitRetired%' and content::text like '%${w.lostUnit}%'`), '1', 'LentUnitRetired on the outbox');
    // a manager who requested cannot approve their own
    const [u] = (await w.units(ids.crutch)).filter((x) => x.status === 'Available');
    const own = (await api('POST', '/api/inventory/retirement-requests', t.im, { warehouseId: ids.w1, reason: 'Obsolete', details: null, disposalMethod: null, unitIds: [u.id], lines: [] }, [201])).id;
    await expectError('PUT', `/api/inventory/retirement-requests/${own}/approve`, t.im, {}, 409, 'Retirement.SelfApproval');
    w.ownRtr = own;
    w.ownUnit = u.id;
  });

  await s.proof('5.2', 'reject → the unit goes back to its previous status (Available) and stock is untouched', async () => {
    const admin = t.admin;
    await expectError('PUT', `/api/inventory/retirement-requests/${w.ownRtr}/reject`, admin, { note: '' }, 400);
    const s0 = w.stock(ids.crutch, ids.w1);
    await api('PUT', `/api/inventory/retirement-requests/${w.ownRtr}/reject`, admin, { note: 'KPROOF ما زال صالحًا' }, [204]);
    eq(sql1(`select "Status" from inv."LendableUnits" where "Id"='${w.ownUnit}'`), '1', 'back to Available');
    eq(w.stock(ids.crutch, ids.w1), s0, 'stock untouched');
  });

  await s.proof('5.3', 'a quantity line: approve after the stock was distributed below it → 409; a fresh request approves → stock −', async () => {
    await w.receipt(ids.w1, ids.d1, [[ids.blanket, 10, 50]]);
    const batch = sql1(`select "BatchId" from inv."Stock" where "ProductId"='${ids.blanket}' and "WarehouseId"='${ids.w1}' limit 1`);
    const req = (await api('POST', '/api/inventory/retirement-requests', t.sk, { warehouseId: ids.w1, reason: 'Expired', details: null, disposalMethod: 'Scrap', unitIds: [], lines: [{ productId: ids.blanket, batchId: batch, quantity: 8 }] }, [201])).id;
    const d = (await api('POST', '/api/inventory/distributions', t.admin, { familyId: ids.famA, warehouseId: ids.w1, distributionDate: today(), notes: 'KPROOF LR', source: 'Any', supplierId: null })).id;
    await api('POST', `/api/inventory/distributions/${d}/items`, t.admin, { productId: ids.blanket, quantity: 5, overrideBatchId: null });
    await api('PUT', `/api/inventory/distributions/${d}/confirm`, t.admin, undefined, [204]);
    await expectError('PUT', `/api/inventory/retirement-requests/${req}/approve`, t.im, {}, 409, 'Retirement.InsufficientStock');
    const req2 = (await api('POST', '/api/inventory/retirement-requests', t.sk, { warehouseId: ids.w1, reason: 'Expired', details: null, disposalMethod: 'Scrap', unitIds: [], lines: [{ productId: ids.blanket, batchId: batch, quantity: 5 }] }, [201])).id;
    await api('PUT', `/api/inventory/retirement-requests/${req2}/approve`, t.im, {}, [204]);
    eq(w.stock(ids.blanket, ids.w1), 0, 'stock 10 − 5 distributed − 5 retired = 0');
    eq(sql1(`select count(*) from inv."StockTransactions" where "SourceDocumentId"='${req2}' and "TransactionType"=11`), '1', 'one Retirement ledger row');
  });

  await s.proof('5.4', 'approve a unit request → stock −1, unit Retired, cannot be lent (409)', async () => {
    const [u] = (await w.units(ids.crutch)).filter((x) => x.status === 'Available');
    const s0 = w.stock(ids.crutch, ids.w1);
    const req = (await api('POST', '/api/inventory/retirement-requests', t.sk, { warehouseId: ids.w1, reason: 'Damaged', details: null, disposalMethod: 'Scrap', unitIds: [u.id], lines: [] }, [201])).id;
    await api('PUT', `/api/inventory/retirement-requests/${req}/approve`, t.im, {}, [204]);
    eq(w.stock(ids.crutch, ids.w1), s0 - 1, 'stock −1');
    const d = await w.draft({ familyId: ids.famA });
    await expectError('POST', `/api/inventory/lendings/${d.id}/items`, t.sk, { unitId: u.id, notes: null }, 409, 'Lending.UnitNotAvailable');
  });

  await s.proof('5.5', 'D7 invariant + history replay: 0 rows', async () => {
    eq(invariantD7(), '', 'D7');
    eq(replayMismatches(), '', 'replay');
    log(`  units ${sql1('select count(*) from inv."LendableUnits"')}, events ${sql1('select count(*) from inv."LendableUnitEvents"')}`);
  });
  return s.results;
}
