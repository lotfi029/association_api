// KW-A regression: plan release → materials → ready → produce (KITCHEN-CHAIN-PLAN-REVISED §B, proofs 1-13, as amended by
// SE-A2 links and FIX-1: auto-close only after Produce, A3 cancelled = rejected). Runs on a fresh fixture (lib.mjs).
import { api, eq, fail, ok, ORDER, sql, sql1, suite, waitFor } from './lib.mjs';

export default async function kw(f) {
  const s = suite('kw');
  const { km, cook, im, admin } = f.tokens;
  const X = await f.product('أرز'); const Y = await f.product('زيت'); const Z = await f.product('بصل');
  await f.storeReceipt([[X, 500, 5], [Y, 500, 5], [Z, 500, 5]]);
  const M = await f.meal('KW', [[X, 2], [Y, 1]]);

  await s.proof(1, 'release an Approved plan with a shortfall → Initial request, orders AwaitingMaterials', async () => {
    const p = await f.plan([[M, 100]]);
    await api('PUT', `/api/production-plans/${p}/approve`, km, undefined, [204]);
    const rel = await f.release(p);
    ok(rel.materialRequestId, 'a request was raised');
    eq(f.status(rel.orderIds[0]), ORDER.AwaitingMaterials, 'order status');
  });

  await s.proof(2, 'release a Draft plan → approved, then released', async () => {
    const p = await f.plan([[M, 10]]);
    await f.release(p);
    eq(Number(sql1(`select "Status" from kit."ProductionPlans" where "Id"='${p}'`)), 2, 'plan Approved');
  });

  await s.proof(3, 'no shortfall → Ready with no request', async () => {
    await f.toKitchen([[Z, 5]]);
    const MZ = await f.meal('KW3', [[Z, 1]]);
    const rel = await f.release(await f.plan([[MZ, 20]]));
    ok(!rel.materialRequestId, 'no request');
    await f.waitStatus(rel.orderIds[0], ORDER.Ready);
  });

  let rel5;
  await s.proof(4, 'produce while AwaitingMaterials → 409 Production.MaterialsNotReceived', async () => {
    rel5 = await f.release(await f.plan([[M, 50]]));
    await f.produce(rel5.orderIds[0], [409]);
  });

  await s.proof(5, 'issue + confirm, receive → Ready; the receive adds no outbox row (R4)', async () => {
    const d = await f.issue(rel5.materialRequestId);
    const before = Number(sql1('select count(*) from shared.outbox_messages'));
    await f.receive(d);
    eq(Number(sql1('select count(*) from shared.outbox_messages')), before, 'outbox rows across the receive');
    await f.waitStatus(rel5.orderIds[0], ORDER.Ready);
  });

  await s.proof(6, 'cross-delivery: own request in, an ingredient still in another pending delivery → waits, then Ready', async () => {
    const onion = await f.product('بصل عبور');
    await f.storeReceipt([[onion, 10, 5]]);
    const pending = await f.issue(await f.manualRequest([[onion, 1]]));
    const MC = await f.meal('KW6', [[X, 2], [onion, 0.1]]);
    const rel = await f.release(await f.plan([[MC, 10]]));
    await f.issueAndReceive(rel.materialRequestId);
    eq(f.status(rel.orderIds[0]), ORDER.AwaitingMaterials, 'waits for the pending delivery');
    await f.receive(pending);
    await f.waitStatus(rel.orderIds[0], ORDER.Ready);
  });

  await s.proof(7, 'reject → MaterialsRejected; re-request by materialRequestId → AwaitingMaterials', async () => {
    const rel = await f.release(await f.plan([[M, 20]]));
    await api('PUT', `/api/material-requests/${rel.materialRequestId}/reject`, im, { reason: 'KPROOF: لا يوجد' }, [204]);
    eq(f.status(rel.orderIds[0]), ORDER.MaterialsRejected, 'rejected');
    const rr = await api('POST', `/api/production-orders/re-request?materialRequestId=${rel.materialRequestId}`, km);
    ok(rr.materialRequestId, 're-request raised');
    eq(f.status(rel.orderIds[0]), ORDER.AwaitingMaterials, 'awaiting again');
  });

  await s.proof(8, 'a partly issued request closed by the kitchen → Ready when the kitchen stock covers it', async () => {
    const W = await f.product('ماء');
    await f.storeReceipt([[W, 100, 5]]);
    await f.toKitchen([[W, 6]]);
    const MW = await f.meal('KW8', [[W, 1]]);
    const rel = await f.release(await f.plan([[MW, 100]])); // needs 10, 6 in the kitchen → request 4
    const issueId = (await api('POST', '/api/inventory/kitchen-issues', km, { warehouseId: f.ids.store, kitchenId: f.ids.kitchen, requestId: rel.materialRequestId })).id;
    await api('POST', `/api/inventory/kitchen-issues/${issueId}/items`, km, { productId: W, quantity: 2, overrideBatchId: null }); // 2 of 4: PartiallyIssued
    await api('PUT', `/api/inventory/kitchen-issues/${issueId}/confirm`, km, undefined, [204]);
    await f.receive(await waitFor(() => sql1(`select "Id" from kit."KitchenDeliveries" where "SourceIssueId"='${issueId}'`), 'delivery'));
    await api('PUT', `/api/material-requests/${rel.materialRequestId}/close`, km, undefined, [204]);
    eq(f.status(rel.orderIds[0]), ORDER.AwaitingMaterials, 'not covered (8 of 10)');
    await f.toKitchen([[W, 2]]);
    await waitFor(() => f.status(rel.orderIds[0]) === ORDER.Ready, 'Ready once covered');
  });

  await s.proof(9, 'produce each Ready order (KitchenManager, Cook) → a meal batch each; the plan closes after the last', async () => {
    const Q = await f.product('قمح');
    await f.storeReceipt([[Q, 100, 5]]);
    await f.toKitchen([[Q, 20]]);
    const MQ = await f.meal('KW9', [[Q, 1]]);
    const p = await f.plan([[MQ, 50], [MQ, 50]]);
    const rel = await f.release(p);
    for (const o of rel.orderIds) await f.waitStatus(o, ORDER.Ready);
    await f.produce(rel.orderIds[0]);
    eq(Number(sql1(`select "Status" from kit."ProductionPlans" where "Id"='${p}'`)), 2, 'still Approved after the first');
    await f.produce(rel.orderIds[1], [204], cook);
    eq(Number(sql1(`select "Status" from kit."ProductionPlans" where "Id"='${p}'`)), 3, 'Closed after the last');
    eq(Number(sql1(`select count(*) from kit."MealBatches" where "ProductionOrderId" in ('${rel.orderIds.join("','")}')`)), 2, 'meal batches');
  });

  await s.proof(10, 'a manual order: Draft → produce', async () => {
    const V = await f.product('خضار');
    await f.storeReceipt([[V, 10, 5]]);
    await f.toKitchen([[V, 2]]);
    const o = await f.manualOrder(await f.meal('KW10', [[V, 1]]), 10);
    await f.produce(o);
    eq(f.status(o), ORDER.Produced, 'produced');
  });

  await s.proof(11, 'R1: two plans, stock for one → only the older plan is Ready', async () => {
    const MR = await f.meal('KW11', [[X, 1]]);
    const d = await f.release(await f.plan([[MR, 100]]));
    const e = await f.release(await f.plan([[MR, 100]]));
    const dd = await f.issue(d.materialRequestId); const de = await f.issue(e.materialRequestId);
    await f.receivePart(de, 0.1, 'KPROOF: 10%');
    await f.receive(dd);
    await f.waitStatus(d.orderIds[0], ORDER.Ready);
    eq(f.status(e.orderIds[0]), ORDER.AwaitingMaterials, 'the newer plan waits');
  });

  await s.proof(12, 'R2: an order stranded by a short in-transit delivery → re-request by planId', async () => {
    const T = await f.product('طماطم');
    await f.storeReceipt([[T, 10, 5]]);
    const pending = await f.issue(await f.manualRequest([[T, 5]]));
    const MK = await f.meal('KW12', [[T, 5]]);
    const p = await f.plan([[MK, 10]]);
    const rel = await f.release(p);
    ok(!rel.materialRequestId, 'covered by the in-transit delivery');
    const lines = sql(`select "Id" from kit."KitchenDeliveryLines" where "DeliveryId"='${pending}'`).split('\n');
    await f.receive(pending, { lines: lines.map((lineId) => ({ lineId, receivedQty: 0 })), discrepancyReason: 'KPROOF: nothing arrived' });
    const rr = await api('POST', `/api/production-orders/re-request?planId=${p}`, km);
    ok(rr.materialRequestId, 're-request by plan');
  });

  await s.proof(13, 'R3: an old Draft order from generate-orders is adopted by release', async () => {
    const p = await f.plan([[M, 10]]);
    await api('PUT', `/api/production-plans/${p}/approve`, km, undefined, [204]);
    await api('POST', `/api/production-plans/${p}/generate-orders`, km);
    const draft = sql1(`select o."Id" from kit."ProductionOrders" o join kit."ProductionPlanLines" l on l."Id"=o."PlanLineId" where l."PlanId"='${p}'`);
    const rel = await f.release(p);
    eq(rel.orderIds[0], draft, 'adopted');
    await f.release(p, [409]);
  });

  if (!admin) fail('no admin token');
  return s.results;
}
