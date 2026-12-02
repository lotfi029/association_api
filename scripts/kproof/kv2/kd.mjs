// KD (the kitchen as an independent department): materials before approval, auto supply at approval, the two-step
// kitchen PO, receiving at the kitchen, price overrides + the cost sheet, the fund and the timeline.
//   node scripts/kproof/kv2/run.mjs kd
import { suite, userToken } from '../proofs/lib.mjs';
import { roleOnlyUser, supplier } from '../inv3/inv3lib.mjs';
import { waitFor } from '../proofs/lib.mjs';
import { grantPermission } from '../proofs/finlib.mjs';
import { acceptanceMeals, addDays, api, eq, expectError, log, ok, opening, sql1, world } from './kv2lib.mjs';

const near = (a, b) => Math.abs(Number(a) - Number(b)) < 0.001;
const n = (x) => Number(x).toFixed(3);
const BASE = process.env.AMS_API_URL ?? 'http://localhost:5280';

export async function kdRequest(admin, w, m, servings, note) {
  return (await api('POST', '/api/kitchen/production-requests', admin, {
    kitchenId: w.kitchenId, seasonId: null, sponsorSupplierId: null, requestedOn: null, periodFrom: null, periodTo: null, responsibleEmployeeId: null, notes: note,
    lines: [{ mealId: m.riceChicken.id, servings, plannedDate: addDays(1), sponsorSupplierId: null, operationalPlanId: null, recipeVersionId: null }],
  })).id;
}

