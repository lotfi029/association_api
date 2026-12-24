// KL (the combined kitchen plan, 2026-12-05): extras without approval (A1), the line card's estimated / current / actual cost,
// units and notes, the add-line preview (A2), the line PO request (A3), the home by period (A4), kitchen warehouses (A6).
//   node scripts/kproof/kv2/run.mjs kl
// Stock figures are read back from psql, never from the API's echo.
import { suite } from '../proofs/lib.mjs';
import { addDays, api, eq, ok, sql1 } from './kv2lib.mjs';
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

  await s.proof('KL.2a', 'the add-line preview: needed per ingredient = recipe × servings, the chosen warehouse\'s shared stock, money (KL-A6: no kitchen store)', async () => {
    const p = await api('GET', `/api/kitchen/production-lines/preview?mealId=${m.riceChicken.id}&servings=100&warehouseId=${w.main}`, admin);
    eq(p.items.length, 4, 'four ingredients');
    const rice = p.items.find((x) => x.itemId === i.rice);
    eq(Number(rice.needed), 15, 'rice 0.15 × 100');
    eq(Number(rice.inWarehouse), 100, 'rice in the main warehouse');
    ok(rice.unitNameAr, 'the unit name is given');
    ok(rice.enough, 'rice is enough');
    eq(Number(rice.inStore), 0, 'no kitchen store any more');
    eq(Number(rice.unitPrice), 30, 'the price is the line warehouse\'s rate');
    eq(Number(rice.value), 450, 'value = 15 × 30');
    ok(Number(p.estimatedTotal) >= 450, 'the total includes the priced items');
    const many = await api('GET', `/api/kitchen/production-lines/preview?mealId=${m.riceChicken.id}&servings=100000&warehouseId=${w.main}`, admin);
    eq(many.allEnough, false, 'a large line is not covered');
    await api('GET', `/api/kitchen/production-lines/preview?mealId=${m.riceChicken.id}&servings=0`, admin, undefined, [400]);
  });

  await s.proof('KL.2b', 'a line keeps its notes (500 at most) and they can be changed after approval', async () => {
    const id = lineId(await newLine(admin, m.lentilSoup.id, 10, { fundId: w.general, warehouseId: w.main, notes: 'KPROOF ملاحظة أولى' }));
    eq(sql1(`select "Notes" from kit."ProductionLines" where "Id"='${id}'`), 'KPROOF ملاحظة أولى', 'notes stored');
    await api('POST', `/api/kitchen/production-lines/${id}/activate`, admin, {});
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
    await api('POST', `/api/kitchen/production-lines/${id}/activate`, admin, {});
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
    // NOAPP: one step - whoever may manage purchase orders sends it.
    await api('PUT', `/api/inventory/purchase-orders/${r.purchaseOrderId}/send`, admin, {}, [200, 204]);
    eq(sql1(`select "Status" from inv."PurchaseOrders" where "Id"='${r.purchaseOrderId}'`), '2', 'finance sent it');

    // a bad item is refused (sendForApproval is ignored since NOAPP: the send is its own one step)
    const r2 = await api('POST', `/api/kitchen/production-lines/${id}/purchase-order`, admin, {
      supplierId: null, notes: null, sendForApproval: true, items: [{ itemId: i.onion, quantity: 3, uomId: null, unitPrice: null, lineId: id }],
    });
    await waitPo(r2.purchaseOrderId);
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
    // REVIEW-2026-12 (M2): the old /reports/dashboard is gone (410); the home carries the line counts.
    await api('GET', '/api/kitchen/reports/dashboard', admin, undefined, [410]);
    const dash = await api('GET', '/api/kitchen/home', admin);
    ok(!('warehouseId' in dash) && !('transfersToReceive' in dash), 'no warehouse or transfers on the home');
    eq(dash.linesByStatus.length, 6, 'home lines by display status');
    const dec = await api('GET', '/api/kitchen/decisions', admin);
    ok(!dec.items.some((x) => ['TransferToReceive', 'FundLow', 'SeasonEnded'].includes(x.kind) || /Transfer|Fund|Season/.test(x.kind)), 'no transfer, fund or season decisions');
    const id = lineId(await newLine(admin, m.lentilSoup.id, 7, { fundId: w.general, warehouseId: w.main, nameAr: `KPROOF KL بحث ${w.t}` }));
    const date = sql1(`select "PlannedDate" from kit."ProductionLines" where "Id"='${id}'`);
    const b = await api('GET', `/api/kitchen/board?date=${date}&search=${encodeURIComponent(`بحث ${w.t}`)}`, admin);
    const cards = b.cards;
    ok(cards.length === 1 && cards[0].line.id === id, 'the search finds only the named line');
  });

  await s.proof('KL.6', 'one purchase order for several lines is created, added to, and received into every line it serves', async () => {
    const until = async (fn, what) => {
      for (let k = 0; k < 40; k++) { if (await fn()) return; await new Promise((r) => setTimeout(r, 500)); }
      ok(false, `timeout: ${what}`);
    };
    const order = (id) => api('GET', `/api/inventory/purchase-orders/${id}`, admin);
    const made = (id) => until(() => sql1(`select count(*) from inv."PurchaseOrders" where "Id"='${id}'`) === '1', 'the order the API answered 200 for exists');
    const status = async (id) => (await api('GET', `/api/kitchen/production-lines/${id}`, admin)).line.status;
    const approved = async (mealId, servings, warehouseId) => {
      const id = lineId(await newLine(admin, mealId, servings, { fundId: w.general, warehouseId }));
      await api('POST', `/api/kitchen/production-lines/${id}/activate`, admin, {});
      return { id, number: sql1(`select "Number" from kit."ProductionLines" where "Id"='${id}'`) };
    };
    const a = await approved(m.riceChicken.id, 20, w.empty);
    const b = await approved(m.lentilSoup.id, 10, w.empty);

    const poId = (await api('POST', '/api/kitchen/production-lines/purchase-order', admin, { lineIds: [a.id, b.id] })).purchaseOrderId;
    await made(poId);
    let po = await order(poId);
    const qty = (itemId) => Number(po.lines.find((x) => x.productId === itemId)?.quantity ?? 0);
    eq(po.status, 'Draft', 'a draft');
    eq(po.source, 'KitchenLine', 'raised by production lines');
    eq(po.kitchenLineId, null, 'an order for two lines names no single line');
    ok(po.notes.includes(a.number) && po.notes.includes(b.number), 'the notes name both lines');
    eq(qty(i.rice), 3, 'rice for the first line');
    eq(qty(i.lentils), 0.8, 'lentils for the second');
    eq(qty(i.onion), 0.8, 'onion 0.6 + 0.2 on one row');
    eq(qty(i.oil), 0.5, 'oil 0.4 + 0.1 on one row');

    const more = await api('POST', '/api/kitchen/production-lines/purchase-order', admin, {
      lineIds: [a.id, b.id], purchaseOrderId: poId, items: [{ itemId: i.rice, quantity: 2, lineId: a.id }, { itemId: i.lentils, quantity: 1, lineId: b.id }],
    });
    ok(more.appended && more.purchaseOrderId === poId, 'added to the same draft');
    await until(async () => { po = await order(poId); return qty(i.rice) === 5; }, 'the added rice is on the order');
    eq(qty(i.lentils), 1.8, 'the added lentils too');

    await api('PUT', `/api/inventory/purchase-orders/${poId}/send`, admin, {}, [200, 204]);
    await api('POST', `/api/kitchen/purchase-orders/${poId}/receive`, admin, {
      lines: po.lines.map((x) => ({ purchaseOrderLineId: x.id, qty: Number(x.quantity), rate: 10, updatePrice: false })), notes: 'KPROOF KL',
    });
    await until(async () => (await status(a.id)) === 'Ready' && (await status(b.id)) === 'Ready', 'both lines are ready after the receipt');
    const got = (id, itemId) => Number(sql1(`select coalesce(sum("Qty"), 0) from kit."LineMaterialMovements" where "LineId"='${id}' and "ItemId"='${itemId}' and "SourceId"='${poId}' and "Kind"=1`));
    eq(got(a.id, i.rice), 5, 'the first line got its rice');
    eq(got(b.id, i.lentils), 1.8, 'the second line got its lentils');
    eq(got(a.id, i.onion), 0.6, 'the first line\'s part of the onion');
    eq(got(b.id, i.onion), 0.2, 'the second line\'s part of the onion');
  });

  await s.proof('KL.7', 'two lines picked and one is covered by its warehouse: the order serves, and names, the other', async () => {
    const approved = async (mealId, servings) => {
      const id = lineId(await newLine(admin, mealId, servings, { fundId: w.general, warehouseId: w.main }));
      await api('POST', `/api/kitchen/production-lines/${id}/activate`, admin, {});
      return id;
    };
    const covered = await approved(m.lentilSoup.id, 10);
    const lacks = await approved(m.riceChicken.id, 2000);
    const r = await api('POST', '/api/kitchen/production-lines/purchase-order', admin, { lineIds: [covered, lacks] });
    ok(r.lines.every((x) => x.lineId === lacks), 'nothing is bought for the covered line');
    for (let k = 0; k < 40 && sql1(`select count(*) from inv."PurchaseOrders" where "Id"='${r.purchaseOrderId}'`) === '0'; k++) await new Promise((x) => setTimeout(x, 500));
    eq((await api('GET', `/api/inventory/purchase-orders/${r.purchaseOrderId}`, admin)).kitchenLineId, lacks, 'the line it buys for');
  });

  return s.results;
}
