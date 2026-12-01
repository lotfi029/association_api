// KV2-KZ proofs - the review fixes: a master delete that cascades into a kitchen the caller doesn't manage is 403 (execute and
// preview); a closed season elsewhere can't hide; the deletion log hides master entries from a kitchen-scoped reader and the
// snapshot from a reader without Kitchen.Costing.View; money on the line card, runs, meal batches and the store is null for the
// Cook; a kitchen return can't target another kitchen's store.
import { suite, userToken } from '../proofs/lib.mjs';
import { roleOnlyUser } from '../inv3/inv3lib.mjs';
import { acceptanceMeals, addDays, api, eq, expectError, log, ok, previewToken, world } from './kv2lib.mjs';

const hoursAgo = (h) => new Date(Date.now() - h * 3600_000).toISOString();

async function staffed(admin, role, key, kitchenId) {
  const u = await roleOnlyUser(admin, role, key);
  if (!(await api('GET', `/api/kitchens/${kitchenId}/staff`, admin)).some((x) => x.employeeId === u.id)) {
    await api('POST', `/api/kitchens/${kitchenId}/staff`, admin, { employeeId: u.id }, [204]);
  }
  return userToken(admin, u);
}

async function producedLine(admin, w, meal) {
  const q = (await api('POST', '/api/kitchen/production-requests', admin, {
    kitchenId: w.kitchenId, seasonId: null, sponsorSupplierId: null, requestedOn: null, periodFrom: null, periodTo: null, responsibleEmployeeId: null, notes: 'KPROOF KZ',
    lines: [{ mealId: meal.id, servings: 10, plannedDate: addDays(0), sponsorSupplierId: null, operationalPlanId: null, recipeVersionId: null }],
  })).id;
  await api('POST', `/api/kitchen/production-requests/${q}/approve?supply=false`, admin, {});
  const lineId = (await api('GET', `/api/kitchen/production-requests/${q}`, admin)).lines[0].id;
  const mr = await api('POST', `/api/kitchen/production-lines/${lineId}/request-materials`, admin, { sourceWarehouseId: w.main, purchase: false, requestedDeliveryDate: null, notes: null });
  await api('POST', `/api/inventory/stock-transfers/${mr.transferDocumentId}/dispatch`, admin, {});
  await api('POST', `/api/kitchen/transfers/${mr.transferDocumentId}/receive`, admin, { lines: null, shortfallReason: null });
  const run = await api('POST', '/api/kitchen/production-runs', admin, { lineId, runDate: null, startAtUtc: hoursAgo(2), endAtUtc: hoursAgo(1), servings: 10, ingredients: null, notes: null });
  return { lineId, run };
}

