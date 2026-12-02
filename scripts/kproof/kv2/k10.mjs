// KV2-K10 proofs - the reports equal the fixture: a 1,000-serving line on an 850 plan, chicken transferred 250 / received 245
// (transit loss 5 × 120 = 600), runs 600 + 250; a 400 lentil plan that ends unproduced (missed 400). Each report row is checked
// against the line card or a direct SQL sum; the Cook (no Kitchen.Costing.View) sees no money; the close check lists the open
// store transfer; close with carry-over freezes the season report (D7 final) and leaves the kitchen and its store active.
import { suite, userToken } from '../proofs/lib.mjs';
import { roleOnlyUser } from '../inv3/inv3lib.mjs';
import { acceptanceMeals, addDays, api, eq, log, ok, sql1, world } from './kv2lib.mjs';

const n = (x, d = 3) => Number(x).toFixed(d);
const at = (dayOffset, hour) => `${addDays(dayOffset)}T${String(hour).padStart(2, '0')}:00:00Z`;

export default async function k10(admin) {
  const s = suite('kv2-k10');
  const w = await world(admin);
  const m = await acceptanceMeals(admin, w);
  let lineId;
  let mr;
  let lentilPlan;
  const R = (path) => api('GET', `/api/kitchen/reports/${path}`, admin);
  const card = () => api('GET', `/api/kitchen/production-lines/${lineId}/card`, admin);

  await s.proof('K10.0', 'setup: plan 850 + a 1,000-serving line; chicken 250 sent, 245 received (shortfall reason); the close check lists the open transfer; runs 600 + 250', async () => {
    const plan = (await api('POST', '/api/kitchen/operational-plans', admin, {
      seasonId: w.season, mealId: m.riceChicken.id, nameAr: 'KPROOF خطة 850', plannedQty: 850, fromDate: addDays(-5), toDate: addDays(-1), description: null,
    })).id;
    await api('POST', `/api/kitchen/operational-plans/${plan}/approve`, admin, {});
    lentilPlan = (await api('POST', '/api/kitchen/operational-plans', admin, {
      seasonId: w.season, mealId: m.lentilSoup.id, nameAr: 'KPROOF خطة عدس 400', plannedQty: 400, fromDate: addDays(-6), toDate: addDays(-2), description: null,
    })).id;
    await api('POST', `/api/kitchen/operational-plans/${lentilPlan}/approve`, admin, {});
    const q = (await api('POST', '/api/kitchen/production-requests', admin, {
      kitchenId: w.kitchenId, seasonId: null, sponsorSupplierId: null, requestedOn: null, periodFrom: null, periodTo: null, responsibleEmployeeId: null, notes: 'KPROOF K10',
      lines: [{ mealId: m.riceChicken.id, servings: 1000, plannedDate: addDays(-3), sponsorSupplierId: null, operationalPlanId: plan, recipeVersionId: null }],
    })).id;
    await api('POST', `/api/kitchen/production-requests/${q}/approve?supply=false`, admin, {});
    lineId = (await api('GET', `/api/kitchen/production-requests/${q}`, admin)).lines[0].id;
    mr = await api('POST', `/api/kitchen/production-lines/${lineId}/request-materials`, admin, { sourceWarehouseId: w.main, purchase: false, requestedDeliveryDate: null, notes: null });
    await api('POST', `/api/inventory/stock-transfers/${mr.transferDocumentId}/dispatch`, admin, {});
    const check = await api('GET', `/api/kitchen/seasons/${w.season}/close-check`, admin);
    const open = check.blockers.find((b) => b.kind === 'OpenStoreDocument');
    log(`  close check: ${check.blockers.map((b) => `${b.kind}${b.number ? ` ${b.number}` : ''}`).join(', ')}`);
    ok(open && open.documentId === mr.transferDocumentId && open.action === 'ReceiveOrCancel', 'the dispatched transfer is a blocker');
    const doc = await api('GET', `/api/inventory/documents/${mr.transferDocumentId}`, admin);
    const chicken = doc.lines.find((l) => l.itemId === w.items.chicken);
    eq(n(chicken.qty), '250.000', 'chicken sent');
    await api('POST', `/api/kitchen/transfers/${mr.transferDocumentId}/receive`, admin, { lines: [{ documentLineId: chicken.id, receivedQty: 245 }], shortfallReason: 'KPROOF تلف في الطريق' });
    await api('POST', '/api/kitchen/production-runs', admin, { lineId, runDate: null, startAtUtc: at(-3, 8), endAtUtc: at(-3, 10), servings: 600, ingredients: null, notes: null });
    await api('POST', '/api/kitchen/production-runs', admin, { lineId, runDate: null, startAtUtc: at(-3, 11), endAtUtc: at(-3, 12), servings: 250, ingredients: null, notes: null });
    await api('POST', `/api/kitchen/dev/jobs/plan-end?asOf=${addDays(0)}`, admin);
  });

  await s.proof('K10.1', 'RP-5 production cost: the line row = the card (actual cost, cost per serving, estimate); the season report cost = Σ run costs in SQL', async () => {
    const c = await card();
    const row = (await R(`production-cost?seasonId=${w.season}`)).find((r) => r.lineId === lineId);
    log(`  line ${row.number}: produced ${row.producedServings}, actual ${row.actualCost} (${row.actualPerServing}/serving), estimate ${row.estPerServing}, waste ${row.wasteCost}`);
    eq(`${row.producedServings}|${n(row.actualCost, 2)}|${n(row.actualPerServing, 4)}|${n(row.estPerServing, 4)}`,
      `850|${n(c.cost.actualCost, 2)}|${n(c.cost.actualPerServing, 4)}|${n(c.cost.estPerServing, 4)}`, 'row = card');
    eq(n(row.actualPerServing, 2), '36.35', 'cost per serving = the K7 acceptance figure');
    const sqlCost = sql1(`select sum("Cost")::numeric(18,2) from kit."ProductionRuns" where "SeasonId"='${w.season}'`);
    const season = await R(`season/${w.season}`);
    eq(n(season.production.cost, 2), sqlCost, 'season cost = Σ runs');
    eq(`${season.production.produced}|${season.production.runs}`, '850|2', 'season production');
  });

  await s.proof('K10.2', 'RP-6 materials reconciliation: every row of the line = the card material (received, net issued, consumed, retained)', async () => {
    const c = await card();
    const rows = (await R(`materials?seasonId=${w.season}`)).filter((r) => r.lineId === lineId);
    for (const mat of c.materials) {
      const r = rows.find((x) => x.itemId === mat.itemId);
      eq(`${n(r.received)}|${n(r.netIssued)}|${n(r.consumed)}|${n(r.retained)}`, `${n(mat.received)}|${n(mat.netIssued)}|${n(mat.consumed)}|${n(mat.retained)}`, `material ${mat.itemNameAr}`);
    }
    const ch = rows.find((x) => x.itemId === w.items.chicken);
    log(`  chicken: received ${ch.received}, consumed ${ch.consumed}, retained ${ch.retained}`);
    eq(`${n(ch.received)}|${n(ch.consumed)}|${n(ch.retained)}`, '245.000|212.500|32.500', 'chicken');
  });

  await s.proof('K10.3', 'RP-7 production time: 2 runs, 3 hours, 283.33 servings / hour, no delay', async () => {
    const row = (await R(`production-time?seasonId=${w.season}`)).find((r) => r.lineId === lineId);
    log(`  runs ${row.runCount}, hours ${row.hours}, servings/hour ${row.servingsPerHour}, delay ${row.delayDays}`);
    eq(`${row.runCount}|${n(row.hours, 2)}|${n(row.servingsPerHour, 2)}|${row.delayDays}`, '2|3.00|283.33|0', 'time');
  });

  await s.proof('K10.4', 'V5 transfers: chicken sent 250 / received 245 / loss 5 × 120 = 600 «فاقد نقل»; the season report carries the same transit loss', async () => {
    const row = (await R(`transfers?seasonId=${w.season}`)).find((r) => r.documentId === mr.transferDocumentId && r.itemId === w.items.chicken);
    log(`  ${row.number} ${row.status}: sent ${row.sent}, received ${row.received}, loss ${row.transitLoss} = ${row.transitLossValue}; reason ${row.shortfallReason}`);
    eq(`${n(row.sent)}|${n(row.received)}|${n(row.transitLoss)}|${n(row.transitLossValue, 2)}|${row.lineId}`, `250.000|245.000|5.000|600.00|${lineId}`, 'transit loss');
    eq(n((await R(`season/${w.season}`)).production.transitLossValue, 2), '600.00', 'season transit loss');
  });

  await s.proof('K10.5', 'RP-3 missed: the lentil plan ended unproduced (missed 400, «انتهت المدة»); the season report planning = /seasons/{id}/planning', async () => {
    const row = (await R(`missed?seasonId=${w.season}`)).find((r) => r.planId === lentilPlan);
    log(`  ${row.planNumber}: planned ${row.planned}, actual ${row.actual}, missed ${row.missed}, reason ${row.reason}`);
    eq(`${row.planned}|${row.actual}|${row.missed}`, '400|0|400', 'missed row');
    const season = await R(`season/${w.season}`);
    const planning = await api('GET', `/api/kitchen/seasons/${w.season}/planning`, admin);
    eq(JSON.stringify(season.planning), JSON.stringify(planning.totals), 'season report planning = the planning view');
    eq(season.missedByReason.reduce((a, b) => a + b.missed, 0), planning.totals.missed, 'missed by reason sums to the total');
    const history = await R(`planning-history?seasonId=${w.season}`);
    ok(history.some((h) => h.refId === lentilPlan && h.toStatus === 'Closed'), 'RP-4 history shows the plan closing');
  });

  await s.proof('K10.6', 'RP-8 distribution: a fresh batch, 10 delivered in Bulk; per meal produced = distributed + wasted + remaining = SQL; RP-9 lists the expired batches', async () => {
    const hoursAgo = (h) => new Date(Date.now() - h * 3600_000).toISOString();
    const fresh = await api('POST', '/api/kitchen/production-runs', admin, { lineId, runDate: null, startAtUtc: hoursAgo(2), endAtUtc: hoursAgo(1), servings: 20, ingredients: null, notes: null });
    const d = (await api('POST', '/api/kitchen/meal-distributions', admin, {
      kitchenId: w.kitchenId, seasonId: null, mode: 'Bulk', method: 'Direct', destinationId: null, recipientNote: 'KPROOF', plannedDate: addDays(0),
      lines: [{ mealId: m.riceChicken.id, familyId: null, quantity: 10, overrideBatchId: fresh.batchId }],
    })).id;
    await api('POST', `/api/kitchen/meal-distributions/${d}/approve`, admin, {});
    await api('POST', `/api/kitchen/meal-distributions/${d}/dispatch`, admin, {});
    await api('POST', `/api/kitchen/meal-distributions/${d}/deliver`, admin, { actualDate: null, receiverName: 'KPROOF', lines: null, shortfallReason: null });
    const rep = await R(`distribution?seasonId=${w.season}`);
    const meal = rep.byMeal.find((r) => r.mealId === m.riceChicken.id);
    const sqlProduced = sql1(`select sum("ProducedQty") from kit."MealBatches" where "SeasonId"='${w.season}' and "MealId"='${m.riceChicken.id}'`);
    const sqlRemaining = sql1(`select sum("RemainingQty") from kit."MealBatches" where "SeasonId"='${w.season}' and "MealId"='${m.riceChicken.id}'`);
    log(`  produced ${meal.produced}, distributed ${meal.distributed}, wasted ${meal.wasted}, remaining ${meal.remaining}; bulk ${JSON.stringify(rep.byDestination.map((r) => `${r.mode} ${r.dispatched}/${r.delivered}`))}`);
    eq(`${meal.produced}|${meal.remaining}`, `${sqlProduced}|${sqlRemaining}`, 'produced / remaining = SQL');
    eq(meal.produced, meal.distributed + meal.wasted + meal.remaining, 'MB-8');
    eq(meal.distributed, 10, 'distributed');
    const bulk = rep.byDestination.find((r) => r.mode === 'Bulk' && r.mealId === m.riceChicken.id);
    eq(`${bulk.dispatched}|${bulk.delivered}`, '10|10', 'bulk row');
    const exp = await R(`expiry?seasonId=${w.season}&withinHours=24`);
    const expired = exp.batches.filter((b) => b.isExpired).reduce((a, b) => a + b.remaining, 0);
    eq(expired, 850, 'the 600 + 250 batches have expired (6 h shelf life) with every serving left');
  });

  await s.proof('K10.7', 'RP-13 / RP-14 / dashboard: the request row (planned 1,000, produced 870); after close-short the meal row = the line; the dashboard = SQL', async () => {
    const req = (await R(`production-requests?seasonId=${w.season}`))[0];
    eq(`${req.plannedServings}|${req.producedServings}|${req.overUnder}|${req.lines.length}`, '1000|870|-130|1', 'request row');
    await api('POST', `/api/kitchen/production-lines/${lineId}/close-short`, admin, { reason: 'KPROOF اكتفاء', dispositions: [{ itemId: w.items.chicken, action: 'Retain', targetWarehouseId: null }] });
    const c = await card();
    const meal = (await R(`cost-per-serving?seasonId=${w.season}`)).find((r) => r.mealId === m.riceChicken.id);
    log(`  cost per serving ${meal.min} / ${meal.average} / ${meal.max} vs estimate ${meal.estimate} over ${meal.lines} line(s), ${meal.servings} servings`);
    eq(`${meal.lines}|${meal.servings}|${n(meal.average, 4)}`, `1|870|${n(c.cost.actualPerServing, 4)}`, 'RP-14 = the closed line');
    const dash = await api('GET', `/api/kitchen/reports/dashboard?kitchenId=${w.kitchenId}`, admin);
    const sqlProduced = sql1(`select sum("ProducedServings") from kit."ProductionLines" where "SeasonId"='${w.season}'`);
    log(`  dashboard: produced ${dash.producedThisSeason}, planned ${dash.plannedThisSeason}, missed ${dash.missedThisSeason}, on hand ${dash.servingsOnHand}, expired on hand ${dash.expiredServingsOnHand}`);
    eq(`${dash.producedThisSeason}|${dash.missedThisSeason}|${dash.servingsOnHand}`, `${sqlProduced}|400|10`, 'dashboard');
  });

  await s.proof('K10.8', 'cost visibility: a Cook staffed on the kitchen reads the reports with every money field null', async () => {
    const cook = await roleOnlyUser(admin, 'Cook', 'kv2cook');
    if (!(await api('GET', `/api/kitchens/${w.kitchenId}/staff`, admin)).some((x) => x.employeeId === cook.id)) {
      await api('POST', `/api/kitchens/${w.kitchenId}/staff`, admin, { employeeId: cook.id }, [204]);
    }
    const token = await userToken(admin, cook);
    const row = (await api('GET', `/api/kitchen/reports/production-cost?seasonId=${w.season}`, token)).find((r) => r.lineId === lineId);
    const season = await api('GET', `/api/kitchen/reports/season/${w.season}`, token);
    const tr = (await api('GET', `/api/kitchen/reports/transfers?seasonId=${w.season}`, token))[0];
    log(`  cook: produced ${row.producedServings}, actual ${row.actualCost}, season cost ${season.production.cost}, transit value ${tr.transitLossValue}`);
    eq(`${row.producedServings}|${row.actualCost}|${row.actualPerServing}|${season.production.cost}|${tr.transitLossValue}`, '870|null|null|null|null', 'redacted');
  });

  await s.proof('K10.9', 'close with carry-over: the store stock is no blocker, D7 runs final (a plan ending yesterday → Closed, missed 300), the season report is frozen, the kitchen and its store stay active', async () => {
    const w2 = await world(admin);
    const m2 = await acceptanceMeals(admin, w2);
    const p = (await api('POST', '/api/kitchen/operational-plans', admin, {
      seasonId: w2.season, mealId: m2.lentilSoup.id, nameAr: 'KPROOF خطة 300', plannedQty: 300, fromDate: addDays(-4), toDate: addDays(-1), description: null,
    })).id;
    await api('POST', `/api/kitchen/operational-plans/${p}/approve`, admin, {});
    const without = await api('GET', `/api/kitchen/seasons/${w2.season}/close-check`, admin);
    const withCarry = await api('GET', `/api/kitchen/seasons/${w2.season}/close-check?carryOver=true`, admin);
    log(`  blockers ${without.blockers.length} (${[...new Set(without.blockers.map((b) => b.kind))].join(',')}) → ${withCarry.blockers.length} with carry-over`);
    eq(`${without.blockers.every((b) => b.kind === 'KitchenStoreStock')}|${withCarry.canClose}`, 'true|true', 'only the store stock blocks, carry-over clears it');
    const next = (await api('POST', '/api/kitchen/seasons', admin, { nameAr: `KPROOF موسم تالٍ ${w2.t}`, kitchenId: w2.kitchenId, startDate: addDays(121), endDate: addDays(200) })).id;
    await api('POST', `/api/kitchen/seasons/${w2.season}/close`, admin, { notes: 'KPROOF', carryOverToSeasonId: w2.season }, [409]);
    await api('POST', `/api/kitchen/seasons/${w2.season}/close`, admin, { notes: 'KPROOF', carryOverToSeasonId: next }, [204]);
    const rep = await R(`season/${w2.season}`);
    const plan = (await api('GET', `/api/kitchen/operational-plans/${p}`, admin)).plan;
    const kitchenActive = sql1(`select "IsActive" from kit."Kitchens" where "Id"='${w2.kitchenId}'`);
    const storeActive = sql1(`select "IsActive" from inv."Warehouses" where "Id"='${w2.store}'`);
    log(`  season ${rep.status}, frozen ${rep.frozen}, missed ${rep.planning.missed}, carry-over ${rep.carryOverToSeasonId === next}; plan ${plan.status}; kitchen active ${kitchenActive}, store active ${storeActive}`);
    eq(`${rep.status}|${rep.frozen}|${rep.planning.missed}|${rep.carryOverToSeasonId}|${plan.status}|${plan.figures.missed}`, `Closed|true|300|${next}|Closed|300`, 'frozen season report');
    eq(`${kitchenActive}|${storeActive}`, 't|t', 'kitchen and store stay active');
    eq(sql1(`select count(*) from kit."SeasonReportSnapshots" where "SeasonId"='${w2.season}' and "Section"='Summary'`), '1', 'one snapshot');
  });

  return s.results;
}
