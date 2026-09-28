// KS-A2 regression: meal sponsor, ingredient availability, production requests, purchase orders (KITCHEN-SEPARATION-PLAN
// §2 KS-A2 proofs), with the SE-A2 split release (a request for what the store has, a PO for what is missing).
import { api, eq, ok, ORDER, sql1, suite, today, waitFor } from './lib.mjs';

export default async function ks2(f) {
  const s = suite('ks2');
  const { km, admin } = f.tokens;
  const { kitchen, store, donor, vendor } = f.ids;
  const A = await f.product('أ KS2'); const B = await f.product('ب KS2'); const C = await f.product('ج KS2');
  await f.storeReceipt([[A, 100, 5], [B, 100, 5]]);
  await f.toKitchen([[A, 20]]);

  await s.proof(1, 'sponsor: meal → order → batch → meals-by-sponsor; ?sponsorId=; sponsorNameAr on a distribution line', async () => {
    const M = await f.meal('راعٍ', [[A, 1]], { sponsor: donor });
    const listed = await api('GET', `/api/meals?sponsorId=${donor}`, km);
    ok(listed.some((m) => m.id === M), 'meals ?sponsorId=');
    const o = await f.manualOrder(M, 10);
    eq(sql1(`select "SponsorSupplierId"='${donor}' from kit."ProductionOrders" where "Id"='${o}'`), 't', 'order copies the sponsor');
    await f.produce(o);
    eq(sql1(`select "SponsorSupplierId"='${donor}' from kit."MealBatches" where "ProductionOrderId"='${o}'`), 't', 'batch copies it');
    const report = await api('GET', `/api/kitchen/reports/meals-by-sponsor?kitchenId=${kitchen}`, km);
    ok(report.items.some((r) => r.sponsorSupplierId === donor && r.ordersProduced >= 1), 'meals-by-sponsor row');
    const d = (await api('POST', '/api/meal-distributions', km, { kitchenId: kitchen, date: today(), mode: 'Bulk', recipientNote: 'KPROOF' })).id;
    await api('POST', `/api/meal-distributions/${d}/lines`, km, { mealId: M, qty: 2, beneficiaryId: null });
    const detail = await api('GET', `/api/meal-distributions/${d}`, km);
    ok(detail.lines[0].sponsorNameAr, 'sponsorNameAr on the line');
  });

  await s.proof(2, 'availability: Ready / RequestNeeded / PurchaseNeeded', async () => {
    const av = async (ingredient) => (await api('GET', `/api/kitchen/meals/${await f.meal('توفر', [[ingredient, 1]])}/availability?kitchenId=${kitchen}&servings=100&date=${today()}`, km)).status;
    eq(await av(A), 'Ready', 'in the kitchen');
    eq(await av(B), 'RequestNeeded', 'in the store');
    eq(await av(C), 'PurchaseNeeded', 'missing');
  });

  let pr;
  await s.proof(3, 'production request: Ready / AwaitingMaterials (request) / AwaitingPurchase (PO)', async () => {
    const req = async (ingredient, servings) => api('POST', '/api/kitchen/production-requests', km, {
      kitchenId: kitchen, mealId: await f.meal('طلب', [[ingredient, 1]]), servings, productionDate: today(), sponsorSupplierId: null, storeWarehouseId: store, notes: null,
    });
    const r1 = await req(A, 50);
    await f.waitStatus(r1.productionOrderId, ORDER.Ready);
    const r2 = await req(B, 50);
    ok(r2.materialRequestId, 'a request for the store part');
    eq(f.status(r2.productionOrderId), ORDER.AwaitingMaterials, 'awaiting materials');
    pr = await req(C, 100);
    ok(pr.purchaseOrderId, 'a PO for the missing part');
    eq(f.status(pr.productionOrderId), ORDER.AwaitingPurchase, 'awaiting purchase');
  });

  await s.proof(4, 'PO lifecycle as the KitchenManager: send without a supplier 400 → supplier → send → partial → received', async () => {
    const po = pr.purchaseOrderId;
    await waitFor(() => sql1(`select 1 from inv."PurchaseOrders" where "Id"='${po}'`), 'PO');
    await api('PUT', `/api/inventory/purchase-orders/${po}/send`, km, undefined, [400]);
    await f.readyPo(po);
    await f.storeReceipt([[C, 4, 6]], { purchaseOrderId: po, supplierId: vendor });
    eq(sql1(`select "Status" from inv."PurchaseOrders" where "Id"='${po}'`), '3', 'PartiallyReceived');
    await f.storeReceipt([[C, 6, 6]], { purchaseOrderId: po, supplierId: vendor });
    eq(sql1(`select "Status" from inv."PurchaseOrders" where "Id"='${po}'`), '4', 'Received');
    await waitFor(() => sql1(`select 1 from kit."MaterialRequests" where "Purpose"=3 and "SourcePurchaseOrderId"='${po}'`), 'automatic top-up');
  });

  await s.proof(5, 'replaying KitchenPurchaseRequested creates no second PO', async () => {
    const msg = sql1(`select id from shared.outbox_messages where type like '%KitchenPurchaseRequested%' and content::text like '%${pr.purchaseOrderId}%'`);
    ok(msg, 'the message exists');
    sql1(`update shared.outbox_messages set processed_utc = null where id='${msg}' returning id`);
    await waitFor(() => sql1(`select 1 from shared.outbox_messages where id='${msg}' and processed_utc is not null`), 'replayed');
    eq(Number(sql1(`select count(*) from inv."PurchaseOrders" where "Id"='${pr.purchaseOrderId}'`)), 1, 'one PO');
  });

  await s.proof(6, 'overview: open POs and orders awaiting purchase per store', async () => {
    const r = await api('POST', '/api/kitchen/production-requests', km, {
      kitchenId: kitchen, mealId: await f.meal('نظرة', [[await f.product('د KS2'), 1]]), servings: 10, productionDate: today(), sponsorSupplierId: null, storeWarehouseId: store, notes: null,
    });
    await waitFor(() => sql1(`select 1 from inv."PurchaseOrders" where "Id"='${r.purchaseOrderId}'`), 'PO');
    const o = await api('GET', `/api/inventory/kitchen-stores/overview?kitchenId=${kitchen}`, admin);
    const row = o.stores.find((x) => x.warehouseId === store);
    ok(row && row.openPurchaseOrders >= 1 && row.ordersAwaitingPurchase >= 1, `open POs ${row?.openPurchaseOrders}, awaiting ${row?.ordersAwaitingPurchase}`);
  });

  return s.results;
}
