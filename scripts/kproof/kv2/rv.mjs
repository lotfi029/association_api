// KV2-RV (Kitchen): proofs for the second full review's Kitchen fixes. Each was first run against the unfixed API.
//   node scripts/kproof/kv2/run.mjs rv
import { suite, userToken } from '../proofs/lib.mjs';
import { roleOnlyUser, supplier } from '../inv3/inv3lib.mjs';
import { acceptanceMeals, addDays, api, kitchenApproveAndSend, eq, expectError, log, ok, sql1, previewToken, world } from './kv2lib.mjs';

const n = (x) => Number(x).toFixed(3);
const hoursAgo = (h) => new Date(Date.now() - h * 3600_000).toISOString();
const waitFor = async (fn, what, seconds = 30) => {
  for (let i = 0; i < seconds * 2; i++) {
    const v = await fn();
    if (v) return v;
    await new Promise((r) => setTimeout(r, 500));
  }
  throw new Error(`timed out waiting for ${what}`);
};

export default async function rv(admin) {
  const s = suite('kv2-rv');
  const w = await world(admin);
  const m = await acceptanceMeals(admin, w);
  const soupLine = async (servings) => {
    const q = (await api('POST', '/api/kitchen/production-requests', admin, {
      kitchenId: w.kitchenId, seasonId: null, sponsorSupplierId: null, requestedOn: null, periodFrom: null, periodTo: null, responsibleEmployeeId: null, notes: 'KPROOF KV2-RV',
      lines: [{ mealId: m.lentilSoup.id, servings, plannedDate: addDays(0), sponsorSupplierId: null, operationalPlanId: null, recipeVersionId: null }],
    })).id;
    await api('POST', `/api/kitchen/production-requests/${q}/approve?supply=false`, admin, {});
    return (await api('GET', `/api/kitchen/production-requests/${q}`, admin)).lines[0].id;
  };
  // KD-8: a user request only buys what the kitchen store lacks; the main-warehouse transfer these proofs need is the dev
  // fixture. With purchase, the purchase-only request follows; its transfer is the fixture's.
  const request = async (lineId, purchase = false) => {
    const tr = await api('POST', '/api/kitchen/dev/line-transfer', admin, { lineId, sourceWarehouseId: w.main });
    if (!purchase) return tr;
    const mr = await api('POST', `/api/kitchen/production-lines/${lineId}/request-materials`, admin, { requestedDeliveryDate: null, notes: null });
    return { ...mr, transferDocumentId: tr.transferDocumentId };
  };
  const lentils = (d) => d.ingredients.find((i) => i.itemId === w.items.lentils);
  let shortLine;

  await s.proof('RV2.1', 'a transfer received short is not "on its way" any more - the line can ask for the missing 2 kg again', async () => {
    shortLine = await soupLine(100);
    const mr = await request(shortLine);
    await api('POST', `/api/inventory/stock-transfers/${mr.transferDocumentId}/dispatch`, admin, {});
    const doc = await api('GET', `/api/inventory/documents/${mr.transferDocumentId}`, admin);
    const lentilLine = doc.lines.find((l) => l.itemId === w.items.lentils).id;
    await api('POST', `/api/kitchen/transfers/${mr.transferDocumentId}/receive`, admin, { lines: [{ documentLineId: lentilLine, receivedQty: 6 }], shortfallReason: 'KPROOF تلف' });
    const again = await request(shortLine);
    log(`  second request ${again.number}: ${again.lines.map((l) => `${l.transferQty}`).join(', ')}`);
    eq(again.lines.map((l) => n(l.transferQty)).join(','), '2.000', 'the 2 kg lost in transit is requested again');
  });

  await s.proof('RV2.2', 'servings stay bounded by the line\'s materials when actual quantities are given (Run.ExceedsMaxProducible)', async () => {
    const p = await api('GET', `/api/kitchen/production-lines/${shortLine}/run-preview?servings=100`, admin);
    log(`  max producible ${p.maxProducible}`);
    await expectError('POST', '/api/kitchen/production-runs', admin, {
      lineId: shortLine, runDate: null, startAtUtc: hoursAgo(3), endAtUtc: hoursAgo(2), servings: p.maxProducible + 20,
      ingredients: [{ itemId: w.items.lentils, consumed: 1, wasted: 0, varianceReason: 'KPROOF' }, { itemId: w.items.onion, consumed: 0.5, wasted: 0, varianceReason: 'KPROOF' }, { itemId: w.items.oil, consumed: 0.2, wasted: 0, varianceReason: 'KPROOF' }], notes: null,
    }, 409, 'Run.ExceedsMaxProducible');
  });

  await s.proof('RV2.3', 'a line cancelled while its transfer is on the way doesn\'t keep what arrives - it is released to shared stock', async () => {
    const line = await soupLine(50);
    const mr = await request(line);
    await api('POST', `/api/inventory/stock-transfers/${mr.transferDocumentId}/dispatch`, admin, {});
    await api('POST', `/api/kitchen/production-lines/${line}/cancel`, admin, { reason: 'KPROOF ألغي' });
    await api('POST', `/api/kitchen/transfers/${mr.transferDocumentId}/receive`, admin, { lines: null, shortfallReason: null });
    const d = await api('GET', `/api/kitchen/production-lines/${line}`, admin);
    log(`  cancelled line lentils received ${lentils(d).received} retained ${lentils(d).retained}`);
    eq(`${d.line.status}|${n(lentils(d).received)}|${n(lentils(d).retained)}`, 'Cancelled|4.000|0.000', 'received but not retained');
  });

  let poRequest;
  await s.proof('RV2.4', 'a material request whose purchase order was sent can\'t be cancelled (Request.PurchaseLive)', async () => {
    const vendor = await supplier(admin, true);
    const line = (await api('POST', '/api/kitchen/production-requests', admin, {
      kitchenId: w.kitchenId, seasonId: null, sponsorSupplierId: null, requestedOn: null, periodFrom: null, periodTo: null, responsibleEmployeeId: null, notes: 'KPROOF KV2-RV',
      lines: [{ mealId: m.riceChicken.id, servings: 4000, plannedDate: addDays(0), sponsorSupplierId: null, operationalPlanId: null, recipeVersionId: null }],
    })).id;
    await api('POST', `/api/kitchen/production-requests/${line}/approve?supply=false`, admin, {});
    const lineId = (await api('GET', `/api/kitchen/production-requests/${line}`, admin)).lines[0].id;
    const mr = await request(lineId, true);
    poRequest = { mr, lineId };
    ok(mr.purchaseOrderId, 'a purchase is part of the request');
    await waitFor(async () => (await fetch(`${process.env.AMS_API_URL ?? 'http://localhost:5280'}/api/inventory/purchase-orders/${mr.purchaseOrderId}`, { headers: { Authorization: `Bearer ${admin}` } })).status === 200, 'the kitchen PO');
    await api('PUT', `/api/inventory/purchase-orders/${mr.purchaseOrderId}`, admin, { warehouseId: w.store, supplierId: vendor, notes: 'KPROOF KV2-RV' }, [200, 204]);
    await kitchenApproveAndSend(admin, mr.purchaseOrderId);
    await expectError('POST', `/api/kitchen/material-requests/${mr.id}/cancel`, admin, { reason: 'KPROOF' }, 409, 'Request.PurchaseLive');
    eq((await api('GET', `/api/kitchen/material-requests/${mr.id}`, admin)).status === 'Cancelled', false, 'request kept');
  });

  await s.proof('RV2.9', 'with the purchase still open, a transfer received short stops counting as on its way - the missing chicken is asked for again', async () => {
    const { mr, lineId } = poRequest;
    await api('POST', `/api/inventory/stock-transfers/${mr.transferDocumentId}/dispatch`, admin, {});
    const doc = await api('GET', `/api/inventory/documents/${mr.transferDocumentId}`, admin);
    const chicken = doc.lines.find((l) => l.itemId === w.items.chicken);
    await api('POST', `/api/kitchen/transfers/${mr.transferDocumentId}/receive`, admin, { lines: [{ documentLineId: chicken.id, receivedQty: Number(chicken.qty) - 10 }], shortfallReason: 'KPROOF تلف' });
    ok((await api('GET', `/api/kitchen/material-requests/${mr.id}`, admin)).status !== 'Fulfilled', 'the purchase is still open');
    const again = await api('POST', `/api/kitchen/production-lines/${lineId}/request-materials`, admin, { requestedDeliveryDate: null, notes: null });
    const c = again.lines.find((l) => l.itemId === w.items.chicken);
    log(`  second request ${again.number}: chicken transfer ${c?.transferQty} purchase ${c?.purchaseQty}`);
    eq(n(Number(c.transferQty) + Number(c.purchaseQty)), '10.000', 'the 10 kg lost in transit is requested again');
  });

  await s.proof('RV2.5', 'a delivery naming the same line twice is refused (400)', async () => {
    const id = sql1('select gen_random_uuid()');
    const line = sql1('select gen_random_uuid()');
    await expectError('POST', `/api/kitchen/meal-distributions/${id}/deliver`, admin, { actualDate: null, receiverName: null, lines: [{ lineId: line, delivered: 1 }, { lineId: line, delivered: 1 }], shortfallReason: null }, 400);
  });

  await s.proof('RV2.6', 'after a short delivery the meal ledger still equals the batch\'s remaining servings', async () => {
    const line = await soupLine(30);
    const mr = await request(line);
    await api('POST', `/api/inventory/stock-transfers/${mr.transferDocumentId}/dispatch`, admin, {});
    await api('POST', `/api/kitchen/transfers/${mr.transferDocumentId}/receive`, admin, { lines: null, shortfallReason: null });
    const batch = (await api('POST', '/api/kitchen/production-runs', admin, { lineId: line, runDate: null, startAtUtc: hoursAgo(2), endAtUtc: hoursAgo(1), servings: 30, ingredients: null, notes: null })).batchId;
    const d = (await api('POST', '/api/kitchen/meal-distributions', admin, {
      kitchenId: w.kitchenId, seasonId: null, mode: 'Bulk', method: 'Direct', destinationId: null, recipientNote: 'KPROOF', plannedDate: addDays(0),
      lines: [{ mealId: m.lentilSoup.id, familyId: null, quantity: 10, overrideBatchId: batch }],
    })).id;
    await api('POST', `/api/kitchen/meal-distributions/${d}/approve`, admin, {});
    await api('POST', `/api/kitchen/meal-distributions/${d}/dispatch`, admin, {});
    const dl = (await api('GET', `/api/kitchen/meal-distributions/${d}`, admin)).lines[0].id;
    await api('POST', `/api/kitchen/meal-distributions/${d}/deliver`, admin, { actualDate: null, receiverName: 'KPROOF', lines: [{ lineId: dl, delivered: 7 }], shortfallReason: 'KPROOF انسكب' });
    const b = await api('GET', `/api/kitchen/meal-batches/${batch}`, admin);
    const ledger = sql1(`select sum("Quantity")::int from kit."MealTransactions" where "MealBatchId"='${batch}'`);
    log(`  batch produced ${b.produced} distributed ${b.distributed} wasted ${b.wasted} remaining ${b.remaining}; Σ ledger ${ledger}`);
    eq(ledger, String(b.remaining), 'Σ ledger = remaining');
  });

  await s.proof('RV2.7', 'a Cook (no Kitchen.Costing.View) sees no money on the kitchen\'s transfers', async () => {
    const cook = await roleOnlyUser(admin, 'Cook', 'kv2cook');
    if (!(await api('GET', `/api/kitchens/${w.kitchenId}/staff`, admin)).some((x) => x.employeeId === cook.id)) {
      await api('POST', `/api/kitchens/${w.kitchenId}/staff`, admin, { employeeId: cook.id }, [204]);
    }
    const token = await userToken(admin, cook);
    const rows = await api('GET', `/api/kitchen/transfers?kitchenId=${w.kitchenId}`, token);
    const lines = rows.flatMap((r) => r.lines);
    log(`  ${rows.length} transfers, ${lines.length} lines; rates ${[...new Set(lines.map((l) => l.rate))].join(',')}; loss values ${[...new Set(lines.map((l) => l.transitLossValue))].join(',')}`);
    ok(lines.length > 0, 'the Cook reads lines');
    ok(lines.every((l) => l.rate === null && l.transitLossValue === null), 'no money');
  });

  await s.proof('RV2.8', 'deleting a line that returned stock at close-out undoes the return before the transfer that brought the stock in', async () => {
    const line = await soupLine(100);
    const mr = await request(line);
    await api('POST', `/api/inventory/stock-transfers/${mr.transferDocumentId}/dispatch`, admin, {});
    await api('POST', `/api/kitchen/transfers/${mr.transferDocumentId}/receive`, admin, { lines: null, shortfallReason: null });
    await api('POST', '/api/kitchen/production-runs', admin, {
      lineId: line, runDate: null, startAtUtc: hoursAgo(5), endAtUtc: hoursAgo(4), servings: 100,
      ingredients: [{ itemId: w.items.lentils, consumed: 7.5, wasted: 0, varianceReason: null }], notes: null,
    });
    await api('POST', `/api/kitchen/production-lines/${line}/close-out`, admin, { dispositions: [{ itemId: w.items.lentils, action: 'Return', targetWarehouseId: w.main }] });
    const r = await api('DELETE', `/api/kitchen/production-lines/${line}`, admin, { reason: 'KPROOF حذف', cascade: true, token: await previewToken(admin, `/api/kitchen/production-lines/${line}`) });
    log(`  deleted ${r.number}: ${r.cancelledDocuments} V3 document(s) cancelled`);
    eq(sql1(`select count(*) from kit."ProductionLines" where "Id"='${line}'`), '0', 'line gone');
  });

  return s.results;
}
