// SE-A2 regression: request what exists + purchase what is missing, the automatic top-up, order status history, the
// idempotent top-up replay and the request-materials fallback (KITCHEN-SEASONS-PLAN §3, F3/F4/F6).
import { api, eq, ok, ORDER, sql, sql1, suite, waitFor } from './lib.mjs';

export default async function se2(f) {
  const s = suite('se2');
  const { km } = f.tokens;
  const A = await f.product('أ SE2'); const B = await f.product('ب SE2'); const C = await f.product('ج SE2');
  await f.storeReceipt([[A, 200, 5], [B, 100, 5]]);
  await f.toKitchen([[A, 60]]);
  let rel; let O;

  await s.proof(3, 'split release: an Initial request for what the store has + a PO for what is missing; AwaitingPurchase', async () => {
    const M = await f.meal('انقسام', [[A, 2], [B, 3], [C, 1]]);
    rel = await f.release(await f.plan([[M, 100]]));
    O = rel.orderIds[0];
    ok(rel.materialRequestId && rel.purchaseOrderId, 'both a request and a PO');
    eq(sql1(`select string_agg(l."RequestedQty"::text, ',') from kit."MaterialRequestLines" l where l."RequestId"='${rel.materialRequestId}'`), '30.000', 'request = B 30 only');
    eq(f.status(O), ORDER.AwaitingPurchase, 'AwaitingPurchase');
    await waitFor(() => sql1(`select 1 from inv."PurchaseOrders" where "Id"='${rel.purchaseOrderId}'`), 'PO');
    eq(sql1(`select l."Quantity" from inv."PurchaseOrderLines" l where l."PurchaseOrderId"='${rel.purchaseOrderId}'`), '10.000', 'PO = C 10 only');
  });

  await s.proof(4, 'top-up: partial → nothing; full → a TopUp request, AwaitingMaterials; both requests in → Ready → produce', async () => {
    const po = rel.purchaseOrderId;
    await f.readyPo(po);
    await f.storeReceipt([[C, 4, 6]], { purchaseOrderId: po });
    await waitFor(() => sql1(`select 1 from shared.outbox_messages where type like '%PurchaseOrderReceived%' and content::text like '%${po}%' and processed_utc is not null`), 'partial event');
    eq(Number(sql1(`select count(*) from kit."MaterialRequests" where "SourcePurchaseOrderId"='${po}'`)), 0, 'no top-up yet');
    await f.storeReceipt([[C, 6, 6]], { purchaseOrderId: po });
    const topUp = await waitFor(() => sql1(`select "Id" from kit."MaterialRequests" where "Purpose"=3 and "SourcePurchaseOrderId"='${po}'`), 'top-up');
    eq(f.status(O), ORDER.AwaitingMaterials, 'AwaitingMaterials');
    await f.issueAndReceive(rel.materialRequestId);
    eq(f.status(O), ORDER.AwaitingMaterials, 'waits for the top-up');
    await f.issueAndReceive(topUp);
    await f.waitStatus(O, ORDER.Ready);
    await f.produce(O);
  });

  await s.proof('F6', 'status history: one row per change; system changes carry no employee', async () => {
    const rows = sql(`select coalesce("FromStatus"::text,'-') || '>' || "ToStatus" || ':' || ("EmployeeId" is not null) from kit."ProductionOrderStatusHistory" where "OrderId"='${O}' order by "AtUtc", "Id"`).split('\n');
    eq(rows.join(' '), '->1:true 1>7:true 7>4:false 4>5:false 5>2:true', 'timeline');
  });

  await s.proof(5, 'replaying the fully received PurchaseOrderReceived → still one TopUp', async () => {
    const msg = sql1(`select id from shared.outbox_messages where type like '%PurchaseOrderReceived%' and content::text like '%${rel.purchaseOrderId}%' and content::text like '%"isFullyReceived": true%'`);
    ok(msg, 'message found');
    sql1(`update shared.outbox_messages set processed_utc = null where id='${msg}' returning id`);
    await waitFor(() => sql1(`select 1 from shared.outbox_messages where id='${msg}' and processed_utc is not null`), 'replayed');
    eq(Number(sql1(`select count(*) from kit."MaterialRequests" where "SourcePurchaseOrderId"='${rel.purchaseOrderId}'`)), 1, 'one TopUp');
  });

  await s.proof('F4', 'request-materials fallback: 409 while missing; goods donated while the PO is open → a TopUp', async () => {
    const D = await f.product('د SE2');
    const r = await f.release(await f.plan([[await f.meal('بديل', [[D, 1]]), 50]]));
    await api('POST', `/api/production-orders/${r.orderIds[0]}/request-materials`, km, undefined, [409]);
    await f.storeReceipt([[D, 5, 5]]);
    const rm = await api('POST', `/api/production-orders/${r.orderIds[0]}/request-materials`, km);
    ok(rm.materialRequestId, 'TopUp raised');
    eq(f.status(r.orderIds[0]), ORDER.AwaitingMaterials, 'AwaitingMaterials');
  });

  return s.results;
}
