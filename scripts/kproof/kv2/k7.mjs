// KV2-K7 proofs - runs and kitchen materials: a 1,000-serving «أرز بالدجاج» line linked to an 850-serving operational plan;
// runs 600 + 250 → 850 produced at 36.35 per serving (the frozen estimate is 6.35: chicken unpriced at approval, KD-8); the plan closes short at its end and completes by
// late production (D7 with real runs); variance reasons; a 10 kg line return lowers net issued, never the cost per serving (R6);
// write-offs (line and general); close-short with close-out (KM-5) freezes the card; a second line closes out (ToClose →
// Produced) with a return disposition.
import { suite } from '../proofs/lib.mjs';
import { acceptanceMeals, addDays, api, eq, expectError, log, ok, sql1, world } from './kv2lib.mjs';

const n = (x) => Number(x).toFixed(3);
const at = (dayOffset, hour) => `${addDays(dayOffset)}T${String(hour).padStart(2, '0')}:00:00Z`;

export default async function k7(admin) {
  const s = suite('kv2-k7');
  const w = await world(admin);
  const m = await acceptanceMeals(admin, w);
  let plan;
  let lineId;
  let requestId;
  const card = () => api('GET', `/api/kitchen/production-lines/${lineId}/card`, admin);
  const mat = (c, item) => c.materials.find((x) => x.itemId === item);
  const planOf = async () => (await api('GET', `/api/kitchen/operational-plans/${plan}`, admin)).plan;

  await s.proof('K7.1', 'setup: plan 850 (today-5 … today-1), a 1,000-serving line linked to it, approved (est 6,350 / 6.35 - KD-8: chicken has no kitchen-store rate at approval, so it is unpriced), materials transferred from main and received', async () => {
    plan = (await api('POST', '/api/kitchen/operational-plans', admin, {
      seasonId: w.season, mealId: m.riceChicken.id, nameAr: 'KPROOF خطة 850', plannedQty: 850, fromDate: addDays(-5), toDate: addDays(-1), description: null,
    })).id;
    await api('POST', `/api/kitchen/operational-plans/${plan}/approve`, admin, {});
    requestId = (await api('POST', '/api/kitchen/production-requests', admin, {
      kitchenId: w.kitchenId, seasonId: null, sponsorSupplierId: null, requestedOn: addDays(-5), periodFrom: null, periodTo: null, responsibleEmployeeId: null, notes: 'KPROOF KV2 K7',
      lines: [{ mealId: m.riceChicken.id, servings: 1000, plannedDate: addDays(-3), sponsorSupplierId: null, operationalPlanId: plan, recipeVersionId: null }],
    })).id;
    await api('POST', `/api/kitchen/production-requests/${requestId}/approve?supply=false`, admin, {});
    lineId = (await api('GET', `/api/kitchen/production-requests/${requestId}`, admin)).lines[0].id;
    const mr = await api('POST', '/api/kitchen/dev/line-transfer', admin, { lineId: lineId, sourceWarehouseId: w.main });
    log(`  ${mr.number}: ${mr.lines.map((l) => `${l.itemNameAr} ${l.transferQty}`).join(', ')}`);
    await api('POST', `/api/inventory/stock-transfers/${mr.transferDocumentId}/dispatch`, admin, {});
    await api('POST', `/api/kitchen/transfers/${mr.transferDocumentId}/receive`, admin, { lines: null, shortfallReason: null });
    const c = await card();
    eq(`${c.cost.estCost}|${c.cost.estPerServing}|${c.line.status}`, '6350|6.35|Ready', 'line approved and ready');
    eq(`${n(mat(c, w.items.rice).received)}|${n(mat(c, w.items.chicken).received)}`, '70.000|250.000', 'received for the line (rice 150 − the store\'s 80 shared)');
  });

  await s.proof('K7.2', 'PR-2 preview: max producible 1,000 (rice 70 retained + 80 shared = 150 / 0.15)', async () => {
    const p = await api('GET', `/api/kitchen/production-lines/${lineId}/run-preview?servings=600`, admin);
    const it = (i) => p.items.find((x) => x.itemId === i);
    log(`  max ${p.maxProducible}; rice ${it(w.items.rice).retained}+${it(w.items.rice).shared}, chicken planned ${it(w.items.chicken).planned}`);
    eq(`${p.maxProducible}|${n(it(w.items.chicken).planned)}|${n(it(w.items.rice).retained)}|${n(it(w.items.rice).shared)}`, '1000|150.000|70.000|80.000', 'preview');
  });

  await s.proof('K7.3', 'run 1 (600): SI + batch KMB_ (use-by = end + 6 h), cost 21,810.00 = 36.35 × 600; retained first then shared (rice 70 + 20); line PartiallyProduced; plan InProgress', async () => {
    const r = await api('POST', '/api/kitchen/production-runs', admin, { lineId, runDate: null, startAtUtc: at(-3, 8), endAtUtc: at(-3, 10), servings: 600, ingredients: null, notes: 'KPROOF' });
    const rice = r.lines.find((l) => l.itemId === w.items.rice);
    log(`  ${r.number} ${r.servings} cost ${r.cost} / ${r.costPerServing}; SI ${r.siDocumentNumber}; batch ${r.batchNumber}; rice ${rice.consumed} (from shared ${rice.fromShared})`);
    ok(/^KRN_\d{6}$/.test(r.number) && /^KMB_\d{6}$/.test(r.batchNumber), 'numbers');
    eq(`${r.cost}|${r.costPerServing}|${n(rice.fromShared)}`, '21810|36.35|20.000', 'cost and shared draw');
    eq(sql1(`select "UseByUtc" - "ProducedAtUtc" from kit."MealBatches" where "Id"='${r.batchId}'`), '06:00:00', 'use-by');
    eq(sql1(`select "Status" || ' ' || "IssueTo" from inv."StockDocuments" where "Id"='${r.siDocumentId}'`), '2 2', 'SI Submitted (2), IssueTo Kitchen (2)');
    eq((await card()).line.status, 'PartiallyProduced', 'line');
    eq(`${(await planOf()).status}|${(await planOf()).figures.actual}`, 'InProgress|600', 'plan');
  });

  await s.proof('K7.4', 'D7 with real runs: the job as of today closes the plan (missed 250); PR-5 a 12 % variance with no reason is 400', async () => {
    await api('POST', `/api/kitchen/dev/jobs/plan-end?asOf=${addDays(0)}`, admin);
    const p = await planOf();
    eq(`${p.status}|${p.figures.missed}`, 'Closed|250', 'closed short');
    await expectError('POST', '/api/kitchen/production-runs', admin, {
      lineId, runDate: null, startAtUtc: at(-1, 8), endAtUtc: at(-1, 9), servings: 250,
      ingredients: [{ itemId: w.items.chicken, consumed: 70, wasted: 0, varianceReason: null }], notes: null,
    }, 400, 'Run.VarianceReasonRequired');
  });

  await s.proof('K7.5', 'run 2 (250, late): 850 produced, 30,897.50 = 36.35 per serving (30 above the 6.35 estimate, which left chicken unpriced); the plan completes by late production (missed 0)', async () => {
    const r = await api('POST', '/api/kitchen/production-runs', admin, { lineId, runDate: null, startAtUtc: at(-1, 8), endAtUtc: at(-1, 9), servings: 250, ingredients: null, notes: null });
    const c = await card();
    log(`  ${r.number} cost ${r.cost}; card: produced ${c.producedServings}, actual ${c.cost.actualCost} / ${c.cost.actualPerServing}, est ${c.cost.estPerServing}, variance ${c.cost.variance}`);
    eq(`${c.producedServings}|${c.cost.actualCost}|${c.cost.actualPerServing}|${c.cost.variance}`, '850|30897.5|36.35|30', 'cost per serving; variance = the unpriced chicken');
    const p = await planOf();
    eq(`${p.status}|${p.figures.actual}|${p.figures.missed}`, 'Completed|850|0', 'late production');
    eq(`${n(mat(c, w.items.chicken).retained)}|${n(mat(c, w.items.chicken).netIssued)}`, '37.500|250.000', 'chicken retained / net issued');
  });

  await s.proof('K7.6', 'KM-2a return 10 kg chicken → net issued 240, cost per serving unchanged (R6); more than retained is 409', async () => {
    await expectError('POST', '/api/kitchen/returns', admin, { kitchenId: w.kitchenId, lineId, targetWarehouseId: w.main, reason: 'KPROOF', lines: [{ itemId: w.items.chicken, qty: 50 }] }, 409, 'Return.ExceedsLineBalance');
    const ret = await api('POST', '/api/kitchen/returns', admin, { kitchenId: w.kitchenId, lineId, targetWarehouseId: w.main, reason: 'KPROOF مرتجع', lines: [{ itemId: w.items.chicken, qty: 10 }] });
    const c = await card();
    log(`  ${ret.number} ${ret.status} ${ret.transferDocumentNumber}: chicken net issued ${mat(c, w.items.chicken).netIssued}, retained ${mat(c, w.items.chicken).retained}; per serving ${c.cost.actualPerServing}`);
    ok(/^KRT_\d{6}$/.test(ret.number), 'KRT number');
    eq(`${n(mat(c, w.items.chicken).netIssued)}|${n(mat(c, w.items.chicken).retained)}|${c.cost.actualPerServing}`, '240.000|27.500|36.35', 'R6');
  });

  await s.proof('K7.7', 'KM-4 write-offs: a line write-off (2.5 kg chicken, Spoiled) is the line\'s waste; a general one takes shared stock only', async () => {
    const wo = (await api('POST', '/api/kitchen/write-offs', admin, { kitchenId: w.kitchenId, lineId, reason: 'Spoiled', notes: 'KPROOF', lines: [{ itemId: w.items.chicken, qty: 2.5 }] })).id;
    const done = await api('POST', `/api/kitchen/write-offs/${wo}/confirm`, admin, {});
    const g = (await api('POST', '/api/kitchen/write-offs', admin, { kitchenId: w.kitchenId, lineId: null, reason: 'Expired', notes: 'KPROOF', lines: [{ itemId: w.items.onion, qty: 5 }] })).id;
    const gd = await api('POST', `/api/kitchen/write-offs/${g}/confirm`, admin, {});
    const c = await card();
    log(`  ${done.number} ${done.status} ${done.saDocumentNumber} value ${done.lines[0].value}; general ${gd.number} ${gd.status}; chicken wasted ${mat(c, w.items.chicken).wasted}`);
    eq(`${done.status}|${n(mat(c, w.items.chicken).wasted)}|${n(mat(c, w.items.chicken).retained)}|${done.lines[0].value}`, 'Confirmed|2.500|25.000|300', 'line write-off');
    eq(gd.status, 'Confirmed', 'general write-off');
    await expectError('POST', `/api/kitchen/write-offs/${wo}/confirm`, admin, {}, 409, 'MaterialWriteOff.NotDraft');
  });

  await s.proof('K7.8', 'close-short (850 of 1,000) with the close-out: chicken 25 retained → shared; ClosedShort; the card is frozen; a run on it is 409; the request is PartiallyCompleted', async () => {
    const before = await api('GET', `/api/kitchen/store?kitchenId=${w.kitchenId}`, admin);
    const sharedBefore = before.items.find((i) => i.itemId === w.items.chicken).shared;
    const l = await api('POST', `/api/kitchen/production-lines/${lineId}/close-short`, admin, { reason: 'KPROOF اكتفاء', dispositions: [{ itemId: w.items.chicken, action: 'Retain', targetWarehouseId: null }] });
    const c = await card();
    const after = await api('GET', `/api/kitchen/store?kitchenId=${w.kitchenId}`, admin);
    log(`  ${l.number} ${l.status}; card frozen ${c.frozen}; chicken shared ${sharedBefore} → ${after.items.find((i) => i.itemId === w.items.chicken).shared}`);
    eq(`${l.status}|${c.frozen}|${n(mat(c, w.items.chicken).released)}`, 'ClosedShort|true|25.000', 'closed short + frozen');
    eq(n(after.items.find((i) => i.itemId === w.items.chicken).shared - sharedBefore), '25.000', 'released to shared');
    await expectError('POST', '/api/kitchen/production-runs', admin, { lineId, runDate: null, startAtUtc: at(0, 8), endAtUtc: at(0, 9), servings: 10, ingredients: null, notes: null }, 409, 'Line.NotOpen');
    eq((await api('GET', `/api/kitchen/production-requests/${requestId}`, admin)).request.status, 'PartiallyCompleted', 'request');
  });

  await s.proof('K7.9', 'ToClose → close-out: a 100-serving soup line consumes 7.5 kg lentils of 8 (6 %, no reason needed) → ToClose; close-out returns the 0.5 kg → Produced (frozen)', async () => {
    const q = (await api('POST', '/api/kitchen/production-requests', admin, {
      kitchenId: w.kitchenId, seasonId: null, sponsorSupplierId: null, requestedOn: null, periodFrom: null, periodTo: null, responsibleEmployeeId: null, notes: null,
      lines: [{ mealId: m.lentilSoup.id, servings: 100, plannedDate: addDays(0), sponsorSupplierId: null, operationalPlanId: null, recipeVersionId: null }],
    })).id;
    await api('POST', `/api/kitchen/production-requests/${q}/approve?supply=false`, admin, {});
    const soup = (await api('GET', `/api/kitchen/production-requests/${q}`, admin)).lines[0].id;
    const mr = await api('POST', '/api/kitchen/dev/line-transfer', admin, { lineId: soup, sourceWarehouseId: w.main });
    await api('POST', `/api/inventory/stock-transfers/${mr.transferDocumentId}/dispatch`, admin, {});
    await api('POST', `/api/kitchen/transfers/${mr.transferDocumentId}/receive`, admin, { lines: null, shortfallReason: null });
    await api('POST', '/api/kitchen/production-runs', admin, {
      lineId: soup, runDate: null, startAtUtc: at(0, 6), endAtUtc: at(0, 7), servings: 100,
      ingredients: [{ itemId: w.items.lentils, consumed: 7.5, wasted: 0, varianceReason: null }], notes: null,
    });
    const mid = await api('GET', `/api/kitchen/production-lines/${soup}`, admin);
    eq(mid.line.status, 'ToClose', 'plan reached with 0.5 kg retained');
    const l = await api('POST', `/api/kitchen/production-lines/${soup}/close-out`, admin, { dispositions: [{ itemId: w.items.lentils, action: 'Return', targetWarehouseId: w.main }] });
    const c = await api('GET', `/api/kitchen/production-lines/${soup}/card`, admin);
    const len = c.materials.find((x) => x.itemId === w.items.lentils);
    log(`  ${l.number} ${l.status}; lentils received ${len.received} consumed ${len.consumed} returned ${len.returned} retained ${len.retained}; frozen ${c.frozen}`);
    eq(`${l.status}|${c.frozen}|${n(len.returned)}|${n(len.retained)}`, 'Produced|true|0.500|0.000', 'closed out');
  });

  return s.results;
}