export default async function kz(admin) {
  const s = suite('kv2-kz');
  const a = await world(admin);
  const b = await world(admin);
  const mb = await acceptanceMeals(admin, b);
  let bLine;

  await s.proof('KZ.1', 'a master delete reaching another kitchen: a KitchenManager staffed only on A deletes a meal kitchen B produced → 403 Delete.OutsideScope (preview too); Admin may', async () => {
    bLine = await producedLine(admin, b, mb.riceChicken);
    const km = await staffed(admin, 'KitchenManager', 'kv2kzkm', a.kitchenId);
    await expectError('GET', `/api/kitchen/meals/${mb.riceChicken.id}/delete-preview`, km, undefined, 403, 'Delete.OutsideScope');
    await expectError('DELETE', `/api/kitchen/meals/${mb.riceChicken.id}`, km, { reason: 'KPROOF', cascade: true, token: null }, 403, 'Delete.OutsideScope');
    const pv = await api('GET', `/api/kitchen/meals/${mb.riceChicken.id}/delete-preview`, admin);
    log(`  admin preview: ${pv.rows.map((r) => `${r.table} ${r.count}`).join(', ')}`);
    ok(pv.rows.some((r) => r.table === 'ProductionRuns'), 'the cascade reaches kitchen B\'s run');
  });

  await s.proof('KZ.2', 'cost visibility: the Cook (no Kitchen.Costing.View) sees no money on the line card, runs, meal batches, the store or the line\'s movements', async () => {
    const cook = await staffed(admin, 'Cook', 'kv2kzcook', b.kitchenId);
    const card = await api('GET', `/api/kitchen/production-lines/${bLine.lineId}/card`, cook);
    const run = await api('GET', `/api/kitchen/production-runs/${bLine.run.id}`, cook);
    const batch = await api('GET', `/api/kitchen/meal-batches/${bLine.run.batchId}`, cook);
    const store = await api('GET', `/api/kitchen/store?kitchenId=${b.kitchenId}`, cook);
    const line = await api('GET', `/api/kitchen/production-lines/${bLine.lineId}`, cook);
    log(`  card actual ${card.cost.actualCost}, run cost ${run.cost}, batch unit cost ${batch.unitCost}, store value ${store.items[0]?.value}, line est ${line.line.estCost}, movement value ${line.movements[0]?.value}`);
    eq(`${card.cost.actualCost}|${card.materials.every((m) => m.consumedValue === null)}|${run.cost}|${batch.unitCost}|${store.items.every((i) => i.value === null)}|${line.line.estCost}|${line.movements.every((m) => m.value === null)}`,
      'null|true|null|null|true|null|true', 'redacted');
    const adminCard = await api('GET', `/api/kitchen/production-lines/${bLine.lineId}/card`, admin);
    ok(adminCard.cost.actualCost > 0, 'admin still sees the cost');
  });

  await s.proof('KZ.3', 'a kitchen return can only go to an active main warehouse: to another kitchen\'s store → 409 KitchenStock.ReturnTargetInvalid', async () => {
    await expectError('POST', '/api/kitchen/returns', admin, { kitchenId: a.kitchenId, lineId: null, targetWarehouseId: b.store, reason: 'KPROOF', lines: [{ itemId: a.items.rice, qty: 1 }] }, 409, 'KitchenStock.ReturnTargetInvalid');
    const ok1 = await api('POST', '/api/kitchen/returns', admin, { kitchenId: a.kitchenId, lineId: null, targetWarehouseId: a.main, reason: 'KPROOF', lines: [{ itemId: a.items.rice, qty: 1 }] });
    log(`  to the main warehouse: ${ok1.number} ${ok1.status}`);
  });

  await s.proof('KZ.4', 'the deletion log: a master delete (no kitchen) is listed for Admin only; the snapshot is null without Kitchen.Costing.View', async () => {
    const created = await api('POST', '/api/kitchen/meal-categories', admin, { nameAr: `KPROOF تصنيف ${a.t}` });
    const cat = typeof created === 'string' ? created : created.id;
    const r = await api('DELETE', `/api/kitchen/meal-categories/${cat}`, admin, { reason: 'KPROOF', cascade: true, token: await previewToken(admin, `/api/kitchen/meal-categories/${cat}`) });
    const km = await staffed(admin, 'KitchenManager', 'kv2kzkm', a.kitchenId);
    const cook = await staffed(admin, 'Cook', 'kv2kzcook', b.kitchenId);
    const kmLog = await api('GET', '/api/kitchen/deletion-log', km);
    eq(kmLog.some((x) => x.id === r.logId), false, 'a kitchen-scoped reader does not list the master delete');
    eq((await api('GET', `/api/kitchen/deletion-log/${r.logId}`, admin)).snapshotJson !== null, true, 'admin reads the snapshot');
    const runDel = await api('DELETE', `/api/kitchen/production-runs/${bLine.run.id}`, admin, { reason: 'KPROOF', cascade: true, token: await previewToken(admin, `/api/kitchen/production-runs/${bLine.run.id}`) });
    const entry = await api('GET', `/api/kitchen/deletion-log/${runDel.logId}`, cook);
    log(`  cook reads ${entry.item.number}: snapshot ${entry.snapshotJson}`);
    eq(entry.snapshotJson, null, 'snapshot hidden from the Cook');
  });

  await s.proof('KZ.5', 'Admin executes the cross-kitchen meal delete (preview token): kitchen B\'s line and its documents go with the meal; the line\'s transfer is cancelled', async () => {
    const pv = await api('GET', `/api/kitchen/meals/${mb.riceChicken.id}/delete-preview`, admin);
    const r = await api('DELETE', `/api/kitchen/meals/${mb.riceChicken.id}`, admin, { reason: 'KPROOF', cascade: true, token: pv.token });
    log(`  ${r.number}: ${r.rowCount} rows, cancelled ${r.cancelledDocuments.join(', ') || 'none'}`);
    ok(r.cancelledDocuments.length > 0, 'kitchen B\'s documents cancelled');
    await expectError('GET', `/api/kitchen/production-lines/${bLine.lineId}`, admin, undefined, 404);
    await expectError('GET', `/api/kitchen/meals/${mb.riceChicken.id}`, admin, undefined, 404);
  });

  return s.results;
}
