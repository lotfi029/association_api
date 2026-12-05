// KL (the combined kitchen plan, 2026-12-05): extras without approval (A1), the line card's estimated / current / actual cost,
// units and notes, the add-line preview (A2), the line PO request (A3), the home by period (A4), kitchen warehouses (A6).
//   node scripts/kproof/kv2/run.mjs kl
// Stock figures are read back from psql, never from the API's echo.
import { suite } from '../proofs/lib.mjs';
import { addDays, api, eq, ok, opening, sql1 } from './kv2lib.mjs';
import { pnkWorld } from './pnk.mjs';
import { unit } from '../inv3/inv3lib.mjs';

const newLine = (admin, mealId, servings, extra = {}) => api('POST', '/api/kitchen/production-lines', admin, {
  mealId, servings, plannedDate: addDays(1), recipeVersionId: null, sponsorSupplierId: null, fundId: null, warehouseId: null, nameAr: null, ...extra,
});
const lineId = (r) => r.id ?? r;

export default async function kl(admin) {
  const s = suite('kv2-kl');
  const w = await pnkWorld(admin);
  const { items: i, meals: m } = w;

  await s.proof('KL.2a', 'the add-line preview: needed per ingredient = recipe × servings, balances of the store and the chosen warehouse, money', async () => {
    await opening(admin, w.store, [[i.rice, 5, 30]]);
    const p = await api('GET', `/api/kitchen/production-lines/preview?mealId=${m.riceChicken.id}&servings=100&warehouseId=${w.main}`, admin);
    eq(p.items.length, 4, 'four ingredients');
    const rice = p.items.find((x) => x.itemId === i.rice);
    eq(Number(rice.needed), 15, 'rice 0.15 × 100');
    eq(Number(rice.inWarehouse), 100, 'rice in the main warehouse');
    ok(rice.unitNameAr, 'the unit name is given');
    ok(rice.enough, 'rice is enough');
    eq(Number(rice.inStore) >= 5, true, 'rice in the kitchen store');
    eq(Number(rice.unitPrice), 30, 'the price is the kitchen store rate (KD-8)');
    eq(Number(rice.value), 450, 'value = 15 × 30');
    ok(Number(p.estimatedTotal) >= 450, 'the total includes the priced items');
    const many = await api('GET', `/api/kitchen/production-lines/preview?mealId=${m.riceChicken.id}&servings=100000&warehouseId=${w.main}`, admin);
    eq(many.allEnough, false, 'a large line is not covered');
    await api('GET', `/api/kitchen/production-lines/preview?mealId=${m.riceChicken.id}&servings=0`, admin, undefined, [400]);
  });

  await s.proof('KL.2b', 'a line keeps its notes (500 at most) and they can be changed after approval', async () => {
    const id = lineId(await newLine(admin, m.lentilSoup.id, 10, { fundId: w.general, warehouseId: w.main, notes: 'KPROOF ملاحظة أولى' }));
    eq(sql1(`select "Notes" from kit."ProductionLines" where "Id"='${id}'`), 'KPROOF ملاحظة أولى', 'notes stored');
    await api('POST', `/api/kitchen/production-lines/${id}/approve`, admin, {});
    await api('PUT', `/api/kitchen/production-lines/${id}`, admin, { servings: 10, plannedDate: addDays(1), recipeVersionId: null, notes: 'KPROOF ملاحظة ثانية', setNotes: true }, [204]);
    eq(sql1(`select "Notes" from kit."ProductionLines" where "Id"='${id}'`), 'KPROOF ملاحظة ثانية', 'notes changed on an approved line');
    await api('PUT', `/api/kitchen/production-lines/${id}`, admin, { servings: 10, plannedDate: addDays(1), recipeVersionId: null, notes: 'x'.repeat(501), setNotes: true }, [400]);
    const card = await api('GET', `/api/kitchen/production-lines/${id}/card`, admin);
    ok(card.materials.every((x) => x.unitNameAr && x.status), 'every material has its unit and status');
    ok(Array.isArray(card.cost.parts) && card.cost.parts.length === 3, 'the cost has three parts (recipe, extras, other)');
    ok(card.cost.currentCost !== null, 'the current cost is given');
  });

  await s.proof('KL.3', 'the line PO request: chosen items in their own unit, a supplier and notes; the kitchen sends the draft for approval before finance can send it', async () => {
    const vendor = (await api('POST', '/api/suppliers', admin, {
      nameAr: `KPROOF KL مورد ${w.t}`, supplierType: null, phone: null, email: null, address: null, contactPerson: null, taxNumber: null, notes: 'KPROOF KL',
      supplierTypeId: '019ae000-0000-7000-8000-000000005701',
    }, [201])).id;
    const box = await unit(admin, `كرتونة KL ${w.t}`, `KLB${w.t}`.slice(0, 10), false);
    await api('POST', `/api/inventory/items/${i.oil}/uoms`, admin, { uomId: box, factor: 10 }, [200, 201, 204]);
    const id = lineId(await newLine(admin, m.lentilSoup.id, 10, { fundId: w.general, warehouseId: w.empty }));
    await api('POST', `/api/kitchen/production-lines/${id}/approve`, admin, {});
    const waitPo = async (poId) => { for (let k = 0; k < 40 && sql1(`select count(*) from inv."PurchaseOrders" where "Id"='${poId}'`) === '0'; k++) await new Promise((r) => setTimeout(r, 500)); };

    // an item the kitchen picks, in boxes of 10 stock units, with a price per box
    const r = await api('POST', `/api/kitchen/production-lines/${id}/purchase-order`, admin, {
      supplierId: vendor, notes: 'KPROOF KL طلب شراء', sendForApproval: false,
      items: [{ itemId: i.oil, quantity: 2, uomId: box, unitPrice: 50, lineId: null }],
    });
    await waitPo(r.purchaseOrderId);
    const po = await api('GET', `/api/inventory/purchase-orders/${r.purchaseOrderId}`, admin);
    eq(po.supplierId, vendor, 'the chosen supplier is on the PO');
    eq(po.notes, 'KPROOF KL طلب شراء', 'the notes reach the PO');
    const oil = po.lines.find((x) => x.productId === i.oil);
    eq(Number(oil.quantity), 20, '2 boxes = 20 stock units');
    eq(Number(oil.estimatedUnitCost), 5, 'price per stock unit = 50 ÷ 10');
    eq(po.sentForApprovalAtUtc ?? null, null, 'not sent yet');
    eq(po.awaitsFinance, false, 'a kitchen draft not sent does not wait for finance');
    const waiting = await api('GET', '/api/inventory/purchase-orders?awaitsFinance=true&pageSize=500', admin);
    ok(!(waiting.items ?? waiting).some((x) => x.id === r.purchaseOrderId), 'not in finance\'s waiting list');
    await api('PUT', `/api/inventory/purchase-orders/${r.purchaseOrderId}/send`, admin, {}, [409]);
    await api('PUT', `/api/inventory/purchase-orders/${r.purchaseOrderId}/send-for-approval`, admin, {}, [204]);
    const waiting2 = await api('GET', '/api/inventory/purchase-orders?awaitsFinance=true&pageSize=500', admin);
    ok((waiting2.items ?? waiting2).some((x) => x.id === r.purchaseOrderId), 'in finance\'s waiting list once sent');
    await api('PUT', `/api/inventory/purchase-orders/${r.purchaseOrderId}/send`, admin, {}, [200, 204]);
    eq(sql1(`select "Status" from inv."PurchaseOrders" where "Id"='${r.purchaseOrderId}'`), '2', 'finance sent it');

    // sendForApproval: true marks it at once; a bad item is refused
    const r2 = await api('POST', `/api/kitchen/production-lines/${id}/purchase-order`, admin, {
      supplierId: null, notes: null, sendForApproval: true, items: [{ itemId: i.onion, quantity: 3, uomId: null, unitPrice: null, lineId: id }],
    });
    await waitPo(r2.purchaseOrderId);
    ok(sql1(`select "SentForApprovalAtUtc" is not null from inv."PurchaseOrders" where "Id"='${r2.purchaseOrderId}'`) === 't', 'marked sent at once');
    await api('POST', `/api/kitchen/production-lines/${id}/purchase-order`, admin, { items: [{ itemId: i.onion, quantity: 0, uomId: null, unitPrice: null, lineId: null }] }, [400]);
  });

  await s.proof('KL.4', 'the home by period: from/to/groupBy buckets, the 3-year limit, money only with Costing.View', async () => {
    const from = addDays(-6), to = addDays(0);
    const d = await api('GET', `/api/kitchen/home?from=${from}&to=${to}&groupBy=day`, admin);
    eq(d.from, from, 'from echoed'); eq(d.to, to, 'to echoed'); eq(d.groupBy, 'day', 'groupBy echoed');
    eq(d.series.length, 7, 'seven day buckets');
    eq(d.linesByStatus.length, 6, 'five display statuses + cancelled');
    ok(!d.linesByStatus.some((x) => ['AwaitingPurchase', 'MaterialsRejected', 'PartiallyProduced', 'ToClose', 'ClosedShort'].includes(x.status)), 'display statuses only');
    eq(d.kpis.producedInPeriod.value, d.series.reduce((a, b) => a + b.produced, 0), 'the period total = the buckets');
    ok(d.lineCosts, 'the admin sees line costs');
    ok(Array.isArray(d.distributedByRecipient), 'recipients split given');
    ok(!('fund' in d) && !('season' in d), 'no fund and no season on the home');
    const m = await api('GET', `/api/kitchen/home?from=${addDays(-89)}&to=${to}&groupBy=month`, admin);
    ok(m.series.length >= 3 && m.series.length <= 4, 'three or four month buckets');
    const y = await api('GET', `/api/kitchen/home?from=${addDays(-1000)}&to=${to}&groupBy=year`, admin);
    ok(y.series.length >= 3 && y.series.length <= 4, 'year buckets');
    const def = await api('GET', '/api/kitchen/home', admin);
    eq(def.to, to, 'default to = today'); eq(def.from, addDays(-29), 'default from = 30 days');
    await api('GET', `/api/kitchen/home?from=${addDays(-1100)}&to=${to}`, admin, undefined, [400]);
    await api('GET', `/api/kitchen/home?from=${to}&to=${from}`, admin, undefined, [400]);
    await api('GET', `/api/kitchen/home?groupBy=hour`, admin, undefined, [400]);
    const { roleOnlyUser } = await import('../inv3/inv3lib.mjs');
    const { userToken } = await import('../proofs/lib.mjs');
    const cook = await userToken(admin, await roleOnlyUser(admin, 'Cook', 'klcook'));
    const c = await api('GET', `/api/kitchen/home?from=${from}&to=${to}&groupBy=week`, cook);
    eq(c.lineCosts, null, 'no line costs without Costing.View');
    eq(c.kpis.costPerServing, null, 'no cost KPI without Costing.View');
    ok(c.series.every((b) => b.costPerServing === null), 'no bucket cost without Costing.View');
  });

  await s.proof('KL.5', 'dashboard and decisions have no warehouse, transfer, fund or season parts; the board searches', async () => {
    const dash = await api('GET', '/api/kitchen/reports/dashboard', admin);
    ok(!('warehouseId' in dash) && !('transfersToReceive' in dash), 'no warehouse or transfers on the dashboard');
    eq(dash.linesByStatus.length, 6, 'dashboard lines by display status');
    const dec = await api('GET', '/api/kitchen/decisions', admin);
    ok(!dec.items.some((x) => ['TransferToReceive', 'FundLow', 'SeasonEnded'].includes(x.kind) || /Transfer|Fund|Season/.test(x.kind)), 'no transfer, fund or season decisions');
    const id = lineId(await newLine(admin, m.lentilSoup.id, 7, { fundId: w.general, warehouseId: w.main, nameAr: `KPROOF KL بحث ${w.t}` }));
    const date = sql1(`select "PlannedDate" from kit."ProductionLines" where "Id"='${id}'`);
    const b = await api('GET', `/api/kitchen/board?date=${date}&search=${encodeURIComponent(`بحث ${w.t}`)}`, admin);
    const cards = b.cards;
    ok(cards.length === 1 && cards[0].line.id === id, 'the search finds only the named line');
  });

  return s.results;
}