export default async function kd(admin) {
  const s = suite('kv2-kd');
  const w = await world(admin);
  const m = await acceptanceMeals(admin, w);
  const i = w.items;
  // 4000 servings of rice + chicken: rice 600 (store 80, buy 520), chicken 1000 (buy 1000), oil 80 (store 30, buy 50),
  // onion 120 (store 100, buy 20). KD-7: only the kitchen's own store counts - the main warehouses never feed the plan.
  const q = await kdRequest(admin, w, m, 4000, 'KPROOF KD materials');

  await s.proof('KD.1', 'materials on a Draft request: the kitchen store first, the rest to buy (never a main warehouse); priced; money hidden from a Cook', async () => {
    const r = await api('GET', `/api/kitchen/production-requests/${q}/materials`, admin);
    const row = (id) => r.items.find((x) => x.itemId === id);
    for (const x of r.items) log(`  ${x.itemNameAr}: need ${x.needed} store ${x.fromStore} wh ${x.fromWarehouses} buy ${x.toBuy} @${x.unitPrice} (${x.priceSource})`);
    ok(r.hasDraftLines, 'draft lines counted');
    eq(r.storeWarehouseId, w.store, 'the kitchen store');
    const rice = row(i.rice), chicken = row(i.chicken), oil = row(i.oil), onion = row(i.onion);
    ok(near(rice.needed, 600) && near(rice.fromStore, 80) && near(rice.toBuy, 520), 'rice split');
    ok(near(chicken.needed, 1000) && near(chicken.fromStore, 0) && near(chicken.toBuy, 1000), 'chicken split');
    ok(near(oil.fromStore, 30) && near(oil.toBuy, 50), 'oil split');
    ok(near(onion.fromStore, 100) && near(onion.toBuy, 20), 'onion split');
    ok(r.items.every((x) => near(x.fromWarehouses, 0) && x.warehouses.length === 0), 'no main warehouse in the plan');
    eq(`${rice.priceSource} ${rice.unitPrice}`, 'Stock 30', 'stock rate');
    // KD-8: chicken sits only in a main warehouse (rate 120) - never the kitchen's price; no store rate, no E4 -> unpriced.
    eq(`${chicken.priceSource} ${chicken.unitPrice} ${chicken.toBuyValue}`, 'None null null', 'no main-warehouse price');
    ok(near(onion.toBuyValue, 20 * 15), 'value to buy');
    ok(near(r.totalValue, r.items.reduce((a, x) => a + Number(x.value ?? 0), 0)), 'total = sum of values');
    const cook = await roleOnlyUser(admin, 'Cook', 'kdcook');
    await api('POST', `/api/kitchens/${w.kitchenId}/staff`, admin, { employeeId: cook.id }, [204, 409]);
    const t = await userToken(admin, cook);
    const c = await api('GET', `/api/kitchen/production-requests/${q}/materials`, t);
    ok(c.totalValue === null && c.toBuyValue === null && c.items.every((x) => x.unitPrice === null && x.value === null && x.toBuyValue === null), 'Cook: no money');
    ok(near(c.items.find((x) => x.itemId === i.chicken).toBuy, 1000), 'Cook: quantities kept');
    const other = await roleOnlyUser(admin, 'Cook', 'kdcook2');
    const out = await fetch(`${process.env.AMS_API_URL ?? 'http://localhost:5280'}/api/kitchen/production-requests/${q}/materials`, { headers: { Authorization: `Bearer ${await userToken(admin, other)}` } });
    eq(out.status, 404, 'Cook of another kitchen');
  });

  // KD-2: a second main warehouse holds 300 chicken - never used (KD-7). Request 4600 rice-chicken (rice 690, chicken 1150,
  // oil 92, onion 138) and 1000 lentil soup (lentils 80, onion 20, oil 10). Store first (rice 80, oil 30, onion 100 to the
  // first line), the rest is bought: one purchase request per line (source = the store), one PO for the request.
  const wh2 = (await api('POST', '/api/inventory/warehouses', admin, {
    code: `KD2-${w.t}`, nameAr: `KPROOF مخزن ثان KD ${w.t}`, warehouseType: 'Main', address: null, notes: 'KPROOF KD', kitchenId: null,
  })).id;
  await opening(admin, wh2, [[i.chicken, 300, 120]]);
  const q2 = (await api('POST', '/api/kitchen/production-requests', admin, {
    kitchenId: w.kitchenId, seasonId: null, sponsorSupplierId: null, requestedOn: null, periodFrom: null, periodTo: null, responsibleEmployeeId: null, notes: 'KPROOF KD supply',
    lines: [
      { mealId: m.riceChicken.id, servings: 4600, plannedDate: addDays(3), sponsorSupplierId: null, operationalPlanId: null, recipeVersionId: null },
      { mealId: m.lentilSoup.id, servings: 1000, plannedDate: addDays(3), sponsorSupplierId: null, operationalPlanId: null, recipeVersionId: null },
    ],
  })).id;
  const reqLines = (await api('GET', `/api/kitchen/production-requests/${q2}`, admin)).lines;
  const l1 = reqLines.find((l) => l.mealId === m.riceChicken.id).id, l2 = reqLines.find((l) => l.mealId === m.lentilSoup.id).id;
  const kmrs = async () => [
    ...(await api('GET', `/api/kitchen/material-requests?lineId=${l1}`, admin)),
    ...(await api('GET', `/api/kitchen/material-requests?lineId=${l2}`, admin)),
  ];
  const row = (k, item) => k.lines.find((x) => x.itemId === item);
  let all;

  await s.proof('KD.2', 'approval buys what the kitchen store lacks: no transfer, one purchase request per line, one draft PO for the request delivered to the kitchen store', async () => {
    await api('POST', `/api/kitchen/production-requests/${q2}/approve`, admin, {});
    all = await kmrs();
    for (const k of all) log(`  ${k.number} line ${k.lineNumber} from ${k.sourceWarehouseId === w.store ? 'store' : k.sourceWarehouseId} ${k.status} ST ${k.transferDocumentNumber ?? '-'} PO ${k.purchaseOrderId ? 'yes' : '-'}: ${k.lines.map((x) => `${n(x.transferQty)}+${n(x.purchaseQty)}`).join(', ')}`);
    eq(all.length, 2, 'one purchase request per line');
    ok(all.every((k) => k.status === 'Submitted' && k.sourceWarehouseId === w.store && !k.transferDocumentId), 'submitted, from the store, no transfer');
    const r1 = all.find((k) => k.lineId === l1), r2 = all.find((k) => k.lineId === l2);
    eq(`${n(row(r1, i.rice).purchaseQty)}|${n(row(r1, i.chicken).purchaseQty)}|${n(row(r1, i.oil).purchaseQty)}|${n(row(r1, i.onion).purchaseQty)}`,
      '610.000|1150.000|62.000|38.000', 'line 1 to buy');
    eq(`${n(row(r2, i.lentils).purchaseQty)}|${n(row(r2, i.onion).purchaseQty)}|${n(row(r2, i.oil).purchaseQty)}`, '80.000|20.000|10.000', 'line 2 to buy');
    ok(all.every((k) => k.lines.every((x) => near(x.transferQty, 0))), 'nothing transferred');
    ok(r1.purchaseOrderId && r1.purchaseOrderId === r2.purchaseOrderId, 'one PO shared by both lines');
    const po = await waitFor(async () => {
      const r = await fetch(`${BASE}/api/inventory/purchase-orders/${r1.purchaseOrderId}`, { headers: { Authorization: `Bearer ${admin}` } });
      return r.status === 200 ? r.json() : null;
    }, 'the request PO');
    log(`  ${po.number} ${po.status} ${po.source} → store; ${po.lines.map((l) => `${n(l.quantity)} @ ${l.estimatedUnitCost}`).join(', ')}`);
    eq(`${po.status}|${po.source}|${po.warehouseId}|${po.lines.length}`, `Draft|KitchenRequest|${w.store}|5`, 'one draft PO for the request');
    const qty = (item) => n(po.lines.find((l) => l.productId === item)?.quantity ?? 0);
    eq(`${qty(i.rice)}|${qty(i.chicken)}|${qty(i.oil)}|${qty(i.onion)}|${qty(i.lentils)}`, '610.000|1150.000|72.000|58.000|80.000', 'PO quantities summed per item');
    eq(n(sql1(`select coalesce(sum("ActualQty"),0) from inv."StockBalances" where "WarehouseId"='${wh2}' and "ItemId"='${i.chicken}'`)), '300.000', 'the second warehouse is untouched');
    const again = await api('GET', `/api/kitchen/production-requests/${q2}/materials`, admin);
    ok(again.items.every((x) => near(x.fromWarehouses, 0) && near(x.toBuy, 0)), 'nothing left to request after approval');
  });

  await s.proof('KD.2b', '?supply=false approves with no supply', async () => {
    const q3 = await kdRequest(admin, w, m, 10, 'KPROOF KD no supply');
    await api('POST', `/api/kitchen/production-requests/${q3}/approve?supply=false`, admin, {});
    const line3 = (await api('GET', `/api/kitchen/production-requests/${q3}`, admin)).lines[0].id;
    eq((await api('GET', `/api/kitchen/material-requests?lineId=${line3}`, admin)).length, 0, 'no supply when asked not to');
  });

  let kd3 = null;
  let kd4 = null;
  await s.proof('KD.3', 'the kitchen PO takes two approvals: the kitchen (with a vendor), then finance by another person; a manual PO keeps one step', async () => {
    const poId = all.find((k) => k.lineId === l1).purchaseOrderId;
    const vendor = await supplier(admin, true);
    const fm = await roleOnlyUser(admin, 'FinanceManager', 'kdfm');
    const fmT = await userToken(admin, fm);
    const km = await roleOnlyUser(admin, 'KitchenManager', 'kdkm');
    await api('POST', `/api/kitchens/${w.kitchenId}/staff`, admin, { employeeId: km.id }, [204, 409]);
    const kmT = await userToken(admin, km);
    await expectError('PUT', `/api/inventory/purchase-orders/${poId}/send`, fmT, {}, 409, 'PurchaseOrder.KitchenApprovalRequired');
    const draft = await api('GET', `/api/inventory/purchase-orders/${poId}`, kmT);
    if (!draft.supplierId) await expectError('POST', `/api/inventory/purchase-orders/${poId}/kitchen-approve`, kmT, { supplierId: null, lines: null }, 409, 'PurchaseOrder.VendorRequired');
    await api('POST', `/api/inventory/purchase-orders/${poId}/kitchen-approve`, kmT,
      { supplierId: vendor, lines: [{ lineId: draft.lines[0].id, estimatedUnitCost: 118 }] }, [200, 204]);
    const ka = await api('GET', `/api/inventory/purchase-orders/${poId}`, admin);
    log(`  ${ka.number} ${ka.status} by ${ka.kitchenApprovedByEmployeeId} request ${ka.kitchenRequestNumber}; estimate ${ka.lines[0].estimatedUnitCost}`);
    eq(`${ka.status}|${ka.supplierId}|${ka.kitchenApprovedByEmployeeId}|${ka.lines[0].estimatedUnitCost}`, `KitchenApproved|${vendor}|${km.id}|118`, 'kitchen approved');
    ok(ka.kitchenRequestId === q2 && ka.kitchenRequestNumber, 'the production request is named');
    const kmSend = await fetch(`${BASE}/api/inventory/purchase-orders/${poId}/send`, { method: 'PUT', headers: { Authorization: `Bearer ${kmT}` } });
    eq(kmSend.status, 403, 'the kitchen manager has no finance approval');
    const fmList = await api('GET', '/api/inventory/purchase-orders', fmT);
    ok(fmList.some((p) => p.id === poId), 'finance sees the kitchen PO');
    await api('PUT', `/api/inventory/purchase-orders/${poId}/send`, fmT, {}, [200, 204]);
    const sent = await api('GET', `/api/inventory/purchase-orders/${poId}`, admin);
    eq(`${sent.status}|${sent.sentByEmployeeId}`, `Sent|${fm.id}`, 'finance approved = sent');
    kd3 = { poId, kmT, vendor };
    // The same person can't give both approvals (another request's PO, both steps by a kitchen manager who was also
    // granted the finance approval) - unless that person is an Admin (owner, 2026-12-02).
    const kdPo = async (servings, note) => {
      const q = await kdRequest(admin, w, m, servings, note);
      await api('POST', `/api/kitchen/production-requests/${q}/approve`, admin, {});
      const l = (await api('GET', `/api/kitchen/production-requests/${q}`, admin)).lines[0].id;
      const po = (await api('GET', `/api/kitchen/material-requests?lineId=${l}`, admin)).find((k) => k.purchaseOrderId).purchaseOrderId;
      await waitFor(async () => (await fetch(`${BASE}/api/inventory/purchase-orders/${po}`, { headers: { Authorization: `Bearer ${admin}` } })).status === 200, 'the PO');
      return po;
    };
    // A separate kitchen manager, granted the finance approval for this check only (the override is reset after it,
    // so the role-only user stays role-only on the next run).
    const both = await roleOnlyUser(admin, 'KitchenManager', 'kdboth');
    await api('POST', `/api/kitchens/${w.kitchenId}/staff`, admin, { employeeId: both.id }, [204, 409]);
    await grantPermission(admin, both, 'Inventory.PurchaseOrders.FinanceApprove');
    const kmBothT = await userToken(admin, both);
    const po4 = await kdPo(6000, 'KPROOF KD same approver');
    await api('POST', `/api/inventory/purchase-orders/${po4}/kitchen-approve`, kmBothT, { supplierId: vendor, lines: null }, [200, 204]);
    await expectError('PUT', `/api/inventory/purchase-orders/${po4}/send`, kmBothT, {}, 409, 'PurchaseOrder.SameApprover');
    await api('DELETE', `/api/employees/${both.id}/permissions/Inventory.PurchaseOrders.FinanceApprove`, admin, undefined, [200, 204]);
    const po5 = await kdPo(6000, 'KPROOF KD admin both approvals');
    await api('POST', `/api/inventory/purchase-orders/${po5}/kitchen-approve`, admin, { supplierId: vendor, lines: null }, [200, 204]);
    await api('PUT', `/api/inventory/purchase-orders/${po5}/send`, admin, {}, [200, 204]);
    eq((await api('GET', `/api/inventory/purchase-orders/${po5}`, admin)).status, 'Sent', 'Admin gives both approvals');
    const manual = (await api('POST', '/api/inventory/purchase-orders', admin, { warehouseId: w.main, supplierId: vendor, notes: 'KPROOF KD manual' })).id;
    await api('POST', `/api/inventory/purchase-orders/${manual}/lines`, admin, { productId: i.rice, quantity: 5, uomId: null, notes: null }, [200, 201]);
    await expectError('POST', `/api/inventory/purchase-orders/${manual}/kitchen-approve`, admin, { supplierId: null, lines: null }, 409, 'PurchaseOrder.NotKitchenRaised');
    await api('PUT', `/api/inventory/purchase-orders/${manual}/send`, admin, {}, [200, 204]);
    eq((await api('GET', `/api/inventory/purchase-orders/${manual}`, admin)).status, 'Sent', 'manual PO: one step');
    kd3.po4 = po4;
    kd3.manual = manual;
  });

  await s.proof('KD.4', 'the kitchen receives its sent PO with the real price and the invoice: one submitted PR with a Proof; not sent 409, not a kitchen PO 404, another kitchen 404', async () => {
    ok(kd3, 'KD.3 ran');
    const { poId, kmT, po4, manual } = kd3;
    const po = await api('GET', `/api/inventory/purchase-orders/${poId}`, admin);
    const pl = po.lines[0];
    const half = Number((Number(pl.quantity) / 2).toFixed(3));
    const png = new Uint8Array([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a, 0, 0, 0, 13, 0x49, 0x48, 0x44, 0x52, 1, 2, 3, 4]);
    const post = async (token, id, body, file) => {
      const form = new FormData();
      form.append('payload', JSON.stringify(body));
      if (file) form.append('file', new Blob([file], { type: 'image/png' }), 'فاتورة.png');
      const r = await fetch(`${BASE}/api/kitchen/purchase-orders/${id}/receive`, { method: 'POST', headers: { Authorization: `Bearer ${token}` }, body: form });
      return { status: r.status, body: await r.json().catch(() => null) };
    };
    const body = { lines: [{ purchaseOrderLineId: pl.id, qty: half, rate: 121.5 }], notes: 'KPROOF KD receive' };
    // A Cook staffed elsewhere (holds Purchases.Receive) can't see this kitchen's PO.
    const cook = await roleOnlyUser(admin, 'Cook', 'kdcook2');
    const cookT = await userToken(admin, cook);
    eq((await post(cookT, poId, body)).status, 404, 'another kitchen: 404');
    // Not sent yet (kitchen-approved only).
    const po4d = await api('GET', `/api/inventory/purchase-orders/${po4}`, admin);
    const notSent = await post(kmT, po4, { lines: [{ purchaseOrderLineId: po4d.lines[0].id, qty: 1, rate: 1 }], notes: null });
    eq(`${notSent.status}|${notSent.body?.title}`, '409|KitchenStock.PurchaseNotReceivable', 'not sent: 409');
    // A manual PO into a main warehouse is not a kitchen PO.
    eq((await post(kmT, manual, body)).status, 404, 'manual PO: 404');
    // Bad file content (a .png that is not a PNG).
    const bad = await post(kmT, poId, body, new Uint8Array([1, 2, 3, 4, 5, 6, 7, 8]));
    eq(`${bad.status}|${bad.body?.title}`, '400|Doc.AttachmentContentMismatch', 'bad file: 400');
    const r = await post(kmT, poId, body, png);
    eq(r.status, 200, 'received');
    kd4 = { docId: r.body.documentId };
    const doc = await api('GET', `/api/inventory/documents/${r.body.documentId}`, admin);
    log(`  ${doc.header.number} ${doc.header.status} ${doc.lines[0].qty} @ ${doc.lines[0].rate}; attachments ${doc.attachments.map((a) => `${a.kind}:${a.originalName}`).join(',')}`);
    eq(`${doc.header.docType}|${doc.header.status}|${doc.header.targetWarehouseId}|${doc.purchaseOrderId}`, `PurchaseReceipt|Submitted|${po.warehouseId}|${poId}`, 'a submitted PR into the kitchen store');
    ok(near(doc.lines[0].qty, half) && near(doc.lines[0].rate, 121.5), 'quantity and the real price');
    eq(doc.attachments.map((a) => `${a.kind}|${a.contentType}`).join(','), 'Proof|image/png', 'the invoice is a Proof attachment');
    await waitFor(async () => (await api('GET', `/api/inventory/purchase-orders/${poId}`, admin)).status === 'PartiallyReceived', 'PO partially received');
    // Over-receive the rest is refused (the kitchen never holds OverReceive).
    const over = await post(kmT, poId, { lines: [{ purchaseOrderLineId: pl.id, qty: Number(pl.quantity), rate: 121.5 }], notes: null });
    eq(over.status, 409, 'over-receive: 409');
  });

  await s.proof('KD.5', 'a price override is costing only: the materials read and the live cost sheet use it (qty × price per source); remove 204 then 404; once every line closes the sheet freezes and prices are 409', async () => {
    const q5 = (await api('POST', '/api/kitchen/production-requests', admin, {
      kitchenId: w.kitchenId, seasonId: null, sponsorSupplierId: null, requestedOn: null, periodFrom: null, periodTo: null, responsibleEmployeeId: null, notes: 'KPROOF KD prices',
      lines: [{ mealId: m.lentilSoup.id, servings: 10, plannedDate: addDays(0), sponsorSupplierId: null, operationalPlanId: null, recipeVersionId: null }],
    })).id;
    const price = (item, body, expected) => api('PUT', `/api/kitchen/production-requests/${q5}/prices/${item}`, admin, body, expected);
    await price(i.lentils, { price: 44.5, note: 'KPROOF سعر المطبخ' }, [204]);
    const cook = await roleOnlyUser(admin, 'Cook', 'kdcook');
    const cookT = await userToken(admin, cook);
    const cr = await fetch(`${BASE}/api/kitchen/production-requests/${q5}/prices/${i.lentils}`, { method: 'PUT', headers: { Authorization: `Bearer ${cookT}`, 'Content-Type': 'application/json' }, body: JSON.stringify({ price: 1, note: null }) });
    eq(cr.status, 403, 'Cook: 403');
    await expectError('PUT', `/api/kitchen/production-requests/${q5}/prices/${i.chicken}`, admin, { price: 10, note: null }, 400, 'ProductionRequest.PriceItemNotOnRequest');
    const mat = await api('GET', `/api/kitchen/production-requests/${q5}/materials`, admin);
    const ml = mat.items.find((x) => x.itemId === i.lentils);
    eq(`${ml.priceSource}|${ml.unitPrice}`, 'Override|44.5', 'materials read uses the override');
    await api('POST', `/api/kitchen/production-requests/${q5}/approve?supply=false`, admin, {});
    const line = (await api('GET', `/api/kitchen/production-requests/${q5}`, admin)).lines[0].id;
    const mr = await api('POST', '/api/kitchen/dev/line-transfer', admin, { lineId: line, sourceWarehouseId: w.main });
    if (mr.transferDocumentId) {
      await api('POST', `/api/inventory/stock-transfers/${mr.transferDocumentId}/dispatch`, admin, {});
      await api('POST', `/api/kitchen/transfers/${mr.transferDocumentId}/receive`, admin, { lines: null, shortfallReason: null });
    }
    const day = addDays(0);
    const run = await api('POST', '/api/kitchen/production-runs', admin, { lineId: line, runDate: null, startAtUtc: `${day}T06:00:00Z`, endAtUtc: `${day}T07:00:00Z`, servings: 6, ingredients: null, notes: null });
    const live = await api('GET', `/api/kitchen/production-requests/${q5}/cost-sheet`, admin);
    for (const x of live.items) log(`  ${x.itemNameAr} ${x.qtyUsed} @ ${x.unitPrice} (${x.priceSource}) = ${x.value}; stock ${x.stockValue}`);
    ok(!live.isFrozen, 'live while the line is open');
    const len = live.items.find((x) => x.itemId === i.lentils);
    eq(len.priceSource, 'Override', 'lentils priced by the override');
    ok(near(len.value, Number(len.qtyUsed) * 44.5), 'value = qty × override');
    for (const x of live.items.filter((y) => y.itemId !== i.lentils)) {
      eq(x.priceSource, 'Stock', `${x.itemNameAr} priced at stock`);
      ok(near(x.value, x.stockValue), `${x.itemNameAr} value = consumed value`);
    }
    ok(near(live.totalCost, live.items.reduce((a, x) => a + Number(x.value ?? 0), 0)), 'total = sum of values');
    ok(near(run.cost, live.items.reduce((a, x) => a + Number(x.stockValue ?? 0), 0)), 'the run keeps its V3 cost');
    await api('DELETE', `/api/kitchen/production-requests/${q5}/prices/${i.lentils}`, admin, undefined, [204]);
    await expectError('DELETE', `/api/kitchen/production-requests/${q5}/prices/${i.lentils}`, admin, undefined, 404, 'ProductionRequest.PriceNotFound');
    await price(i.lentils, { price: 50, note: null }, [204]);
    const cookSheet = await api('GET', `/api/kitchen/production-requests/${q5}/cost-sheet`, cookT, undefined, [200, 404]);
    if (cookSheet && cookSheet.items) ok(cookSheet.totalCost === null && cookSheet.items.every((x) => x.value === null && x.unitPrice === null), 'Cook: no money on the sheet');
    await api('POST', '/api/kitchen/production-runs', admin, { lineId: line, runDate: null, startAtUtc: `${day}T08:00:00Z`, endAtUtc: `${day}T09:00:00Z`, servings: 4, ingredients: null, notes: null });
    let st = (await api('GET', `/api/kitchen/production-lines/${line}`, admin)).line.status;
    if (st === 'ToClose') {
      const c = await api('GET', `/api/kitchen/production-lines/${line}/card`, admin);
      const dispositions = c.materials.filter((x) => Number(x.retained) > 0).map((x) => ({ itemId: x.itemId, action: 'Return', targetWarehouseId: w.main }));
      st = (await api('POST', `/api/kitchen/production-lines/${line}/close-out`, admin, { dispositions })).status;
    }
    eq(st, 'Produced', 'line produced');
    const frozen = await api('GET', `/api/kitchen/production-requests/${q5}/cost-sheet`, admin);
    ok(frozen.isFrozen && frozen.frozenAtUtc, 'the sheet is frozen');
    eq(`${frozen.items.find((x) => x.itemId === i.lentils).priceSource}|${frozen.items.find((x) => x.itemId === i.lentils).unitPrice}`, 'Override|50', 'frozen with the last override');
    eq(sql1(`select count(*) from kit."ProductionRequestCostSheets" where "RequestId"='${q5}'`), '1', 'one stored sheet');
    await expectError('PUT', `/api/kitchen/production-requests/${q5}/prices/${i.lentils}`, admin, { price: 60, note: null }, 409, 'ProductionRequest.Closed');
  });

  await s.proof('KD.6', 'the Kitchen fund read (Costing.View; scope 404) and the request timeline: created, line status, material requests, PO created / kitchen-approved / sent, the receipt and its Kitchen-fund expense, in time order', async () => {
    ok(kd4, 'KD.4 ran');
    const fundSql = sql1(`select f."Id" from fin."Funds" f where f."Kind"=2 order by f."IsActive" desc, f."Code" limit 1`);
    // The receipt's Finance draft (vendor receipt → the Kitchen fund) and its line movement arrive through the outbox.
    const exp = await waitFor(async () => sql1(`select "Number"||'|'||"Amount"||'|'||"Status" from fin."FinancialTransactions" where "SourceReceiptId"='${kd4.docId}' and "Type"=2`) || null, 'the Kitchen-fund draft');
    log(`  expense ${exp}`);
    await waitFor(async () => sql1(`select count(*) from kit."LineMaterialMovements" where "InvDocumentId"='${kd4.docId}'`) !== '0' || null, 'the receipt movement');
    const f = await api('GET', `/api/kitchen/fund?kitchenId=${w.kitchenId}`, admin);
    log(`  fund ${f.fundNameAr} balance ${f.balance} pending ${f.pendingExpenses} (${f.pendingCount}, review ${f.needsReviewCount}) spent ${f.spentInSeason} season ${f.seasonId}`);
    eq(`${f.configured}|${f.fundId}`, `true|${fundSql}`, 'the Kitchen fund');
    eq(n(f.balance), n(sql1(`select coalesce(sum("Balance"),0) from fin."FinancialAccounts" where "FundId"='${fundSql}' and "IsActive"`)), 'balance = its active accounts');
    eq(n(f.pendingExpenses), n(sql1(`select coalesce(sum("Amount"),0) from fin."FinancialTransactions" where "FundId"='${fundSql}' and "Type"=2 and "IsActive" and "Status" in (1,2) and "KitchenId"='${w.kitchenId}'`)), 'pending = the kitchen\'s waiting expenses');
    ok(f.pendingCount >= 1 && f.seasonId, 'the receipt draft is pending; the Active season');
    const cook = await roleOnlyUser(admin, 'Cook', 'kdcook');
    const cookT = await userToken(admin, cook);
    eq((await fetch(`${BASE}/api/kitchen/fund?kitchenId=${w.kitchenId}`, { headers: { Authorization: `Bearer ${cookT}` } })).status, 403, 'Cook: 403');
    await expectError('GET', `/api/kitchen/fund?kitchenId=00000000-0000-0000-0000-000000000001`, admin, undefined, 404, 'Kitchen.NotFound');

    const t = await api('GET', `/api/kitchen/production-requests/${q2}/timeline`, admin);
    for (const e of t.events) log(`  ${e.atUtc.slice(0, 19)} ${e.kind} ${e.titleAr} ${e.number ?? ''} ${e.lineNumber ?? ''} ${e.amount ?? ''} ${e.note ?? ''}`);
    const kinds = t.events.map((e) => e.kind);
    eq(kinds[0], 'RequestCreated', 'starts with the request');
    for (const k of ['LineStatus', 'MaterialRequest', 'PurchaseOrderCreated', 'PurchaseOrderKitchenApproved', 'PurchaseOrderSent', 'PurchaseReceipt', 'Expense']) ok(kinds.includes(k), `has ${k}`);
    ok(t.events.every((e, k) => k === 0 || e.atUtc >= t.events[k - 1].atUtc), 'in time order');
    const idx = (k) => kinds.indexOf(k);
    ok(idx('PurchaseOrderCreated') < idx('PurchaseOrderKitchenApproved') && idx('PurchaseOrderKitchenApproved') < idx('PurchaseOrderSent') && idx('PurchaseOrderSent') < idx('PurchaseReceipt'), 'PO steps in order');
    const ex = t.events.find((e) => e.kind === 'Expense');
    eq(`${ex.number}|${n(ex.amount)}`, `${exp.split('|')[0]}|${n(exp.split('|')[1])}`, 'the expense of the receipt');
    const ct = await (await fetch(`${BASE}/api/kitchen/production-requests/${q2}/timeline`, { headers: { Authorization: `Bearer ${cookT}` } })).json().catch(() => null);
    ok(!ct || ct.events === undefined || ct.events.every((e) => e.amount === null), 'no money without Costing.View');
  });

  await s.proof('KD.8', 'only the kitchen store: the price is the store\'s own average (another warehouse at 99 never counts; an item the store never held has no store price), and «طلب مواد» of a line buys what the store lacks - no main warehouse, no transfer, even when one is named', async () => {
    await opening(admin, wh2, [[i.rice, 500, 99]]);
    const r = await api('GET', `/api/kitchen/production-requests/${q}/materials`, admin);
    const rice = r.items.find((x) => x.itemId === i.rice), chicken = r.items.find((x) => x.itemId === i.chicken);
    log(`  rice @${rice.unitPrice} (${rice.priceSource}); chicken @${chicken.unitPrice} (${chicken.priceSource})`);
    eq(`${rice.priceSource} ${rice.unitPrice}`, 'Stock 30', 'rice = the kitchen store rate, not 99');
    ok(chicken.priceSource !== 'Stock', 'chicken: the store never held it, so no store price (the main 120 is not used)');
    const q3 = await kdRequest(admin, w, m, 400, 'KPROOF KD-8');
    await api('POST', `/api/kitchen/production-requests/${q3}/approve?supply=false`, admin, {});
    const line = (await api('GET', `/api/kitchen/production-requests/${q3}`, admin)).lines[0].id;
    const plan = await api('GET', `/api/kitchen/production-lines/${line}/supply-plan?sourceWarehouseId=${wh2}`, admin);
    for (const x of plan.items) log(`  plan ${x.itemNameAr}: store ${x.fromStore} main ${x.fromMain} buy ${x.purchase} rate ${x.rate}`);
    ok(plan.items.every((x) => near(x.fromMain, 0) && x.warehouses.length === 0), 'no main warehouse in the supply plan');
    eq(String(plan.items.find((x) => x.itemId === i.chicken)?.rate ?? null), 'null', 'chicken: no store rate');
    const mr = await api('POST', `/api/kitchen/production-lines/${line}/request-materials`, admin, { sourceWarehouseId: wh2, purchase: false, requestedDeliveryDate: null, notes: 'KPROOF KD-8' });
    log(`  ${mr.number}: source ${mr.sourceWarehouseId === w.store ? 'the kitchen store' : mr.sourceWarehouseId}; transfer ${mr.transferDocumentId}; PO ${mr.purchaseOrderId}`);
    eq(`${mr.sourceWarehouseId}|${mr.transferDocumentId}`, `${w.store}|null`, 'purchase-only, from the store');
    ok(mr.purchaseOrderId && mr.lines.every((x) => near(x.transferQty, 0)) && mr.lines.some((x) => Number(x.purchaseQty) > 0), 'bought, nothing transferred');
  });

  return s.results;
}
