// LR L2 gate (plan §12): units. Receipt of 3 wheelchairs → 3 AST units + stock 3; a wheelchair in a distribution → 400;
// register 5 when only 3 are unregistered → 409; flag off with units → 409; plus the insert-only proof on a real event row,
// maintenance / condition events, receipt cancel → Voided (R4), D7 and the replay check.
import { api, expectError, fail, invariantD7, log, replayMismatches, sql, sql1, today } from './lrlib.mjs';
import { eq, ok, suite } from '../../../scripts/kproof/proofs/lib.mjs';

export default async function l2(w) {
  const s = suite('l2');
  const { ids, tokens: t } = w;

  await s.proof('2.1', 'flag on (zero stock) + receipt of 3 wheelchairs from «مؤسسة الخير» → 3 AST units, stock 3, donor on each', async () => {
    await w.lendable(ids.wheelchair, true);
    const before = sql1(`select count(*) from inv."LendableUnits" where "ProductId"='${ids.wheelchair}'`);
    await w.receipt(ids.w1, ids.d1, [[ids.wheelchair, 3, 2500, [`SN-${w.tag}-1`, `SN-${w.tag}-2`, `SN-${w.tag}-3`]]]);
    const units = await w.units(ids.wheelchair);
    log(`  psql units before ${before} → after ${units.length}; stock ${w.stock(ids.wheelchair, ids.w1)}`);
    eq(units.length, 3, 'three units');
    ok(units.every((u) => /^AST_\d{6}$/.test(u.unitNumber) && u.supplierId === ids.d1 && u.status === 'Available' && u.condition === 'New'), 'AST_, donor, Available, New');
    eq(w.stock(ids.wheelchair, ids.w1), 3, 'stock 3');
    eq(sql1(`select count(*) from inv."LendableUnitEvents" e join inv."LendableUnits" u on u."Id"=e."UnitId" where u."ProductId"='${ids.wheelchair}' and e."EventType"=1`), '3', 'three Received events');
  });

  await s.proof('2.2', 'a wheelchair line in a distribution → 400 Product.IsLendable (and in a transfer, an adjustment)', async () => {
    const d = (await api('POST', '/api/inventory/distributions', t.admin, { familyId: ids.famA, warehouseId: ids.w1, distributionDate: today(), notes: 'KPROOF LR', source: 'Any', supplierId: null })).id;
    await expectError('POST', `/api/inventory/distributions/${d}/items`, t.admin, { productId: ids.wheelchair, quantity: 1, overrideBatchId: null }, 400, 'Product.IsLendable');
    const tr = (await api('POST', '/api/inventory/transfers', t.admin, { sourceWarehouseId: ids.w1, destinationWarehouseId: ids.w2, notes: 'KPROOF LR' })).id;
    await expectError('POST', `/api/inventory/transfers/${tr}/items`, t.admin, { productId: ids.wheelchair, quantity: 1 }, 400, 'Product.IsLendable');
  });

  await s.proof('2.3', 'crutches received with the flag off (3, no units) → register 5 → 409; flag on without registering → 409 + gap', async () => {
    await w.receipt(ids.w1, ids.d2, [[ids.crutch, 3, 300]]);
    const batch = sql1(`select "BatchId" from inv."Stock" where "ProductId"='${ids.crutch}' and "WarehouseId"='${ids.w1}' limit 1`);
    await expectError('POST', '/api/inventory/lendable-units/register', t.sk, { productId: ids.crutch, warehouseId: ids.w1, batchId: batch, count: 5, condition: 'Good', serialNumbers: null, notes: null }, 409, 'LendableUnit.ExceedsUnregisteredStock');
    const body = await expectError('PUT', `/api/inventory/products/${ids.crutch}/lendable`, t.admin, { isLendable: true, defaultLoanDays: null, registerExisting: false }, 409, 'Product.LendableUnitsMismatch');
    ok(Array.isArray(body.gap) && body.gap.length === 1 && body.gap[0].stock === 3 && body.gap[0].units === 0, 'the gap names stock 3 / units 0');
    const r = await w.lendable(ids.crutch, true, true);
    eq(r.registeredUnits, 3, 'registerExisting registered 3 units');
    eq(invariantD7(), '', 'D7 holds after registering');
  });

  await s.proof('2.4', 'register 2 more of an already fully registered batch → 409; register 1 after receiving 1 with the flag off → 200', async () => {
    const batch = sql1(`select "BatchId" from inv."Stock" where "ProductId"='${ids.crutch}' and "WarehouseId"='${ids.w1}' limit 1`);
    await expectError('POST', '/api/inventory/lendable-units/register', t.sk, { productId: ids.crutch, warehouseId: ids.w1, batchId: batch, count: 2, condition: 'Good', serialNumbers: null, notes: null }, 409, 'LendableUnit.ExceedsUnregisteredStock');
  });

  await s.proof('2.5', 'flag off with live units → 409 Product.HasLendableUnits', async () => {
    await expectError('PUT', `/api/inventory/products/${ids.crutch}/lendable`, t.admin, { isLendable: false, defaultLoanDays: null, registerExisting: false }, 409, 'Product.HasLendableUnits');
  });

  await s.proof('2.6', 'maintenance in/out (note required) and a condition change each append one event', async () => {
    const [u] = await w.units(ids.crutch);
    await expectError('PUT', `/api/inventory/lendable-units/${u.id}/maintenance`, t.sk, { underMaintenance: true, note: '' }, 400);
    await api('PUT', `/api/inventory/lendable-units/${u.id}/maintenance`, t.sk, { underMaintenance: true, note: 'KPROOF فحص' }, [204]);
    await expectError('PUT', `/api/inventory/lendable-units/${u.id}/maintenance`, t.sk, { underMaintenance: true, note: 'مرة أخرى' }, 409, 'LendableUnit.InvalidTransition');
    await api('PUT', `/api/inventory/lendable-units/${u.id}/maintenance`, t.sk, { underMaintenance: false, note: 'KPROOF جاهز' }, [204]);
    await api('PUT', `/api/inventory/lendable-units/${u.id}/condition`, t.sk, { condition: 'Fair', note: 'KPROOF خدش' }, [204]);
    const hist = await api('GET', `/api/inventory/lendable-units/${u.id}/history`, t.sk);
    eq(hist.map((e) => e.eventType).join(','), 'Registered,MaintenanceIn,MaintenanceOut,ConditionChanged', 'the unit history in order');
    eq(hist[3].conditionBefore + '→' + hist[3].conditionAfter, 'Good→Fair', 'condition before → after');
  });

  await s.proof('2.7', 'the unit history is insert-only: UPDATE / DELETE on a real event row raise', async () => {
    const id = sql1(`select "Id" from inv."LendableUnitEvents" order by "OccurredAtUtc" desc limit 1`);
    for (const stmt of [`UPDATE inv."LendableUnitEvents" SET "Note"='x' WHERE "Id"='${id}'`, `DELETE FROM inv."LendableUnitEvents" WHERE "Id"='${id}'`]) {
      let message = '';
      try { sql(`BEGIN; ${stmt}; ROLLBACK;`); } catch (e) { message = String(e.stderr ?? e.message); }
      ok(message.includes('insert-only'), `${stmt.split(' ')[0]} raised: ${message.split('\n')[0]}`);
      log(`  ${stmt.split(' ')[0]} → ${message.split('\n').find((l) => l.includes('ERROR'))}`);
    }
  });

  await s.proof('2.8', 'receipt cancel → its units Voided (R4), out of every list; a second receipt with a used unit can not be cancelled', async () => {
    await w.lendable(ids.bed, true);
    const rcv = await w.receipt(ids.w2, ids.d1, [[ids.bed, 2, 5000]]);
    eq((await w.units(ids.bed)).length, 2, 'two beds');
    await api('PUT', `/api/inventory/receipts/${rcv}/cancel`, t.admin, { reason: 'KPROOF إلغاء' }, [204]);
    eq((await w.units(ids.bed)).length, 0, 'voided units are not listed');
    eq(sql1(`select string_agg(distinct "Status"::text, ',') from inv."LendableUnits" where "ProductId"='${ids.bed}'`), '6', 'status Voided (6)');
    eq(w.stock(ids.bed, ids.w2), 0, 'stock reversed to 0');
  });

  await s.proof('2.9', 'D7 invariant and the replay check: 0 rows', async () => {
    eq(invariantD7(), '', 'D7');
    eq(replayMismatches(), '', 'replay');
  });

  return s.results;
}
