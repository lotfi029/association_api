// KV2-K6 proofs - requests, lines, supply: the prototype's KPQ-0002 story (1,500 servings of «أرز بالدجاج», the store holds
// rice 80 / oil 30 / onion 100 and no chicken; a main warehouse holds 300 kg chicken → transfer 300 + purchase 75; receive 295
// with a reason (transit loss 5 × 120); the PO is created through the outbox and received → the line gets it), the frozen
// estimate (6.35 / serving: KD-8 prices from the kitchen store only), readiness, the Finance draft of the purchase receipt, the store view and extras on lines.
import { suite } from '../proofs/lib.mjs';
import { supplier } from '../inv3/inv3lib.mjs';
import { acceptanceMeals, addDays, api, kitchenApproveAndSend, eq, expectError, log, ok, opening, sql1, today, v3, world } from './kv2lib.mjs';

const waitFor = async (fn, what, seconds = 30) => {
  for (let i = 0; i < seconds * 2; i++) {
    const v = await fn();
    if (v) return v;
    await new Promise((r) => setTimeout(r, 500));
  }
  throw new Error(`timed out waiting for ${what}`);
};
const n = (x) => Number(x).toFixed(3);

export default async function k6(admin) {
  const s = suite('kv2-k6');
  const w = await world(admin);
  const m = await acceptanceMeals(admin, w);
  const main2 = (await api('POST', '/api/inventory/warehouses', admin, {
    code: `KV2C-${w.t}`, nameAr: `KPROOF مخزن الدجاج KV2 ${w.t}`, warehouseType: 'Main', address: null, notes: 'KPROOF KV2', kitchenId: null,
  })).id;
  await opening(admin, main2, [[w.items.rice, 500, 30], [w.items.chicken, 300, 120]]);
  let requestId;
  let lineId;
  let mr;
  let tr;

  const line = async () => api('GET', `/api/kitchen/production-lines/${lineId}`, admin);
  const ing = (d, item) => d.ingredients.find((i) => i.itemId === item);

  await s.proof('K6.1', 'request KPQ_ + line KPO_ (season = the kitchen\'s Active one, meal plan auto-created); the line\'s plan link is optional', async () => {
    requestId = (await api('POST', '/api/kitchen/production-requests', admin, {
      kitchenId: w.kitchenId, seasonId: null, sponsorSupplierId: null, requestedOn: null, periodFrom: null, periodTo: null, responsibleEmployeeId: null, notes: 'KPROOF KV2',
      lines: [{ mealId: m.riceChicken.id, servings: 1500, plannedDate: addDays(3), sponsorSupplierId: null, operationalPlanId: null, recipeVersionId: null }],
    })).id;
    const d = await api('GET', `/api/kitchen/production-requests/${requestId}`, admin);
    lineId = d.lines[0].id;
    log(`  ${d.request.number} ${d.request.status} season ${d.request.seasonNameAr}; ${d.lines[0].number} ${d.lines[0].status} ${d.lines[0].plannedServings} meal plan ${d.lines[0].mealPlanId}`);
    ok(/^KPQ_\d{6}$/.test(d.request.number) && /^KPO_\d{6}$/.test(d.lines[0].number), 'numbers');
    eq(`${d.request.seasonId}|${d.request.status}|${d.lines[0].status}|${d.lines[0].operationalPlanId}`, `${w.season}|Draft|Draft|null`, 'request');
    eq(sql1(`select "IsAuto" from kit."SeasonMealPlans" where "Id"='${d.lines[0].mealPlanId}'`), 't', 'meal plan auto-created (MP-2)');
  });

  await s.proof('K6.2', 'approve (PQ-7): ingredients copied per serving, recipe version frozen, estimate frozen at the kitchen store own rates = 9,525.00 / 6.35 per serving (KD-8: chicken is not in the store yet and has no estimate, so it is unpriced - the chicken warehouse 120 is never used)', async () => {
    const plans = await api('POST', `/api/kitchen/production-requests/${requestId}/approve?supply=false`, admin, {});
    const d = await line();
    log(`  ${d.line.number} ${d.line.status} est ${d.line.estCost} / ${d.line.estPerServing}; ingredients ${d.ingredients.map((i) => `${i.itemNameAr} ${i.plannedPerServing}×1500=${i.plannedTotal}`).join(', ')}`);
    eq(`${d.line.estCost}|${d.line.estPerServing}`, '9525|6.35', 'estimate (rice 225×30 + oil 30×70 + onion 45×15; chicken unpriced)');
    eq(`${n(ing(d, w.items.chicken).plannedTotal)}|${n(ing(d, w.items.rice).plannedTotal)}|${n(ing(d, w.items.oil).plannedTotal)}|${n(ing(d, w.items.onion).plannedTotal)}`,
      '375.000|225.000|30.000|45.000', 'requirements');
    eq(d.line.status, 'AwaitingMaterials', 'not covered by the store (no chicken)');
    eq(sql1(`select "IsFrozen" from kit."RecipeVersions" where "Id"='${m.riceChicken.version}'`), 't', 'version frozen (RC-4)');
    ok(plans.length === 1, 'the approve answers the supply plan');
    await expectError('POST', `/api/kitchen/production-requests/${requestId}/approve?supply=false`, admin, {}, 409, 'ProductionRequest.NoLines');
  });

  await s.proof('K6.3', 'supply plan (KD-8: the kitchen store only, the rest is bought): chicken 0 store + 375 buy; rice 80 store + 145 buy; oil and onion from the store; no main warehouse', async () => {
    const p = await api('GET', `/api/kitchen/production-lines/${lineId}/supply-plan?sourceWarehouseId=${main2}`, admin);
    const it = (i) => p.items.find((x) => x.itemId === i);
    const show = (i) => `${n(it(i).fromStore)}/${n(it(i).fromMain)}/${n(it(i).purchase)}`;
    log(`  chicken ${show(w.items.chicken)} rice ${show(w.items.rice)} oil ${show(w.items.oil)} onion ${show(w.items.onion)} (store/main/buy)`);
    eq(show(w.items.chicken), '0.000/0.000/375.000', 'chicken');
    eq(show(w.items.rice), '80.000/0.000/145.000', 'rice');
    eq(show(w.items.oil), '30.000/0.000/0.000', 'oil');
    eq(show(w.items.onion), '45.000/0.000/0.000', 'onion');
    eq(p.items.map((i) => i.warehouses.length).join(','), '0,0,0,0', 'no main warehouse is offered (KD-8)');
    eq(it(w.items.chicken).rate, null, 'no chicken in the store: no average (never the chicken warehouse\'s 120)');
  });

  await s.proof('K6.4', 'a main-warehouse transfer (the dev fixture: chicken 300, rice 145 from the chicken warehouse) + request materials: a purchase-only KMR_ from the store for the 75 chicken still missing; line AwaitingPurchase; asking again finds nothing', async () => {
    tr = await api('POST', '/api/kitchen/dev/line-transfer', admin, { lineId, sourceWarehouseId: main2 });
    log(`  ${tr.number} ${tr.status}: transfer ${tr.transferDocumentNumber} ${tr.transferStatus}; lines ${tr.lines.map((l) => `${l.itemNameAr} T${l.transferQty}`).join(', ')}`);
    eq(tr.lines.map((l) => `${n(l.transferQty)}/${n(l.purchaseQty)}`).sort().join(' '), ['145.000/0.000', '300.000/0.000'].sort().join(' '), 'transfer lines');
    eq(sql1(`select "KitchenLineId"::text from inv."StockDocuments" where "Id"='${tr.transferDocumentId}'`), lineId, 'the ST carries the line (V2)');
    mr = await api('POST', `/api/kitchen/production-lines/${lineId}/request-materials`, admin, { sourceWarehouseId: main2, purchase: false, requestedDeliveryDate: addDays(2), notes: null });
    log(`  ${mr.number} ${mr.status}: transfer ${mr.transferDocumentNumber ?? '-'}; PO ${mr.purchaseOrderId} delivery ${mr.requestedDeliveryDate}; lines ${mr.lines.map((l) => `${l.itemNameAr} T${l.transferQty} P${l.purchaseQty}`).join(', ')}`);
    ok(/^KMR_\d{6}$/.test(mr.number), 'KMR number');
    eq(`${mr.status}|${mr.transferDocumentId}|${mr.sourceWarehouseId}|${mr.requestedDeliveryDate}`, `Submitted|null|${w.store}|${addDays(2)}`, 'purchase only, from the store, whatever warehouse or purchase flag was sent (KD-8)');
    eq(mr.lines.map((l) => `${n(l.transferQty)}/${n(l.purchaseQty)}`).join(' '), '0.000/75.000', 'only what is still missing');
    eq((await line()).line.status, 'AwaitingPurchase', 'line status');
    await expectError('POST', `/api/kitchen/production-lines/${lineId}/request-materials`, admin, { sourceWarehouseId: null, purchase: true, requestedDeliveryDate: null, notes: null }, 409, 'Supply.NothingToRequest');
  });

  await s.proof('K6.5', 'V3: Inventory created the Draft PO from the outbox (Source KitchenLine, ExternalRef = the line, 75 chicken, no estimate (KD-8), requested date)', async () => {
    const po = await waitFor(async () => {
      const r = await fetch(`${process.env.AMS_API_URL ?? 'http://localhost:5280'}/api/inventory/purchase-orders/${mr.purchaseOrderId}`, { headers: { Authorization: `Bearer ${admin}` } });
      return r.status === 200 ? r.json() : null;
    }, 'the kitchen PO');
    log(`  ${po.number} ${po.status} ${po.source} line ${po.kitchenLineNumber} delivery ${po.requestedDeliveryDate}; ${po.lines.map((l) => `${l.quantity} @ ${l.estimatedUnitCost}`).join(', ')}`);
    eq(`${po.status}|${po.source}|${po.kitchenLineId}|${po.warehouseId}|${po.requestedDeliveryDate}`, `Draft|KitchenLine|${lineId}|${w.store}|${addDays(2)}`, 'PO');
    eq(`${n(po.lines[0].quantity)}|${po.lines[0].estimatedUnitCost}`, '75.000|null', 'PO line (KD-8: no store rate, no estimate)');
  });

  await s.proof('K6.6', 'SU-2: Inventory dispatches the ST; the kitchen receives 295 chicken of 300 (no reason → 400; with a reason ok); transit loss 5 × 120 = 600.00 (V5); the line received chicken 295, rice 145', async () => {
    await api('POST', `/api/inventory/stock-transfers/${tr.transferDocumentId}/dispatch`, admin, {});
    const doc = await api('GET', `/api/inventory/documents/${tr.transferDocumentId}`, admin);
    const chickenLine = doc.lines.find((l) => l.itemId === w.items.chicken).id;
    await expectError('POST', `/api/kitchen/transfers/${tr.transferDocumentId}/receive`, admin, { lines: [{ documentLineId: chickenLine, receivedQty: 295 }], shortfallReason: null }, 400);
    const r = await api('POST', `/api/kitchen/transfers/${tr.transferDocumentId}/receive`, admin, { lines: [{ documentLineId: chickenLine, receivedQty: 295 }], shortfallReason: 'KPROOF تلف في الطريق' });
    const c = r.lines.find((l) => l.itemId === w.items.chicken);
    log(`  received ${r.number}: chicken ${c.sentQty} → ${c.receivedQty} loss ${c.transitLossQty} = ${c.transitLossValue}`);
    eq(`${n(c.sentQty)}|${n(c.receivedQty)}|${n(c.transitLossQty)}|${c.transitLossValue}`, '300.000|295.000|5.000|600', 'transit loss');
    const d = await line();
    eq(`${n(ing(d, w.items.chicken).received)}|${n(ing(d, w.items.rice).received)}|${n(ing(d, w.items.chicken).retained)}`, '295.000|145.000|295.000', 'line received');
    eq((await api('GET', `/api/kitchen/material-requests/${tr.id}`, admin)).status, 'Fulfilled', 'the transfer request is fulfilled (received short, with a reason)');
    eq((await api('GET', `/api/kitchen/material-requests/${mr.id}`, admin)).status, 'Submitted', 'the purchase request is still open');
  });

  await s.proof('K6.7', 'SU-4/SU-5: the PO is sent and received (75 @ 125) → the outbox brings it to the line (Received 75 from the PR); Finance drafts the expense in the kitchen fund (F6)', async () => {
    const vendor = await supplier(admin, true);
    await api('PUT', `/api/inventory/purchase-orders/${mr.purchaseOrderId}`, admin, { warehouseId: w.store, supplierId: vendor, notes: 'KPROOF KV2' }, [200, 204]);
    await kitchenApproveAndSend(admin, mr.purchaseOrderId);
    const poLine = (await api('GET', `/api/inventory/purchase-orders/${mr.purchaseOrderId}`, admin)).lines[0].id;
    const pr = await api('POST', '/api/inventory/purchase-receipts', admin, {
      header: v3.header({ targetWarehouseId: w.store, receiptKind: 'Purchase', supplierId: vendor, purchaseOrderId: mr.purchaseOrderId }),
      lines: [v3.line(w.items.chicken, 75, { rate: 125, purchaseOrderLineId: poLine })],
    });
    await api('POST', `/api/inventory/purchase-receipts/${pr.id}/submit`, admin, {});
    const got = await waitFor(async () => {
      const d = await line();
      return Number(ing(d, w.items.chicken).received) === 370 ? d : null;
    }, 'the purchase on the line');
    const mv = got.movements.filter((x) => x.itemId === w.items.chicken && x.invDocumentId === pr.id);
    log(`  line chicken received ${ing(got, w.items.chicken).received}: ${mv.map((x) => `${x.kind} ${x.qty} = ${x.value} (${x.invDocumentNumber})`).join(', ')}; status ${got.line.status}`);
    eq(mv.map((x) => `${x.kind}|${n(x.qty)}|${x.value}`).join(','), 'Received|75.000|9375', 'one Received movement from the PR');
    eq(got.line.status, 'AwaitingMaterials', 'still 5 kg chicken short (the transit loss) and no open supply');
    eq((await api('GET', `/api/kitchen/material-requests/${mr.id}`, admin)).status, 'Fulfilled', 'request fulfilled');
    const draft = await waitFor(() => sql1(`select t."Status" || ' ' || t."Amount"::numeric(18,2) || ' ' || f."Kind" from fin."FinancialTransactions" t join fin."Funds" f on f."Id" = t."FundId" where t."SourceReceiptId"='${pr.id}'`), 'Finance draft');
    log(`  Finance draft: ${draft} (fund kind 2 = Kitchen)`);
    ok(draft.includes('9375.00') && draft.endsWith(' 2'), 'kitchen-fund expense draft');
  });

  await s.proof('K6.8', 'the store view (SU-6): chicken 370 attributed / 0 shared; rice 145 attributed (received for the line) + the store\'s own 80 shared; oil and onion shared', async () => {
    const v = await api('GET', `/api/kitchen/store?kitchenId=${w.kitchenId}`, admin);
    const it = (i) => v.items.find((x) => x.itemId === i);
    const show = (i) => `${n(it(i).qty)}/${n(it(i).attributed)}/${n(it(i).shared)}`;
    log(`  chicken ${show(w.items.chicken)} rice ${show(w.items.rice)} oil ${show(w.items.oil)} onion ${show(w.items.onion)} (qty/attributed/shared)`);
    eq(show(w.items.chicken), '370.000/370.000/0.000', 'chicken');
    eq(show(w.items.rice), '225.000/145.000/80.000', 'rice (received for the line + the store\'s own 80 still shared, SU-6)');
    eq(show(w.items.oil), '30.000/0.000/30.000', 'oil');
  });

  await s.proof('K6.9', 'extras on lines: 2 L oil (140 ≤ 300) auto-approved → an extra ingredient row; 10 kg chicken (1,200) waits; the requester can\'t approve it; cancel', async () => {
    const small = await api('POST', '/api/kitchen/extras', admin, { lineId, itemId: w.items.oil, quantity: 2, kind: 'RecipeIncrease', reasonCategory: 'RecipeShortfall', reasonText: 'KPROOF زيت إضافي', charge: 'Production' });
    const big = await api('POST', '/api/kitchen/extras', admin, { lineId, itemId: w.items.chicken, quantity: 10, kind: 'RecipeIncrease', reasonCategory: 'MoreBeneficiaries', reasonText: 'KPROOF دجاج إضافي', charge: 'Production' });
    log(`  ${small.number} ${small.status}; ${big.number} ${big.status}`);
    eq(`${small.status}|${big.status}`, 'Approved|PendingApproval', 'EX-3');
    const d = await line();
    const extraRow = d.ingredients.find((i) => i.isExtra);
    eq(`${extraRow.itemId === w.items.oil}|${n(extraRow.plannedTotal)}`, 'true|2.000', 'EX-4 extra ingredient');
    await expectError('POST', `/api/kitchen/extras/${big.id}/approve`, admin, { note: null }, 409, 'Extra.SelfApproval');
    await api('POST', `/api/kitchen/extras/${big.id}/cancel`, admin, { reason: 'KPROOF' });
    eq((await api('GET', `/api/kitchen/extras/${big.id}`, admin)).status, 'Cancelled', 'cancelled');
    const pv = await api('GET', `/api/kitchen/extras/preview?lineId=${lineId}&itemId=${w.items.chicken}&quantity=10`, admin);
    const value = Math.round(pv.unitValue * 10 * 100) / 100;
    log(`  preview: 10 chicken @ ${pv.unitValue} (stock-weighted V3 rate) = ${pv.value}; per serving ${pv.estPerServing} → ${pv.newPerServing}`);
    eq(`${pv.value}|${pv.approvalRequired}|${pv.newPerServing}`, `${value}|true|${Math.round(((9525 + value) / 1500) * 10000) / 10000}`, 'preview (9,525 + value) / 1,500');
  });

  await s.proof('K6.10', 'quick request (PQ-8) + plan link (PQ-3): a one-line request linked to an approved operational plan → approve → the plan goes InProgress; the 410 table no longer holds the production-request/extras routes', async () => {
    const plan = (await api('POST', '/api/kitchen/operational-plans', admin, {
      seasonId: w.season, mealId: m.lentilSoup.id, nameAr: 'KPROOF خطة شوربة', plannedQty: 500, fromDate: addDays(0), toDate: addDays(10), description: null,
    })).id;
    await api('POST', `/api/kitchen/operational-plans/${plan}/approve`, admin, {});
    const sug = await api('GET', `/api/kitchen/plan-suggestions?seasonId=${w.season}&mealId=${m.lentilSoup.id}&date=${addDays(2)}`, admin);
    eq(`${sug[0].id}|${sug[0].coversDate}`, `${plan}|true`, 'suggestion');
    const q = (await api('POST', '/api/kitchen/production-requests', admin, {
      kitchenId: w.kitchenId, seasonId: w.season, sponsorSupplierId: null, requestedOn: today(), periodFrom: null, periodTo: null, responsibleEmployeeId: null, notes: null,
      lines: [{ mealId: m.lentilSoup.id, servings: 200, plannedDate: addDays(2), sponsorSupplierId: null, operationalPlanId: plan, recipeVersionId: null }],
    })).id;
    await api('POST', `/api/kitchen/production-requests/${q}/approve?supply=false`, admin, {});
    eq((await api('GET', `/api/kitchen/operational-plans/${plan}`, admin)).plan.status, 'InProgress', 'plan started');
    const list = await api('GET', `/api/kitchen/production-requests?kitchenId=${w.kitchenId}`, admin);
    log(`  requests: ${list.map((r) => `${r.number} ${r.status} ${r.lineCount}`).join('; ')}`);
    eq(list.length, 2, 'two requests');
    const r = await fetch(`${process.env.AMS_API_URL ?? 'http://localhost:5280'}/api/kitchen/extras`, { headers: { Authorization: `Bearer ${admin}` } });
    eq(r.status, 200, '/api/kitchen/extras answers (not 410)');
  });

  return s.results;
}
