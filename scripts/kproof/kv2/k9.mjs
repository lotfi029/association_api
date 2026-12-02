// KV2-K9 proofs - the delete engine (D8): delete the late run → the plan is Closed again (missed 250), its SI is cancelled with
// reversal rows, the materials come back to the store and to the line, its batch goes; cascade / token / blocker rules; a
// distribution delete gives the servings back; an operational plan delete leaves its line unplanned; a whole line delete restores
// the main warehouse; the deletion log keeps a JSON snapshot.
import { suite } from '../proofs/lib.mjs';
import { acceptanceMeals, addDays, api, bal, eq, expectError, log, ok, sql1, previewToken, world } from './kv2lib.mjs';

const n = (x) => Number(x).toFixed(3);
const at = (dayOffset, hour) => `${addDays(dayOffset)}T${String(hour).padStart(2, '0')}:00:00Z`;
const del = (admin, path, body, expected) => api('DELETE', path, admin, body, expected);

export default async function k9(admin) {
  const s = suite('kv2-k9');
  const w = await world(admin);
  const m = await acceptanceMeals(admin, w);
  let plan;
  let lineId;
  let mr;
  let run1;
  let run2;
  const card = () => api('GET', `/api/kitchen/production-lines/${lineId}/card`, admin);
  const mat = (c, item) => c.materials.find((x) => x.itemId === item);

  await s.proof('K9.0', 'setup (the K7 story): plan 850, a 1,000-serving line, runs 600 + 250 (late) → the plan Completed', async () => {
    plan = (await api('POST', '/api/kitchen/operational-plans', admin, {
      seasonId: w.season, mealId: m.riceChicken.id, nameAr: 'KPROOF خطة 850', plannedQty: 850, fromDate: addDays(-5), toDate: addDays(-1), description: null,
    })).id;
    await api('POST', `/api/kitchen/operational-plans/${plan}/approve`, admin, {});
    const q = (await api('POST', '/api/kitchen/production-requests', admin, {
      kitchenId: w.kitchenId, seasonId: null, sponsorSupplierId: null, requestedOn: null, periodFrom: null, periodTo: null, responsibleEmployeeId: null, notes: 'KPROOF K9',
      lines: [{ mealId: m.riceChicken.id, servings: 1000, plannedDate: addDays(-3), sponsorSupplierId: null, operationalPlanId: plan, recipeVersionId: null }],
    })).id;
    await api('POST', `/api/kitchen/production-requests/${q}/approve?supply=false`, admin, {});
    lineId = (await api('GET', `/api/kitchen/production-requests/${q}`, admin)).lines[0].id;
    mr = await api('POST', `/api/kitchen/production-lines/${lineId}/request-materials`, admin, { sourceWarehouseId: w.main, purchase: false, requestedDeliveryDate: null, notes: null });
    await api('POST', `/api/inventory/stock-transfers/${mr.transferDocumentId}/dispatch`, admin, {});
    await api('POST', `/api/kitchen/transfers/${mr.transferDocumentId}/receive`, admin, { lines: null, shortfallReason: null });
    run1 = await api('POST', '/api/kitchen/production-runs', admin, { lineId, runDate: null, startAtUtc: at(-3, 8), endAtUtc: at(-3, 10), servings: 600, ingredients: null, notes: null });
    await api('POST', `/api/kitchen/dev/jobs/plan-end?asOf=${addDays(0)}`, admin);
    run2 = await api('POST', '/api/kitchen/production-runs', admin, { lineId, runDate: null, startAtUtc: at(-1, 8), endAtUtc: at(-1, 9), servings: 250, ingredients: null, notes: null });
    const p = (await api('GET', `/api/kitchen/operational-plans/${plan}`, admin)).plan;
    eq(`${p.status}|${p.figures.actual}`, 'Completed|850', 'late production completed the plan');
  });

  await s.proof('K9.1', 'preview of the late run: the run, its lines, movements, its batch (+ ledger rows), its SI to cancel, recalculations; no blockers', async () => {
    const pv = await api('GET', `/api/kitchen/production-runs/${run2.id}/delete-preview`, admin);
    log(`  ${pv.number}: ${pv.rows.map((r) => `${r.table} ${r.count}`).join(', ')}; docs ${pv.invDocs.map((d) => `${d.number} ${d.status}`).join(', ')}; recalc ${pv.recalculated.join(',')}; cascades ${pv.cascades}, effects ${pv.withEffects}`);
    eq(`${pv.cascades}|${pv.withEffects}|${pv.blockers.length}|${pv.invDocs.length}`, 'true|true|0|1', 'preview');
    ok(pv.rows.some((r) => r.table === 'MealBatches') && pv.rows.some((r) => r.table === 'MealTransactions'), 'batch + its ledger rows');
    await expectError('DELETE', `/api/kitchen/production-runs/${run2.id}`, admin, { reason: 'KPROOF', cascade: false, token: null }, 409, 'Delete.TokenRequired'); // FIX-K5
    await expectError('DELETE', `/api/kitchen/production-runs/${run2.id}`, admin, { reason: 'KPROOF', cascade: false, token: await previewToken(admin, `/api/kitchen/production-runs/${run2.id}`) }, 409, 'Delete.CascadeRequired');
    await expectError('DELETE', `/api/kitchen/production-runs/${run2.id}`, admin, { reason: 'KPROOF', cascade: true, token: 'NOT-THE-TOKEN' }, 409, 'Delete.PlanChanged');
    await expectError('DELETE', `/api/kitchen/production-runs/${run2.id}`, admin, { reason: '', cascade: true, token: null }, 400);
  });

  await s.proof('K9.2', 'acceptance: delete the late run → the plan Closed again (missed 250); its SI cancelled with reversal rows; chicken 62.5 back in the store and on the line; the batch gone; a log row with the snapshot', async () => {
    const storeBefore = bal(w.items.chicken, w.store);
    const pv = await api('GET', `/api/kitchen/production-runs/${run2.id}/delete-preview`, admin);
    const r = await del(admin, `/api/kitchen/production-runs/${run2.id}`, { reason: 'KPROOF تشغيلة مكررة', cascade: true, token: pv.token });
    const storeAfter = bal(w.items.chicken, w.store);
    const p = (await api('GET', `/api/kitchen/operational-plans/${plan}`, admin)).plan;
    const c = await card();
    const reversals = sql1(`select count(*) from inv."StockLedgerEntries" where "IsReversal" and "ReversalOfId" in (select "Id" from inv."StockLedgerEntries" where "VoucherId"='${run2.siDocumentId}')`);
    log(`  ${r.number} deleted (${r.rowCount} rows), cancelled ${r.cancelledDocuments.join(', ')}; plan ${p.status} missed ${p.figures.missed}; store chicken ${storeBefore} → ${storeAfter}; line consumed ${mat(c, w.items.chicken).consumed} retained ${mat(c, w.items.chicken).retained}; SI reversal rows ${reversals}`);
    eq(`${p.status}|${p.figures.actual}|${p.figures.missed}`, 'Closed|600|250', 'plan Closed again (D7 + PR-8)');
    eq(sql1(`select "Status" from inv."StockDocuments" where "Id"='${run2.siDocumentId}'`), '4', 'SI cancelled');
    ok(Number(reversals) >= 4, 'reversal rows (one per ingredient)');
    eq(n(Number(storeAfter.split(' / ')[0]) - Number(storeBefore.split(' / ')[0])), '62.500', 'chicken back in the store');
    eq(`${c.producedServings}|${n(mat(c, w.items.chicken).consumed)}|${n(mat(c, w.items.chicken).retained)}|${c.line.status}`, '600|150.000|100.000|PartiallyProduced', 'line');
    eq(sql1(`select count(*) from kit."MealBatches" where "Id"='${run2.batchId}'`), '0', 'batch deleted');
    const entry = await api('GET', `/api/kitchen/deletion-log/${r.logId}`, admin);
    ok(entry.snapshotJson.includes('"ProductionRuns"') && entry.snapshotJson.includes(run2.id), 'snapshot holds the run');
    eq(`${entry.item.entity}|${entry.item.reason}`, 'ProductionRun|KPROOF تشغيلة مكررة', 'log');
  });

  await s.proof('K9.3', 'a distribution delete gives its servings back to the batch; a meal-waste delete too', async () => {
    const hoursAgo = (h) => new Date(Date.now() - h * 3600_000).toISOString();
    const fresh = await api('POST', '/api/kitchen/production-runs', admin, { lineId, runDate: null, startAtUtc: hoursAgo(2), endAtUtc: hoursAgo(1), servings: 20, ingredients: null, notes: null });
    run1 = { ...run1, batchId: fresh.batchId };
    const d = (await api('POST', '/api/kitchen/meal-distributions', admin, {
      kitchenId: w.kitchenId, seasonId: null, mode: 'Bulk', method: 'Direct', destinationId: null, recipientNote: 'KPROOF', plannedDate: addDays(0),
      lines: [{ mealId: m.riceChicken.id, familyId: null, quantity: 5, overrideBatchId: run1.batchId }],
    })).id;
    await api('POST', `/api/kitchen/meal-distributions/${d}/approve`, admin, {});
    await api('POST', `/api/kitchen/meal-distributions/${d}/dispatch`, admin, {});
    const mid = (await api('GET', `/api/kitchen/meal-batches/${run1.batchId}`, admin)).remaining;
    await del(admin, `/api/kitchen/meal-distributions/${d}`, { reason: 'KPROOF', cascade: true, token: await previewToken(admin, `/api/kitchen/meal-distributions/${d}`) });
    const after = (await api('GET', `/api/kitchen/meal-batches/${run1.batchId}`, admin)).remaining;
    const wid = (await api('POST', '/api/kitchen/meal-waste', admin, { mealBatchId: run1.batchId, quantity: 2, reason: 'Spoiled', notes: 'KPROOF' })).id;
    await del(admin, `/api/kitchen/meal-waste/${wid}`, { reason: 'KPROOF', cascade: true, token: await previewToken(admin, `/api/kitchen/meal-waste/${wid}`) });
    const back = (await api('GET', `/api/kitchen/meal-batches/${run1.batchId}`, admin)).remaining;
    log(`  batch remaining ${mid} → ${after} after the distribution delete → ${back} after waste + its delete`);
    eq(`${after - mid}|${back}`, `5|${after}`, 'servings back');
  });

  await s.proof('K9.4', 'blocker (§19.3): deleting the material request would reverse its transfer, but this line already consumed the chicken → 409 Delete.StockUsedElsewhere naming the line', async () => {
    const pv = await api('GET', `/api/kitchen/material-requests/${mr.id}/delete-preview`, admin);
    log(`  blockers ${pv.blockers.map((b) => `${b.itemNameAr} needed ${b.needed} available ${b.available} (${b.lineNumber})`).join('; ')}`);
    ok(pv.blockers.length > 0, 'previewed');
    await expectError('DELETE', `/api/kitchen/material-requests/${mr.id}`, admin, { reason: 'KPROOF', cascade: true, token: await previewToken(admin, `/api/kitchen/material-requests/${mr.id}`) }, 409, 'Delete.StockUsedElsewhere');
  });

  await s.proof('K9.5', 'an operational plan delete leaves its line unplanned (OP-9); the meal plan stays (lines need it, D-17)', async () => {
    const r = await del(admin, `/api/kitchen/operational-plans/${plan}`, { reason: 'KPROOF', cascade: true, token: await previewToken(admin, `/api/kitchen/operational-plans/${plan}`) });
    const line = (await api('GET', `/api/kitchen/production-lines/${lineId}`, admin)).line;
    eq(`${r.entity}|${line.operationalPlanId}`, 'OperationalPlan|null', 'unplanned');
    await expectError('GET', `/api/kitchen/operational-plans/${plan}`, admin, undefined, 404, 'Plan.NotFound');
  });

  await s.proof('K9.6', 'a whole line delete: its run, batch, material request (transfer reversed back to the main warehouse) - main chicken back to 800', async () => {
    const pv = await api('GET', `/api/kitchen/production-lines/${lineId}/delete-preview`, admin);
    log(`  ${pv.number}: ${pv.rows.map((r) => `${r.table} ${r.count}`).join(', ')}; docs ${pv.invDocs.map((d) => d.number).join(', ')}; blockers ${pv.blockers.length}`);
    eq(pv.blockers.length, 0, 'no blocker - the run reversal puts back what the transfer reversal takes out (netted)');
    const r = await del(admin, `/api/kitchen/production-lines/${lineId}`, { reason: 'KPROOF', cascade: true, token: pv.token });
    log(`  deleted ${r.rowCount} rows, cancelled ${r.cancelledDocuments.join(', ')}; main chicken ${bal(w.items.chicken, w.main)}, store chicken ${bal(w.items.chicken, w.store)}`);
    eq(bal(w.items.chicken, w.main).split(' / ')[0], '800.000', 'main restored');
    eq(bal(w.items.chicken, w.store).split(' / ')[0], '0.000', 'store back to nothing');
    await expectError('GET', `/api/kitchen/production-lines/${lineId}`, admin, undefined, 404, 'Line.NotFound');
    const logRows = await api('GET', `/api/kitchen/deletion-log?kitchenId=${w.kitchenId}`, admin);
    eq(logRows.map((x) => x.entity).join(','), 'ProductionLine,OperationalPlan,MealWaste,MealDistribution,ProductionRun', 'the log, newest first');
  });

  return s.results;
}
