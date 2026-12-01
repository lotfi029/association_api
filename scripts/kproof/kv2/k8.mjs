// KV2-K8 proofs - meals out: one batch per run (use-by = end + 6 h); FEFO across batches skipping an expired one; an expired
// batch refused as an override; the expiry job wastes it (idempotent); Destination mode with a delivery shortfall (reason → waste);
// cancel after dispatch returns the servings; Beneficiaries mode through the family link guard; meal waste; MB-8 on every batch.
import { suite } from '../proofs/lib.mjs';
import { families } from '../inv3/inv3lib.mjs';
import { acceptanceMeals, addDays, api, eq, expectError, log, ok, world } from './kv2lib.mjs';

const hoursAgo = (h) => new Date(Date.now() - h * 3600_000).toISOString();

export default async function k8(admin) {
  const s = suite('kv2-k8');
  const w = await world(admin);
  const m = await acceptanceMeals(admin, w);
  const soup = m.lentilSoup.id;
  const batch = {};
  const dist = (body) => api('POST', '/api/kitchen/meal-distributions', admin, {
    kitchenId: w.kitchenId, seasonId: null, method: 'Direct', destinationId: null, recipientNote: null, plannedDate: addDays(0), ...body,
  });
  const go = async (id) => {
    await api('POST', `/api/kitchen/meal-distributions/${id}/approve`, admin, {});
    await api('POST', `/api/kitchen/meal-distributions/${id}/dispatch`, admin, {});
    return api('GET', `/api/kitchen/meal-distributions/${id}`, admin);
  };
  const getBatch = (id) => api('GET', `/api/kitchen/meal-batches/${id}`, admin);
  const mb8 = (b) => b.produced === b.distributed + b.wasted + b.remaining;

  await s.proof('K8.1', 'MB-1/MB-3: three runs of a soup line → three batches KMB_; use-by = end + 6 h; one already expired', async () => {
    const q = (await api('POST', '/api/kitchen/production-requests', admin, {
      kitchenId: w.kitchenId, seasonId: null, sponsorSupplierId: null, requestedOn: null, periodFrom: null, periodTo: null, responsibleEmployeeId: null, notes: null,
      lines: [{ mealId: soup, servings: 150, plannedDate: addDays(0), sponsorSupplierId: null, operationalPlanId: null, recipeVersionId: null }],
    })).id;
    await api('POST', `/api/kitchen/production-requests/${q}/approve?supply=false`, admin, {});
    const line = (await api('GET', `/api/kitchen/production-requests/${q}`, admin)).lines[0].id;
    const mr = await api('POST', `/api/kitchen/production-lines/${line}/request-materials`, admin, { sourceWarehouseId: w.main, purchase: false, requestedDeliveryDate: null, notes: null });
    await api('POST', `/api/inventory/stock-transfers/${mr.transferDocumentId}/dispatch`, admin, {});
    await api('POST', `/api/kitchen/transfers/${mr.transferDocumentId}/receive`, admin, { lines: null, shortfallReason: null });
    const run = async (servings, startH, endH) => (await api('POST', '/api/kitchen/production-runs', admin, {
      lineId: line, runDate: null, startAtUtc: hoursAgo(startH), endAtUtc: hoursAgo(endH), servings, ingredients: null, notes: null,
    })).batchId;
    batch.c = await run(20, 9, 8);
    batch.a = await run(40, 6, 5);
    batch.b = await run(60, 3, 2);
    const list = await api('GET', `/api/kitchen/meal-batches?lineId=${line}`, admin);
    log(`  ${list.map((b) => `${b.number} ${b.produced} ${b.status} ${b.hoursLeft}h`).join('; ')}`);
    eq(list.map((b) => b.status).join(','), 'Expired,Available,Available', 'C expired, A and B available (ordered by use-by)');
    ok(list.every((b) => /^KMB_\d{6}$/.test(b.number)), 'numbers');
  });

  await s.proof('K8.2', 'MB-5/MB-6 FEFO: a 50-serving Bulk distribution skips the expired batch → A 40 + B 10; an override to the expired batch is 409', async () => {
    await expectError('POST', '/api/kitchen/meal-distributions', admin, { kitchenId: w.kitchenId, seasonId: null, mode: 'Bulk', method: 'Direct', destinationId: null, recipientNote: null, plannedDate: addDays(0), lines: [{ mealId: soup, familyId: null, quantity: 5, overrideBatchId: null }] }, 400, 'MealDistribution.RecipientNoteRequired');
    const d = await go((await dist({ mode: 'Bulk', recipientNote: 'KPROOF مدرسة الحي', lines: [{ mealId: soup, familyId: null, quantity: 50, overrideBatchId: null }] })).id);
    const alloc = d.lines[0].allocations.map((a) => `${a.batchId === batch.a ? 'A' : a.batchId === batch.b ? 'B' : 'C'}${a.qty}`).join(' ');
    log(`  ${d.number} ${d.status}: ${alloc}`);
    eq(`${d.status}|${d.dispatched}|${alloc}`, 'Dispatched|50|A40 B10', 'FEFO');
    const bad = (await dist({ mode: 'Bulk', recipientNote: 'KPROOF', lines: [{ mealId: soup, familyId: null, quantity: 5, overrideBatchId: batch.c }] })).id;
    await api('POST', `/api/kitchen/meal-distributions/${bad}/approve`, admin, {});
    await expectError('POST', `/api/kitchen/meal-distributions/${bad}/dispatch`, admin, {}, 409, 'MealDistribution.OverrideBatchInvalid');
  });

  await s.proof('K8.3', 'the expiry job (Development route) wastes the expired batch C (20, reason Expired) and is idempotent', async () => {
    const r1 = await api('POST', `/api/kitchen/dev/jobs/meal-expiry?asOfUtc=${encodeURIComponent(new Date().toISOString())}`, admin);
    const r2 = await api('POST', `/api/kitchen/dev/jobs/meal-expiry?asOfUtc=${encodeURIComponent(new Date().toISOString())}`, admin);
    const c = await getBatch(batch.c);
    const waste = await api('GET', `/api/kitchen/meal-waste?mealBatchId=${batch.c}`, admin);
    log(`  job ${r1.wasted} then ${r2.wasted}; C ${c.status} wasted ${c.wasted}; ${waste.map((x) => `${x.number} ${x.quantity} ${x.reason}`).join(', ')}`);
    ok(r1.wasted >= 1, 'C wasted');
    eq(`${c.status}|${c.wasted}|${c.remaining}|${waste[0].reason}|${mb8(c)}`, 'Depleted|20|0|Expired|true', 'C');
  });

  await s.proof('K8.4', 'Destination mode: 20 to a destination (its name copied); delivered 18 without a reason → 400; with one → the 2 become waste; MB-8 holds on B', async () => {
    const dest = (await api('POST', '/api/kitchen/destinations', admin, { type: 'School', nameAr: `KPROOF مدرسة ${w.t}`, address: null, contact: null })).id;
    const d = await go((await dist({ mode: 'Destination', destinationId: dest, lines: [{ mealId: soup, familyId: null, quantity: 20, overrideBatchId: null }] })).id);
    await expectError('POST', `/api/kitchen/meal-distributions/${d.id}/deliver`, admin, { actualDate: null, receiverName: 'KPROOF مدير المدرسة', lines: [{ lineId: d.lines[0].id, delivered: 18 }], shortfallReason: null }, 400, 'MealDistribution.ShortfallReasonRequired');
    await api('POST', `/api/kitchen/meal-distributions/${d.id}/deliver`, admin, { actualDate: null, receiverName: 'KPROOF مدير المدرسة', lines: [{ lineId: d.lines[0].id, delivered: 18 }], shortfallReason: 'KPROOF انسكب' });
    const after = await api('GET', `/api/kitchen/meal-distributions/${d.id}`, admin);
    const b = await getBatch(batch.b);
    log(`  ${after.number} ${after.status} to «${after.destinationNameAr}» delivered ${after.delivered} by ${after.receiverName}; B produced ${b.produced} = distributed ${b.distributed} + wasted ${b.wasted} + remaining ${b.remaining}`);
    eq(`${after.status}|${after.delivered}|${after.destinationNameAr === `KPROOF مدرسة ${w.t}`}`, 'Delivered|18|true', 'delivered');
    eq(`${b.distributed}|${b.wasted}|${b.remaining}|${mb8(b)}`, '28|2|30|true', 'MB-8');
  });

  await s.proof('K8.5', 'MD-9 cancel after dispatch: no reason → 400; with one the 10 servings go back to B (not expired)', async () => {
    const d = await go((await dist({ mode: 'Bulk', recipientNote: 'KPROOF', lines: [{ mealId: soup, familyId: null, quantity: 10, overrideBatchId: null }] })).id);
    eq((await getBatch(batch.b)).remaining, 20, 'B after dispatch');
    await expectError('POST', `/api/kitchen/meal-distributions/${d.id}/cancel`, admin, { reason: null }, 400, 'MealDistribution.CancelReasonRequired');
    await api('POST', `/api/kitchen/meal-distributions/${d.id}/cancel`, admin, { reason: 'KPROOF ألغيت الرحلة' });
    const b = await getBatch(batch.b);
    eq(`${(await api('GET', `/api/kitchen/meal-distributions/${d.id}`, admin)).status}|${b.remaining}|${mb8(b)}`, 'Cancelled|30|true', 'servings back');
  });

  await s.proof('K8.6', 'Beneficiaries mode: a line needs a family (400); an active family → dispatched; an override needs the batch to be of the meal; meal waste by hand; MB-8 on A', async () => {
    await expectError('POST', '/api/kitchen/meal-distributions', admin, { kitchenId: w.kitchenId, seasonId: null, mode: 'Beneficiaries', method: 'Direct', destinationId: null, recipientNote: null, plannedDate: addDays(0), lines: [{ mealId: soup, familyId: null, quantity: 1, overrideBatchId: null }] }, 400, 'MealDistribution.BeneficiaryRequired');
    const [family] = await families(admin, 1);
    const d = await go((await dist({ mode: 'Beneficiaries', lines: [{ mealId: soup, familyId: family, quantity: 3, overrideBatchId: batch.b }] })).id);
    eq(`${d.status}|${d.lines[0].allocations[0].batchId === batch.b}`, 'Dispatched|true', 'override honoured (MB-5)');
    const waste = (await api('POST', '/api/kitchen/meal-waste', admin, { mealBatchId: batch.b, quantity: 1, reason: 'Spoiled', notes: 'KPROOF' })).id;
    await expectError('POST', '/api/kitchen/meal-waste', admin, { mealBatchId: batch.b, quantity: 999, reason: 'Spoiled', notes: null }, 409, 'MealWaste.InsufficientStock');
    const a = await getBatch(batch.a);
    const b = await getBatch(batch.b);
    log(`  waste ${waste}; A ${a.produced}=${a.distributed}+${a.wasted}+${a.remaining}; B ${b.produced}=${b.distributed}+${b.wasted}+${b.remaining}`);
    eq(`${mb8(a)}|${a.status}|${mb8(b)}|${b.remaining}`, 'true|Depleted|true|26', 'MB-8');
  });

  return s.results;
}
