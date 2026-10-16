// KX (FR-017, docs/KITCHEN-EXTRAS-PLAN.md with the reviews docs/KITCHEN-EXTRAS-PLAN-REVIEW.md C1-C12 and
// docs/KITCHEN-EXTRAS-EXEC-PLAN-REVIEW.md R1-R9): extra materials on a production order.
//
// R8: run against BOTH proof databases, each with its own API:
//   AMS_API_URL=http://localhost:5282 AMS_KPROOF_CONFIRM=ams_kx_fresh   node scripts/kproof/proofs/run.mjs kx --db=ams_kx_fresh
//   AMS_API_URL=http://localhost:5281 AMS_KPROOF_CONFIRM=ams_kx_upgrade node scripts/kproof/proofs/run.mjs kx --db=ams_kx_upgrade
// (and on the dev database as part of the whole suite). Every figure asserted is hand-computed in the comments.
import { execSync } from 'node:child_process';
import { api, dayOffset, DB, eq, EXPECTED_CATALOG, fail, log, ok, ORDER, request, roleUser, sql, sql1, suite, today, userToken, waitFor } from './lib.mjs';
import { attempt, newUser } from './rvlib.mjs';
import { apiLogCount, grantPermission } from './finlib.mjs';
import { API_URL } from '../../lib/ams-client.mjs';

const EXTRA = { PendingApproval: 1, Approved: 2, Rejected: 3, Cancelled: 4 };
const REQ = { Draft: 1, Submitted: 2, PartiallyIssued: 3, Issued: 4, Rejected: 5, Cancelled: 6, Closed: 7 };

/** A plain extra body (the reason is filled unless overridden). */
const body = (orderId, productId, quantity, extra = {}) => ({
  productionOrderId: orderId, productId, quantity, reasonCategory: 'SponsorTaste', reasonText: 'طلب الراعي طعمًا أقوى', charge: null, ...extra,
});

export default async function kx(f) {
  const s = suite('kx');
  const { km, cook, admin } = f.tokens;
  const fm = await userToken(admin, roleUser('FinanceManager'));
  const ctx = {};
  const extraRow = (id) => sql1(`select "Status","FromKitchenQty","FromStoreQty","ToPurchaseQty","MaterialRequestId","PurchaseOrderId","ProductionOrderLineId","ApprovalRequired","EstimatedValue"
    from kit."ProductionExtras" where "Id"='${id}'`).split(' | ');

  await s.proof(0, `C2/C12/R8 (${DB}): seeds - KitchenManager has Extras View/Create/Cancel and NOT Approve; FinanceManager View/Approve; Cook View; catalog ${EXPECTED_CATALOG}`, async () => {
    const roles = Object.fromEntries(sql(`select r."Name", coalesce(string_agg(c."ClaimValue", ',' order by c."ClaimValue") filter (where c."ClaimValue" like 'Kitchen.Extras.%'), '-')
      from hr."AspNetRoles" r left join hr."AspNetRoleClaims" c on c."RoleId"=r."Id" where r."Name" in ('KitchenManager','Cook','FinanceManager','Admin') group by 1`)
      .split('\n').map((l) => l.split(' | ')));
    log(`kx 0 [${DB}]: ${JSON.stringify(roles)}`);
    eq(roles.KitchenManager, 'Kitchen.Extras.Cancel,Kitchen.Extras.Create,Kitchen.Extras.View', 'KitchenManager extras');
    eq(roles.Cook, 'Kitchen.Extras.View', 'Cook extras');
    eq(roles.FinanceManager, 'Kitchen.Extras.Approve,Kitchen.Extras.View', 'FinanceManager extras');
    eq(roles.Admin, 'Kitchen.Extras.Approve,Kitchen.Extras.Cancel,Kitchen.Extras.Create,Kitchen.Extras.View', 'Admin extras');
    eq(sql1(`select count(*) from hr.settings where "Key" in ('Seed.KitchenRolesV5','Seed.FinanceRolesV3')`), '2', 'both markers');
    eq((await api('GET', '/api/permissions/catalog', admin)).length, EXPECTED_CATALOG, 'catalog');
  });

  await s.proof(1, 'Setup: rice (100 @ 100) and spices (10 @ 40) in the store; a plan with two meals released (orders AwaitingMaterials on their Initial request)', async () => {
    ctx.rice = await f.product('أرز KX');
    ctx.spice = await f.product('بهارات KX');
    ctx.lemon = await f.product('ليمون KX');
    ctx.ghee = await f.product('سمن KX');
    await f.storeReceipt([[ctx.rice, 100, 100], [ctx.spice, 10, 40], [ctx.lemon, 10, 5]]);
    ctx.mealA = await f.meal('أرز بالدجاج KX', [[ctx.rice, 10]]);
    ctx.mealB = await f.meal('سلطة خضراء KX', [[ctx.rice, 1]]);
    ctx.plan = await f.plan([[ctx.mealA, 10], [ctx.mealB, 10]]);
    await f.release(ctx.plan);
    const orders = sql(`select o."Id", o."MealId", o."Status" from kit."ProductionOrders" o join kit."ProductionPlanLines" l on l."Id"=o."PlanLineId" where l."PlanId"='${ctx.plan}' order by o."Number"`)
      .split('\n').map((l) => l.split(' | '));
    ctx.orderA = orders.find((o) => o[1] === ctx.mealA)[0];
    ctx.orderB = orders.find((o) => o[1] === ctx.mealB)[0];
    log(`kx 1: plan ${ctx.plan}, order A ${ctx.orderA} (${f.status(ctx.orderA)}), order B ${ctx.orderB} (${f.status(ctx.orderB)})`);
    eq(f.status(ctx.orderA), ORDER.AwaitingMaterials, 'order A waits for its Initial request');
  });

  await s.proof(2, 'FR-017.2a lookup: the plan\'s meals = its two open orders', async () => {
    const meals = await api('GET', `/api/kitchen/lookups/production-meals?planId=${ctx.plan}`, km);
    log(`kx 2: ${meals.map((m) => `${m.orderNumber} ${m.mealNameAr} ${m.servings}`).join(' / ')}`);
    eq(meals.length, 2, 'two meals');
    ok(meals.some((m) => m.productionOrderId === ctx.orderA) && meals.some((m) => m.productionOrderId === ctx.orderB), 'both orders listed');
  });

  await s.proof(3, 'Preview 2 kg spices on order A: from store 2, value 2 × 40 = 80 ≤ 300 and ≤ 10% of 10 × 100 = 1000 → within the limit; per meal 80 ÷ 10 = 8', async () => {
    const p = await api('POST', '/api/kitchen/extras/preview', km, { productionOrderId: ctx.orderA, productId: ctx.spice, quantity: 2, charge: 'Production' });
    log(`kx 3: ${JSON.stringify(p)}`);
    eq(p.fromKitchen, 0, 'from kitchen'); eq(p.fromStore, 2, 'from store'); eq(p.toPurchase, 0, 'to purchase');
    eq(p.estimatedValue, 80, 'value'); eq(p.plannedMaterialCost, 1000, 'planned material cost'); eq(p.perMealImpact, 8, 'per meal');
    eq(p.approvalRequired, false, 'no approval'); eq(p.approvalReason, 'WithinLimit', 'reason'); eq(p.kind, 'OutsideRecipe', 'kind');
    eq(sql1(`select count(*) from kit."ProductionExtras" where "ProductionOrderId"='${ctx.orderA}'`), '0', 'preview wrote nothing');
  });

  await s.proof(4, 'Create 2 kg spices (KitchenManager) → Approved by the system; an IsExtra order line; a Submitted Extra request (purpose 5, SourceExtraId) linked to the order', async () => {
    const created = await api('POST', '/api/kitchen/extras', km, body(ctx.orderA, ctx.spice, 2, { planId: ctx.plan }), [201]);
    log(`kx 4: ${JSON.stringify(created)}`);
    ctx.spiceExtra = created.id;
    eq(created.status, 'Approved', 'status');
    ok(/^KXR_\d{6}$/.test(created.number), 'KXR_ number');
    const [st, fk, fs, tp, req, po, line] = extraRow(created.id);
    eq(Number(st), EXTRA.Approved, 'stored status'); eq(Number(fs), 2, 'store part'); ok(po === '', 'no purchase');
    eq(sql1(`select "IsExtra"||'|'||"ExtraId"||'|'||"PlannedQty"||'|'||"ActualQty"||'|'||"ChargeToOverhead" from kit."ProductionOrderLines" where "Id"='${line}'`),
      `true|${created.id}|2.000|2.000|false`, 'order line');
    eq(sql1(`select "Purpose"||'|'||"Status"||'|'||"SourceExtraId"||'|'||coalesce("SourcePlanId"::text,'-') from kit."MaterialRequests" where "Id"='${req}'`),
      `5|${REQ.Submitted}|${created.id}|${ctx.plan}`, 'Extra request');
    eq(sql1(`select count(*) from kit."ProductionOrderRequests" where "ProductionOrderId"='${ctx.orderA}' and "MaterialRequestId"='${req}' and "IsActive"`), '1', 'linked');
    const hist = sql(`select coalesce("FromStatus"::text,'-')||'>'||"ToStatus"||' '||coalesce("EmployeeId"::text,'system')||' '||coalesce("Note",'') from kit."ProductionExtraStatusHistory" where "ExtraId"='${created.id}' order by "AtUtc"`);
    log(`kx 4 history: ${hist.replace(/\n/g, ' // ')}`);
    ok(hist.includes('1>2 system ضمن صلاحية مدير المطبخ (≤ الحد)'), 'auto-approval is a system row');
  });

  await s.proof(5, 'Index (finding 3): a second extra on the SAME plan (order B, 2 lemons) → two live Extra requests with one SourcePlanId, no 23505', async () => {
    const created = await api('POST', '/api/kitchen/extras', km, body(ctx.orderB, ctx.lemon, 2, { planId: ctx.plan }), [201]);
    log(`kx 5: ${JSON.stringify(created)}`);
    eq(created.status, 'Approved', 'second extra approved');
    eq(sql1(`select count(*) from kit."MaterialRequests" where "SourcePlanId"='${ctx.plan}' and "Purpose"=5 and "Status" in (1,2,3)`), '2', 'two live Extra requests on the plan');
  });

  await s.proof(6, 'FR-017.2b: no reason → 400 Extra.ReasonRequired; a 2-letter text → 400 Extra.ReasonTextRequired; nothing written', async () => {
    const before = sql1(`select count(*) from kit."ProductionExtras"`);
    const a = await attempt('POST', '/api/kitchen/extras', km, body(ctx.orderA, ctx.spice, 1, { reasonCategory: null }));
    eq(a.status, 400, 'no reason status'); eq(a.code, 'Extra.ReasonRequired', 'no reason code');
    const b = await attempt('POST', '/api/kitchen/extras', km, body(ctx.orderA, ctx.spice, 1, { reasonText: ' اب ' }));
    eq(b.status, 400, 'short text status'); eq(b.code, 'Extra.ReasonTextRequired', 'short text code');
    eq(sql1(`select count(*) from kit."ProductionExtras"`), before, 'no row');
  });

  await s.proof(7, 'X-D1: the Cook creating an extra → 403; the Cook can read the list (View)', async () => {
    const a = await attempt('POST', '/api/kitchen/extras', cook, body(ctx.orderA, ctx.spice, 1));
    eq(a.status, 403, 'cook create');
    const list = await api('GET', `/api/kitchen/extras?planId=${ctx.plan}`, cook);
    eq(list.length, 2, 'cook reads the plan\'s two extras');
  });

  await s.proof(8, 'Scope: an order in kitchen B, as the kitchen-A manager → 404; R6: a planId that is not the order\'s plan → 409 Extra.MealNotInProduction', async () => {
    const kitchenB = (await api('POST', '/api/kitchens', admin, { nameAr: `KPROOF-مطبخ ب ${f.tag}`, nameEn: null, location: null })).id;
    const seasonB = (await api('POST', '/api/kitchen/seasons', admin, { kitchenId: kitchenB, nameAr: `KPROOF-موسم ب ${f.tag}`, startDate: today(), endDate: dayOffset(30) })).id;
    await api('POST', `/api/kitchen/seasons/${seasonB}/activate`, admin, undefined, [204]);
    const orderB = (await api('POST', '/api/production-orders', admin, { kitchenId: kitchenB, mealId: ctx.mealA, servings: 10 })).id;
    ctx.kitchenB = kitchenB; ctx.kitchenBOrder = orderB;
    const a = await attempt('POST', '/api/kitchen/extras', km, body(orderB, ctx.spice, 1));
    eq(a.status, 404, 'other kitchen'); eq(a.code, 'Kitchen.NotFound', 'other kitchen code');
    const other = await f.plan([[ctx.mealB, 5]]);
    const b = await attempt('POST', '/api/kitchen/extras', km, body(ctx.orderA, ctx.spice, 1, { planId: other }));
    eq(b.status, 409, 'R6 status'); eq(b.code, 'Extra.MealNotInProduction', 'R6 code');
  });

  await s.proof(9, 'C11: the two limits are inventory settings (category Kitchen); 150 % and -1 refused 400; a valid value saved and restored', async () => {
    const settings = await api('GET', '/api/inventory/settings', admin);
    const pick = (k) => settings.find((x) => x.key === k);
    log(`kx 9: ${JSON.stringify([pick('Kitchen.ExtraApprovalLimit'), pick('Kitchen.ExtraApprovalPercent')].map((x) => x && { key: x.key, value: x.value, category: x.category }))}`);
    eq(pick('Kitchen.ExtraApprovalLimit')?.category, 'Kitchen', 'limit category');
    const limit = pick('Kitchen.ExtraApprovalLimit').value;
    eq((await attempt('PUT', '/api/inventory/settings/Kitchen.ExtraApprovalPercent', admin, { value: '150' })).status, 400, 'percent 150');
    eq((await attempt('PUT', '/api/inventory/settings/Kitchen.ExtraApprovalLimit', admin, { value: '-1' })).status, 400, 'limit -1');
    await api('PUT', '/api/inventory/settings/Kitchen.ExtraApprovalLimit', admin, { value: '301.5' }, [204]);
    eq(sql1(`select "Value" from inv."Settings" where "Key"='Kitchen.ExtraApprovalLimit'`), '301.5', 'saved');
    await api('PUT', '/api/inventory/settings/Kitchen.ExtraApprovalLimit', admin, { value: limit }, [204]);
  });


  // ---------------- KX-A3: approval, purchase, PO inbox ----------------
  const extraStatus = (id) => Number(sql1(`select "Status" from kit."ProductionExtras" where "Id"='${id}'`));
  const extraPo = (id) => sql1(`select coalesce("PurchaseOrderId"::text,'') from kit."ProductionExtras" where "Id"='${id}'`);
  const poOutbox = (po) => sql1(`select id || ' | ' || coalesce(processed_utc::text, 'null') from shared.outbox_messages
    where type like 'Inventory.Contracts.Events.PurchaseOrderReceived,%' and content->>'purchaseOrderId' = '${po}' order by occurred_utc desc limit 1`);
  const poProcessed = (po) => waitFor(() => { const r = poOutbox(po); return r && !r.endsWith('null') ? r : null; }, 'PurchaseOrderReceived processed');
  const extraRequests = (id, po) => Number(sql1(`select count(*) from kit."MaterialRequests" where "SourceExtraId"='${id}' and "SourcePurchaseOrderId" ${po ? `= '${po}'` : 'is null'}`));
  const create = (token, orderId, productId, q, extra = {}, expected = [201]) => api('POST', '/api/kitchen/extras', token, body(orderId, productId, q, extra), expected);
  /** Kitchen-ready order: a plan whose single meal (1 rice per 10) the kitchen already holds → Ready on release. */
  const readyOrder = async (label) => {
    const meal = await f.meal(`${label} KX`, [[ctx.rice, 1]]);
    const plan = await f.plan([[meal, 10]]);
    await f.release(plan);
    const order = sql1(`select o."Id" from kit."ProductionOrders" o join kit."ProductionPlanLines" l on l."Id"=o."PlanLineId" where l."PlanId"='${plan}'`);
    await f.waitStatus(order, ORDER.Ready, `${label} Ready`);
    return { plan, order, meal };
  };

  await s.proof(10, 'Setup A3: ghee priced 260 (a main-warehouse receipt, so 0 in the kitchen store); the kitchen holds 5 rice', async () => {
    await f.receipt(f.ids.main, [[ctx.ghee, 1, 260]]);
    await f.toKitchen([[ctx.rice, 5]]);
    log(`kx 10: kitchen stock ${sql(`select "ProductId"||':'||sum("Quantity") from kit."KitchenStock" where "KitchenId"='${f.ids.kitchen}' and "ProductId" in ('${ctx.rice}','${ctx.ghee}') group by "ProductId"`).replace(/\n/g, ' ')}`);
  });

  await s.proof(11, 'Scenario H: 2 kg ghee on order A (0 in the kitchen and its store) - value 2 × 260 = 520 > 300 → PendingApproval, nothing reserved', async () => {
    const p = await api('POST', '/api/kitchen/extras/preview', km, { productionOrderId: ctx.orderA, productId: ctx.ghee, quantity: 2, charge: 'Production' });
    log(`kx 11 preview: from kitchen ${p.fromKitchen}, store ${p.fromStore}, purchase ${p.toPurchase}, value ${p.estimatedValue}, ${p.approvalReason}`);
    eq(p.toPurchase, 2, 'all 2 kg to buy');
    eq(p.approvalRequired, true, 'approval required'); eq(p.approvalReason, 'OverLimit', 'reason');
    const created = await create(km, ctx.orderA, ctx.ghee, 2, { planId: ctx.plan });
    log(`kx 11: ${JSON.stringify(created)}`);
    ctx.ghee1 = created.id;
    eq(created.status, 'PendingApproval', 'pending');
    const [, , , , req, po, line, approval, value] = extraRow(created.id);
    ok(req === '' && po === '' && line === '', 'no request, no purchase order, no order line yet');
    eq(approval, 't', 'approval required stored'); eq(Number(value), 520, 'value 520');
  });

  await s.proof(12, 'SoD: Admin creates an over-limit extra and approves it himself → 409 Extra.SelfApproval; the Cook approving → 403', async () => {
    const own = await create(admin, ctx.orderB, ctx.ghee, 2);
    ctx.adminExtra = own.id;
    const a = await attempt('PUT', `/api/kitchen/extras/${own.id}/approve`, admin, {});
    eq(a.status, 409, 'self approval'); eq(a.code, 'Extra.SelfApproval', 'self approval code');
    const c = await attempt('PUT', `/api/kitchen/extras/${own.id}/approve`, cook, {});
    eq(c.status, 403, 'cook approve');
    eq(extraStatus(own.id), EXTRA.PendingApproval, 'still pending');
  });

  await s.proof(13, 'C1: FinanceManager (no KitchenStaff row anywhere) lists the pending extras and approves the ghee → a Draft PO with the SAME id, Source KitchenExtra (4), the kitchen and its season (R7)', async () => {
    const fmId = roleUser('FinanceManager').id;
    eq(sql1(`select count(*) from kit."KitchenStaff" where "EmployeeId"='${fmId}'`), '0', 'FinanceManager is nobody\'s kitchen staff');
    const pending = await api('GET', '/api/kitchen/extras?status=PendingApproval', fm);
    const row = pending.find((e) => e.id === ctx.ghee1);
    log(`kx 13: FM inbox ${pending.length} pending, ghee row canApprove=${row?.canApprove} kitchen=${row?.kitchenNameAr}`);
    ok(row && row.canApprove, 'the ghee extra is in the approver inbox, approvable');
    const approved = await api('PUT', `/api/kitchen/extras/${ctx.ghee1}/approve`, fm, { note: 'معتمد من المدير المالي' });
    eq(approved.status, 'Approved', 'approved');
    const po = extraPo(ctx.ghee1);
    ok(po, 'a purchase order id on the extra');
    ctx.gheePo = po;
    const poRow = await waitFor(() => sql1(`select "Status"||' | '||"Source"||' | '||coalesce("SourceKitchenId"::text,'-')||' | '||coalesce("SeasonId"::text,'-')||' | '||coalesce("SourceProductionOrderId"::text,'-') from inv."PurchaseOrders" where "Id"='${po}'`), 'PO created');
    log(`kx 13: PO ${po}: ${poRow}; lines ${sql(`select "ProductId"||' x '||"Quantity" from inv."PurchaseOrderLines" where "PurchaseOrderId"='${po}'`)}`);
    eq(poRow, `1 | 4 | ${f.ids.kitchen} | ${f.ids.season} | ${ctx.orderA}`, 'Draft, KitchenExtra, the kitchen, its season, the order');
    eq(sql1(`select "Quantity" from inv."PurchaseOrderLines" where "PurchaseOrderId"='${po}' and "ProductId"='${ctx.ghee}'`), '2.000', 'ghee 2');
    eq(sql1(`select count(*) from kit."ProductionOrderLines" where "ExtraId"='${ctx.ghee1}' and "IsExtra"`), '1', 'an Extra order line');
    eq(sql1(`select coalesce("PurchaseOrderId"::text,'-') from kit."ProductionOrders" where "Id"='${ctx.orderA}'`), '-', 'the order never takes the extra\'s PO (X-D12)');
  });

  await s.proof(14, 'Receive the ghee PO (valued) → one Extra request for 2 (C3); replay with processed_utc reset AND the inbox row deleted → still one, no 23505; R7: a Kitchen-fund Draft expense with the kitchen and season', async () => {
    await f.readyPo(ctx.gheePo);
    const receipt = await f.receipt(f.ids.store, [[ctx.ghee, 2, 260]], { purchaseOrderId: ctx.gheePo, token: km });
    const row = await poProcessed(ctx.gheePo);
    await waitFor(() => extraRequests(ctx.ghee1, ctx.gheePo) === 1, 'extra request');
    log(`kx 14: outbox ${row}; requests for (extra, PO): ${extraRequests(ctx.ghee1, ctx.gheePo)}; line ${sql1(`select "RequestedQty" from kit."MaterialRequestLines" l join kit."MaterialRequests" r on r."Id"=l."RequestId" where r."SourceExtraId"='${ctx.ghee1}' and r."SourcePurchaseOrderId"='${ctx.gheePo}'`)}`);
    const eventId = row.split(' | ')[0];
    sql(`delete from shared.inbox_messages where event_id = '${eventId}'`);
    sql(`update shared.outbox_messages set processed_utc = null where id = '${eventId}'`);
    await poProcessed(ctx.gheePo);
    eq(extraRequests(ctx.ghee1, ctx.gheePo), 1, 'still one request after the replay past the inbox');
    const err = sql1(`select coalesce(error,'-') from shared.outbox_messages where id = '${eventId}'`);
    log(`kx 14: after replay ${extraRequests(ctx.ghee1, ctx.gheePo)} request, outbox error ${err}`);
    ok(!err.includes('23505'), 'no 23505');
    const draft = await waitFor(() => sql1(`select t."Status"||' | '||t."Amount"||' | fund '||t."FundKind"||' | kitchen '||coalesce(t."KitchenId"::text,'-')||' | season '||coalesce(t."SeasonId"::text,'-') from fin."FinancialTransactions" t where t."SourceReceiptId"='${receipt}'`), 'finance draft');
    log(`kx 14 R7: finance draft ${draft}`);
    eq(draft, `1 | 520.00 | fund 2 | kitchen ${f.ids.kitchen} | season ${f.ids.season}`, 'Draft 2 × 260, Kitchen fund, kitchen + season');
  });

  await s.proof(15, 'Reject: no note → 400 Extra.RejectNoteRequired; with a note → Rejected, nothing created (FR-017.13)', async () => {
    const created = await create(km, ctx.orderA, ctx.ghee, 3);
    const a = await attempt('PUT', `/api/kitchen/extras/${created.id}/reject`, fm, { note: '' });
    eq(a.status, 400, 'no note'); eq(a.code, 'Extra.RejectNoteRequired', 'no note code');
    await api('PUT', `/api/kitchen/extras/${created.id}/reject`, fm, { note: 'غير ضروري لهذا الطلب' }, [204]);
    eq(extraStatus(created.id), EXTRA.Rejected, 'rejected');
    const [, , , , req, po, line] = extraRow(created.id);
    ok(req === '' && po === '' && line === '', 'nothing created');
  });

  await s.proof(16, 'R1 races (no 40P01 in the API log): approve ∥ reject and approve ∥ approve → exactly one wins, the other 409 Extra.NotPending; approve ∥ cancel → serialized: either cancel first (approve 409) or approve then cancel of the approved, unused extra (C9 allows it) - never both on a stale state', async () => {
    const logPath = process.env.AMS_API_LOG;
    ok(logPath, 'AMS_API_LOG set');
    const { readFileSync, existsSync } = await import('node:fs');
    const before = existsSync(logPath) ? readFileSync(logPath, 'utf8').length : 0;
    const pending = async () => (await create(km, ctx.orderA, ctx.ghee, 2.5)).id;

    const e1 = await pending();
    const [ap1, rj1] = await Promise.all([
      attempt('PUT', `/api/kitchen/extras/${e1}/approve`, fm, {}),
      attempt('PUT', `/api/kitchen/extras/${e1}/reject`, fm, { note: 'سباق الرفض والاعتماد' }),
    ]);
    log(`kx 16 approve∥reject: ${ap1.status} ${ap1.code ?? ''} / ${rj1.status} ${rj1.code ?? ''} -> status ${extraStatus(e1)}`);
    eq([ap1.status === 200, rj1.status === 204].filter(Boolean).length, 1, 'approve ∥ reject: exactly one wins');
    ok([ap1, rj1].some((r) => r.status === 409 && r.code === 'Extra.NotPending'), 'the other: 409 Extra.NotPending');

    const e2 = await pending();
    const [a, b] = await Promise.all([
      attempt('PUT', `/api/kitchen/extras/${e2}/approve`, fm, {}),
      attempt('PUT', `/api/kitchen/extras/${e2}/approve`, fm, {}),
    ]);
    log(`kx 16 approve∥approve: ${a.status} ${a.code ?? ''} / ${b.status} ${b.code ?? ''}; purchase orders on it: ${sql1(`select count(*) from inv."PurchaseOrders" where "SourceProductionOrderId"='${ctx.orderA}' and "Id"='${extraPo(e2)}'`)}`);
    eq([a.status, b.status].sort().join(','), '200,409', 'approve ∥ approve: one 200, one 409');
    eq(sql1(`select count(*) from kit."ProductionOrderLines" where "ExtraId"='${e2}'`), '1', 'one order line, not two');

    const e3 = await pending();
    const [ap3, ca3] = await Promise.all([
      attempt('PUT', `/api/kitchen/extras/${e3}/approve`, fm, {}),
      attempt('PUT', `/api/kitchen/extras/${e3}/cancel`, km, { reason: 'سباق الإلغاء والاعتماد' }),
    ]);
    const final = extraStatus(e3);
    log(`kx 16 approve∥cancel: approve ${ap3.status} ${ap3.code ?? ''} / cancel ${ca3.status} ${ca3.code ?? ''} -> status ${final}, lines ${sql1(`select count(*) from kit."ProductionOrderLines" where "ExtraId"='${e3}'`)}, live requests ${sql1(`select count(*) from kit."MaterialRequests" where "SourceExtraId"='${e3}' and "Status" in (1,2,3)`)}`);
    eq(ca3.status, 204, 'cancel always wins in the end (pending, or approved and unused)');
    ok(ap3.status === 200 || (ap3.status === 409 && ap3.code === 'Extra.NotPending'), 'approve: 200 before the cancel, or 409 after it');
    eq(final, EXTRA.Cancelled, 'final status Cancelled');
    eq(sql1(`select count(*) from kit."ProductionOrderLines" where "ExtraId"='${e3}'`), '0', 'no order line left (C9)');

    const tail = existsSync(logPath) ? readFileSync(logPath, 'utf8').slice(before) : '';
    eq((tail.match(/40P01/g) ?? []).length, 0, '40P01 in the API log since the races');
    for (const id of [e1, e2]) if (extraStatus(id) === EXTRA.Approved) await api('PUT', `/api/kitchen/extras/${id}/cancel`, km, { reason: 'تنظيف بعد السباق' }, [204]);
  });

  await s.proof(17, 'X-D12 + C5 (PO cancelled): a Ready order gets 3 ghee (1 from the kitchen, 2 to buy, 780 > 300) → FM approves → order AwaitingMaterials (system note); Inventory cancels the PO → SourceStatus PurchaseCancelled; reduce to 0.5 → 409 ReduceInvalid (min 1); reduce to 1 → the order is Ready again', async () => {
    await f.storeReceipt([[ctx.ghee, 1, 260]]);
    await f.toKitchen([[ctx.ghee, 1]]);
    const { order } = await readyOrder('جاهز C5');
    const created = await create(km, order, ctx.ghee, 3);
    const [, fk, fs, tp] = extraRow(created.id);
    log(`kx 17: split kitchen ${fk} store ${fs} purchase ${tp}`);
    eq(Number(fk), 1, 'kitchen part 1'); eq(Number(tp), 2, 'purchase 2');
    await api('PUT', `/api/kitchen/extras/${created.id}/approve`, fm, {});
    eq(f.status(order), ORDER.AwaitingMaterials, 'Ready → AwaitingMaterials');
    const note = sql1(`select coalesce("Note",'-')||' | '||coalesce("EmployeeId"::text,'system') from kit."ProductionOrderStatusHistory" where "OrderId"='${order}' order by "AtUtc" desc limit 1`);
    log(`kx 17: order history last row: ${note}`);
    ok(note.startsWith('extra KXR_') && note.endsWith('| system'), 'a system row «extra KXR_…»');
    const po = extraPo(created.id);
    await waitFor(() => sql1(`select 1 from inv."PurchaseOrders" where "Id"='${po}'`), 'PO');
    await api('PUT', `/api/inventory/purchase-orders/${po}/cancel`, km, { reason: 'KPROOF KX إلغاء أمر الشراء' }, [204]);
    await waitFor(() => sql1(`select "SourceStatus" from kit."ProductionExtras" where "Id"='${created.id}'`) === '1', 'PurchaseCancelled');
    eq(extraPo(created.id), '', 'the PO cleared'); eq(extraStatus(created.id), EXTRA.Approved, 'the extra is NOT cancelled');
    eq(f.status(order), ORDER.AwaitingMaterials, 'still waiting (the line needs 3)');
    const a = await attempt('PUT', `/api/kitchen/extras/${created.id}/reduce`, km, { quantity: 0.5, note: 'تخفيض أقل من الحد' });
    eq(a.status, 409, 'below the minimum'); eq(a.code, 'Extra.ReduceInvalid', 'code');
    log(`kx 17: reduce 0.5 detail: ${a.data?.detail}`);
    await api('PUT', `/api/kitchen/extras/${created.id}/reduce`, km, { quantity: 1, note: 'أُلغي الشراء؛ نكتفي بما في المطبخ' }, [204]);
    eq(sql1(`select "Quantity"||' | '||"FromKitchenQty"||' | '||"ToPurchaseQty" from kit."ProductionExtras" where "Id"='${created.id}'`), '1.000 | 1.000 | 0.000', 'extra 1 = kitchen 1');
    eq(sql1(`select "PlannedQty"||' | '||"ActualQty" from kit."ProductionOrderLines" where "ExtraId"='${created.id}'`), '1.000 | 1.000', 'line 1');
    await f.waitStatus(order, ORDER.Ready, 'Ready again');
  });

  await s.proof(18, 'R3 closed short: a Ready order gets 2 lemons to buy (0 left in the store) → approved → PO receives 1 and is closed short → extra 2 → 1 (purchase 1), line 1, an Extra request for 1; issued and received → Ready', async () => {
    ctx.basil = await f.product('ريحان KX');
    await f.receipt(f.ids.main, [[ctx.basil, 1, 400]]);
    const { order } = await readyOrder('جاهز R3');
    const created = await create(km, order, ctx.basil, 2);
    await api('PUT', `/api/kitchen/extras/${created.id}/approve`, fm, {});
    const po = extraPo(created.id);
    await f.readyPo(po);
    await f.receipt(f.ids.store, [[ctx.basil, 1, 400]], { purchaseOrderId: po, token: km });
    await poProcessed(po);
    await api('POST', `/api/inventory/purchase-orders/${po}/close-short`, km, { reason: 'KPROOF KX إغلاق ناقص' }, [204]);
    await waitFor(() => sql1(`select "SourceStatus" from kit."ProductionExtras" where "Id"='${created.id}'`) === '2', 'ClosedShort');
    const row = sql1(`select "Quantity"||' | '||"ToPurchaseQty" from kit."ProductionExtras" where "Id"='${created.id}'`);
    const line = sql1(`select "PlannedQty"||' | '||"ActualQty" from kit."ProductionOrderLines" where "ExtraId"='${created.id}'`);
    const hist = sql1(`select "Note" from kit."ProductionExtraStatusHistory" where "ExtraId"='${created.id}' and "Note" like 'أُغلق أمر الشراء ناقصًا%' order by "AtUtc" desc limit 1`);
    log(`kx 18: extra ${row}; line ${line}; history «${hist}»`);
    eq(row, '1.000 | 1.000', 'extra 1, purchase 1'); eq(line, '1.000 | 1.000', 'line 1');
    const req = await waitFor(() => sql1(`select "Id" from kit."MaterialRequests" where "SourceExtraId"='${created.id}' and "SourcePurchaseOrderId"='${po}'`), 'request for the received 1');
    eq(sql1(`select "RequestedQty" from kit."MaterialRequestLines" where "RequestId"='${req}'`), '1.000', 'request 1');
    await f.issueAndReceive(req);
    await f.waitStatus(order, ORDER.Ready, 'Ready');
  });

  await s.proof(19, 'C7: an extra\'s PO received after its order was cancelled → no request; SourceStatus ReceivedAfterClose; the goods stay in the store', async () => {
    const { order } = await readyOrder('ملغى C7');
    const created = await create(km, order, ctx.ghee, 2);
    await api('PUT', `/api/kitchen/extras/${created.id}/approve`, fm, {});
    const po = extraPo(created.id);
    await f.readyPo(po);
    await api('PUT', `/api/production-orders/${order}/cancel`, km, undefined, [204]);
    await f.receipt(f.ids.store, [[ctx.ghee, 2, 260]], { purchaseOrderId: po, token: km });
    await poProcessed(po);
    await waitFor(() => sql1(`select "SourceStatus" from kit."ProductionExtras" where "Id"='${created.id}'`) === '3', 'ReceivedAfterClose');
    eq(extraRequests(created.id, po), 0, 'no request');
    log(`kx 19: ${sql1(`select "Note" from kit."ProductionExtraStatusHistory" where "ExtraId"='${created.id}' order by "AtUtc" desc limit 1`)}`);
  });

  await s.proof(20, 'C6: Inventory rejects an Extra request → the order is MaterialsRejected; re-request by that request id → a new Extra request (same SourceExtraId), the order AwaitingMaterials', async () => {
    const { order } = await readyOrder('مرفوض C6');
    await f.storeReceipt([[ctx.spice, 3, 40]]);
    const created = await create(km, order, ctx.spice, 2);
    // 2 × 40 = 80 > 10% of this order's planned 1 rice × 100 = 100 → over the percentage (X-D2): the FM approves
    if (extraStatus(created.id) !== EXTRA.Approved) await api('PUT', `/api/kitchen/extras/${created.id}/approve`, fm, {});
    const req = extraRow(created.id)[4];
    eq(f.status(order), ORDER.AwaitingMaterials, 'waiting for the Extra request');
    await api('PUT', `/api/material-requests/${req}/reject`, admin, { reason: 'KPROOF KX رفض من المخزن' }, [204]);
    await f.waitStatus(order, ORDER.MaterialsRejected, 'MaterialsRejected');
    const res = await api('POST', `/api/production-orders/re-request?materialRequestId=${req}`, km, undefined);
    log(`kx 20: ${JSON.stringify(res)}`);
    eq(sql1(`select "Purpose"||' | '||"Status"||' | '||"SourceExtraId" from kit."MaterialRequests" where "Id"='${res.materialRequestId}'`), `5 | ${REQ.Submitted} | ${created.id}`, 'new Extra request');
    eq(f.status(order), ORDER.AwaitingMaterials, 'AwaitingMaterials');
    eq(sql1(`select count(*) from kit."ProductionOrderRequests" where "MaterialRequestId"='${req}' and "IsActive"`), '0', 'old link superseded');
  });

  await s.proof(21, 'R2: reduce an approved extra whose store request is still Submitted (5 spices → 2) → RequestedQty 5 → 2, and the store reservation falls by 3', async () => {
    await f.storeReceipt([[ctx.spice, 10, 40]]);
    const { order } = await readyOrder('تخفيض R2');
    const created = await create(km, order, ctx.spice, 5, { reasonCategory: 'MoreBeneficiaries' }, [201]);
    if (extraStatus(created.id) !== EXTRA.Approved) await api('PUT', `/api/kitchen/extras/${created.id}/approve`, fm, {});
    const req = extraRow(created.id)[4];
    const probe = async () => (await api('POST', '/api/kitchen/extras/preview', km, { productionOrderId: order, productId: ctx.spice, quantity: 1000, charge: null })).fromStore;
    const before = await probe();
    await api('PUT', `/api/kitchen/extras/${created.id}/reduce`, km, { quantity: 2, note: 'عدد مستفيدين أقل' }, [204]);
    const after = await probe();
    const requested = sql1(`select "RequestedQty" from kit."MaterialRequestLines" where "RequestId"='${req}'`);
    log(`kx 21: request line ${requested}; store available to a new extra ${before} → ${after}`);
    eq(requested, '2.000', 'RequestedQty 2'); eq(after - before, 3, 'reservation down by 3');
  });


  // ---------------- KX-A4: production, cost, cancellation, close ----------------
  await s.proof(22, 'FR-017.11: a pending extra blocks Produce → 409 Production.ExtrasPending naming its KXR_ number; rejected → Produce passes', async () => {
    const { order } = await readyOrder('محجوز A4');
    const pending = await create(km, order, ctx.ghee, 2);
    eq(extraStatus(pending.id), EXTRA.PendingApproval, 'pending');
    const a = await attempt('PUT', `/api/production-orders/${order}/produce`, km);
    log(`kx 22: ${a.status} ${a.code} «${a.data?.detail}»`);
    eq(a.status, 409, 'blocked'); eq(a.code, 'Production.ExtrasPending', 'code');
    ok(String(a.data?.detail).includes(pending.number), 'the detail names the extra');
    ok(String(a.data?.detail).includes('بانتظار الاعتماد'), 'the detail is Arabic (no Accept-Language)');
    await api('PUT', `/api/kitchen/extras/${pending.id}/reject`, fm, { note: 'لا حاجة' }, [204]);
    await f.produce(order);
    eq(f.status(order), ORDER.Produced, 'produced');
  });

  await s.proof(23, 'C4/R9: an order with a charged extra (1 spice @ 40) and an overhead extra (2 lemons @ 5, Packaging) → TotalCost 100 + 40 = 140, OverheadCost 10 outside it, MealBatch.UnitCost 140 ÷ 10 = 14; meal-cost = R1 = the season report delta', async () => {
    const season = f.ids.season;
    const seasonSummary = async () => (await api('GET', `/api/kitchen/reports/season/${season}`, km)).summary;
    const { order } = await readyOrder('تكلفة A4');
    await f.storeReceipt([[ctx.spice, 2, 40], [ctx.lemon, 4, 5]]);
    const charged = await create(km, order, ctx.spice, 1);
    if (extraStatus(charged.id) === EXTRA.PendingApproval) await api('PUT', `/api/kitchen/extras/${charged.id}/approve`, fm, {});
    const overhead = await create(km, order, ctx.lemon, 2, { reasonCategory: 'Packaging' });
    if (extraStatus(overhead.id) === EXTRA.PendingApproval) await api('PUT', `/api/kitchen/extras/${overhead.id}/approve`, fm, {});
    eq(sql1(`select "Charge" from kit."ProductionExtras" where "Id"='${overhead.id}'`), '2', 'Packaging defaults to kitchen overhead (X-D6)');
    for (const id of [charged.id, overhead.id]) await f.issueAndReceive(extraRow(id)[4]);
    await f.waitStatus(order, ORDER.Ready, 'Ready with both extras in the kitchen');
    const before = await seasonSummary();
    await f.produce(order);
    const after = await seasonSummary();
    const o = sql1(`select "TotalCost"||' | '||"ExtrasChargedCost"||' | '||"OverheadCost"||' | '||"EstimatedFullCost" from kit."ProductionOrders" where "Id"='${order}'`);
    const unit = sql1(`select "UnitCost" from kit."MealBatches" where "ProductionOrderId"='${order}'`);
    const cons = sql(`select "ProductId"='${ctx.lemon}' as lemon, "Quantity", "UnitValue", "ChargeToOverhead" from kit."ProductionConsumption" where "OrderId"='${order}' order by 1, 2`);
    log(`kx 23: order ${o}; MealBatch.UnitCost ${unit}; consumption ${cons.replace(/\n/g, ' // ')}`);
    eq(o, '140.0000 | 40.0000 | 10.0000 | 140.0000', 'TotalCost 140, charged 40, overhead 10, full 140');
    eq(Number(unit), 14, 'UnitCost 140 ÷ 10');
    ok(cons.includes('t | 2.000 | 5.0000 | t'), 'the lemons consumed, flagged overhead');
    const mc = await api('GET', `/api/production-orders/${order}/meal-cost`, km);
    const r1 = await api('GET', `/api/kitchen/reports/production/${order}`, km);
    log(`kx 23 meal-cost: batch ${mc.batchMoney}, computed ${mc.computedBatchMoney}, per meal ${mc.moneyPerMeal}, recipe ${mc.recipeMaterialsCost}, charged ${mc.extrasChargedCost}, overhead ${mc.extrasOverheadCost}, lines ${mc.lines.map((l) => `${l.batchQuantity}@${l.unitValue}`).join(',')}`);
    log(`kx 23 R1: full ${r1.cost.estimatedFullCost}, valued ${r1.cost.valuedCost}, recipe ${r1.cost.recipeMaterialsCost}, charged ${r1.cost.extrasChargedCost}, overhead ${r1.cost.extrasOverheadCost}; R1.mealCost.batchMoney ${r1.mealCost.batchMoney}`);
    log(`kx 23 season: actualCost ${before.actualCost} → ${after.actualCost}, estimatedFullCost ${before.estimatedFullCost} → ${after.estimatedFullCost}`);
    eq(mc.computedBatchMoney, 140, 'meal-cost batch money'); eq(mc.moneyPerMeal, 14, 'per meal (overhead excluded)');
    eq(mc.recipeMaterialsCost, 100, 'recipe'); eq(mc.extrasChargedCost, 40, 'charged'); eq(mc.extrasOverheadCost, 10, 'overhead');
    ok(!mc.lines.some((l) => l.productId === ctx.lemon), 'the overhead lemons are not a meal-cost line');
    eq(r1.cost.estimatedFullCost, 140, 'R1 full'); eq(r1.cost.recipeMaterialsCost, 100, 'R1 recipe'); eq(r1.cost.extrasChargedCost, 40, 'R1 charged');
    eq(r1.cost.extrasOverheadCost, 10, 'R1 overhead'); eq(r1.mealCost.batchMoney, 140, 'R1 meal cost');
    eq(Math.round((after.actualCost - before.actualCost) * 100) / 100, 140, 'season actual cost moved by the order\'s 140');
    eq(Math.round((after.estimatedFullCost - before.estimatedFullCost) * 100) / 100, 140, 'season full cost moved by 140, not 150');
    ctx.costOrder = order;
  });

  await s.proof(24, 'Redaction: the Cook gets 403 on meal-cost and sees the extras without their value', async () => {
    eq((await attempt('GET', `/api/production-orders/${ctx.costOrder}/meal-cost`, cook)).status, 403, 'cook meal-cost');
    const list = await api('GET', `/api/kitchen/extras?productionOrderId=${ctx.costOrder}&status=all`, cook);
    log(`kx 24: cook sees ${list.length} extras, estimatedValue ${list.map((e) => e.estimatedValue).join(',')}`);
    ok(list.length === 2 && list.every((e) => e.estimatedValue === null), 'values hidden');
    const kmList = await api('GET', `/api/kitchen/extras?productionOrderId=${ctx.costOrder}&status=all`, km);
    ok(kmList.every((e) => e.estimatedValue !== null), 'the KitchenManager sees them');
  });

  await s.proof(25, 'Cancel an order → its pending and approved extras Cancelled (system), the approved one\'s Submitted request Cancelled', async () => {
    const { order } = await readyOrder('إلغاء A4');
    await f.storeReceipt([[ctx.lemon, 2, 5]]);
    const approved = await create(km, order, ctx.lemon, 1, { reasonCategory: 'Packaging' });
    if (extraStatus(approved.id) === EXTRA.PendingApproval) await api('PUT', `/api/kitchen/extras/${approved.id}/approve`, fm, {});
    const pending = await create(km, order, ctx.ghee, 2);
    const req = extraRow(approved.id)[4];
    await api('PUT', `/api/production-orders/${order}/cancel`, km, undefined, [204]);
    const rows = sql(`select "Number"||' '||"Status"||' '||coalesce((select "Note" from kit."ProductionExtraStatusHistory" h where h."ExtraId"=e."Id" order by "AtUtc" desc limit 1),'')||' '||coalesce((select coalesce("EmployeeId"::text,'system') from kit."ProductionExtraStatusHistory" h where h."ExtraId"=e."Id" order by "AtUtc" desc limit 1),'')
      from kit."ProductionExtras" e where "ProductionOrderId"='${order}' order by "Number"`);
    log(`kx 25: ${rows.replace(/\n/g, ' // ')}; request ${sql1(`select "Status" from kit."MaterialRequests" where "Id"='${req}'`)}`);
    eq(extraStatus(approved.id), EXTRA.Cancelled, 'approved → cancelled'); eq(extraStatus(pending.id), EXTRA.Cancelled, 'pending → cancelled');
    eq(sql1(`select "Status" from kit."MaterialRequests" where "Id"='${req}'`), String(REQ.Cancelled), 'its request cancelled');
    ok(rows.split('\n').every((r) => r.includes('أُلغي أمر الإنتاج system')), 'system rows with the note');
  });

  await s.proof(26, 'Close: a plan with a pending extra → 409 Extra.PendingOnPlan; the season close-check lists it (PendingExtra) and an extra\'s open PO (OpenPurchaseOrder, C8)', async () => {
    const pending = await create(km, ctx.orderB, ctx.ghee, 2);
    const a = await attempt('PUT', `/api/production-plans/${ctx.plan}/close`, km);
    eq(a.status, 409, 'plan close'); eq(a.code, 'Extra.PendingOnPlan', 'code');
    const check = await api('GET', `/api/kitchen/seasons/${f.ids.season}/close-check`, km);
    const blockers = check.blockers ?? check;
    const kinds = blockers.filter((b) => b.kind === 'PendingExtra' || (b.kind === 'OpenPurchaseOrder' && b.documentId === ctx.gheePo));
    log(`kx 26: ${kinds.map((b) => `${b.kind}/${b.action} ${b.number}`).join(' // ')}`);
    ok(blockers.some((b) => b.kind === 'PendingExtra' && b.documentId === pending.id), 'the pending extra is a blocker');
    const openExtraPo = sql1(`select e."PurchaseOrderId" from kit."ProductionExtras" e join inv."PurchaseOrders" p on p."Id"=e."PurchaseOrderId"
      where e."KitchenId"='${f.ids.kitchen}' and p."Status" in (1,2,3) limit 1`);
    ok(openExtraPo, 'an extra with an open purchase order exists in this run');
    ok(blockers.some((b) => b.kind === 'OpenPurchaseOrder' && b.documentId === openExtraPo), 'the extra\'s open PO is listed (C8)');
    await api('PUT', `/api/kitchen/extras/${pending.id}/reject`, fm, { note: 'تنظيف' }, [204]);
  });

  // ---------------- KX-A5: reports and badges ----------------
  const report = (q, token = km) => api('GET', `/api/kitchen-reports/extras?${q}`, token);
  const row = (r, meal, product) => r.items.find((x) => x.mealId === meal && x.productId === product);

  await s.proof(27, 'X-D11: three approved extras of the same material on one meal within 30 days → «اقتراح تحديث الوصفة» (report row + the meal\'s frequentExtras); two are not enough', async () => {
    await f.storeReceipt([[ctx.lemon, 10, 5]]);
    const { order, meal } = await readyOrder('تكرار A5');
    ctx.repeatMeal = meal; ctx.repeatOrder = order;
    // 1 lemon × 5 = 5 ≤ 300 and ≤ 10% of 1 rice × 100 → each is approved by the system (Packaging → kitchen overhead)
    for (let i = 0; i < 2; i += 1) await create(km, order, ctx.lemon, 1, { reasonCategory: 'Packaging' });
    const two = row(await report(`mealId=${meal}`), meal, ctx.lemon);
    log(`kx 27 after 2: ${JSON.stringify(two)}`);
    eq(two.extras, 2, 'two approved'); eq(two.suggestRecipeUpdate, false, 'two are not a repeat');
    await create(km, order, ctx.lemon, 1, { reasonCategory: 'Packaging' });
    const three = row(await report(`mealId=${meal}`), meal, ctx.lemon);
    log(`kx 27 after 3: ${JSON.stringify(three)}`);
    eq(three.extras, 3, 'three approved'); eq(three.quantity, 3, 'quantity 3'); eq(three.value, 15, 'value 3 × 5');
    eq(three.reason, 'Packaging', 'reason'); eq(three.charge, 'KitchenOverhead', 'charge'); eq(three.suggestRecipeUpdate, true, 'flagged');
    const detail = await api('GET', `/api/meals/${meal}`, km);
    log(`kx 27 meal: ${JSON.stringify(detail.frequentExtras)}`);
    ok(detail.frequentExtras.some((x) => x.productId === ctx.lemon && x.count === 3), 'the meal suggests the lemons');
    const other = await api('GET', `/api/meals/${ctx.mealB}`, km);
    ok(!other.frequentExtras.some((x) => x.productId === ctx.lemon), 'not on a meal with fewer extras');
  });

  await s.proof(28, 'FR-017.15: the report totals for this kitchen = a SQL sum over its approved extras; the source-status columns = SQL counts; the Cook sees no value', async () => {
    const r = await report(`kitchenId=${f.ids.kitchen}&pageSize=200`);
    const [n, qty, value] = sql1(`select count(*), coalesce(sum("Quantity"),0), coalesce(sum(coalesce("EstimatedValue",0)),0) from kit."ProductionExtras"
      where "KitchenId"='${f.ids.kitchen}' and "Status"=2`).split(' | ');
    const src = sql1(`select count(*) filter (where "SourceStatus"=3)||' | '||count(*) filter (where "SourceStatus"=2)||' | '||count(*) filter (where "SourceStatus"=1)
      from kit."ProductionExtras" where "KitchenId"='${f.ids.kitchen}'`);
    const sum = (k) => r.items.reduce((a, x) => a + x[k], 0);
    log(`kx 28: report ${r.totalCount} rows, extras ${r.totalExtras}, quantity ${r.totalQuantity}, value ${r.totalValue}; SQL ${n} / ${qty} / ${value}; source ${sum('receivedAfterClose')} | ${sum('closedShort')} | ${sum('purchaseCancelled')} vs SQL ${src}`);
    eq(r.totalExtras, Number(n), 'count'); eq(r.totalQuantity, Number(qty), 'quantity'); eq(r.totalValue, Number(value), 'value');
    eq(r.items.length, r.totalCount, 'one page holds every row');
    eq(`${sum('receivedAfterClose')} | ${sum('closedShort')} | ${sum('purchaseCancelled')}`, src, 'source-status counts');
    const c = await report(`kitchenId=${f.ids.kitchen}&pageSize=200`, cook);
    ok(c.totalValue === null && c.items.every((x) => x.value === null), 'the Cook sees no value');
    eq(c.totalExtras, r.totalExtras, 'same rows for the Cook');
  });

  await s.proof(29, 'Export: format=csv → Arabic labels (no Latin enum word), «نعم» on the flagged row; the Cook (no Reports.Export) → 403; format=xml → 400 Report.FormatInvalid', async () => {
    const r = await request('GET', `/api/kitchen-reports/extras?mealId=${ctx.repeatMeal}&format=csv`, { token: km });
    const text = String(r.data);
    log(`kx 29: ${r.status} ${text.replace(/\r?\n/g, ' // ')}`);
    eq(r.status, 200, 'csv');
    ok(text.includes('تغليف') && text.includes('مصروفات المطبخ العامة') && text.includes('نعم'), 'Arabic labels + flag');
    ok(!/Packaging|KitchenOverhead|SponsorTaste|True|False/.test(text), 'no Latin enum word');
    eq((await attempt('GET', `/api/kitchen-reports/extras?format=csv`, cook)).status, 403, 'cook export');
    eq((await attempt('GET', `/api/kitchen-reports/extras?export=true`, cook)).code, 'Report.ExportNotPermitted', 'cook export=true');
    const x = await attempt('GET', `/api/kitchen-reports/extras?format=xml`, km);
    eq(x.status, 400, 'xml'); eq(x.code, 'Report.FormatInvalid', 'xml code');
  });

  await s.proof(30, 'R1: the order\'s extras section (3 lemons, by number) and its CSV section; an order without extras has no "extras" key (R4)', async () => {
    const r1 = await api('GET', `/api/kitchen/reports/production/${ctx.repeatOrder}`, km);
    log(`kx 30: ${r1.extras.map((e) => `${e.number} ${e.quantity} ${e.reason}/${e.charge} ${e.status} ${e.estimatedValue}`).join(' // ')}`);
    eq(r1.extras.length, 3, 'three extras'); ok(r1.extras.every((e) => e.status === 'Approved' && e.estimatedValue === 5), 'approved, value 5 each');
    const csv = await request('GET', `/api/kitchen/reports/production/${ctx.repeatOrder}/csv?section=extras`, { token: km });
    const lines = String(csv.data).replace(/^\uFEFF/, '').trim().split(/\r?\n/);
    log(`kx 30 csv: ${lines.join(' // ')}`);
    eq(lines.length, 4, 'header + 3'); ok(r1.extras.every((e) => lines.some((l) => l.startsWith(e.number))), 'every KXR_ number');
    ok(lines.slice(1).every((l) => l.includes('تغليف') && l.includes('معتمدة')), 'Arabic reason and status');
    const plain = ctx.kitchenBOrder; // kitchen B's order (proof 8) has no extra
    eq(sql1(`select count(*) from kit."ProductionExtras" where "ProductionOrderId"='${plain}'`), '0', 'kitchen B order has no extra');
    const raw = await request('GET', `/api/kitchen/reports/production/${plain}`, { token: admin });
    ok(raw.status === 200 && !('extras' in raw.data), `order ${plain} without extras: no "extras" key`);
  });

  await s.proof(31, 'Dashboard + badge + search: counts = SQL; the PurchaseCancelled extras in "needs action"; the FinanceManager\'s badge counts every kitchen\'s pending (C1), the KitchenManager\'s 0; KXR_ found by number', async () => {
    const pending = await create(km, ctx.repeatOrder, ctx.ghee, 2); // 520 > 300 → pending
    eq(extraStatus(pending.id), EXTRA.PendingApproval, 'pending');
    const d = await api('GET', `/api/kitchen-dashboard?kitchenId=${f.ids.kitchen}`, km);
    const [p, pc] = sql1(`select count(*) filter (where "Status"=1), count(*) filter (where "Status"=2 and "SourceStatus"=1 and "SourceResolvedAtUtc" is null) from kit."ProductionExtras" where "KitchenId"='${f.ids.kitchen}'`).split(' | ');
    log(`kx 31 dashboard: pending ${d.extrasPendingApproval}, purchase cancelled ${d.extrasPurchaseCancelled}, needs action ${d.extrasNeedingAction.map((x) => `${x.number}/${x.productionOrderNumber}`).join(',')}; SQL ${p} / ${pc}`);
    eq(d.extrasPendingApproval, Number(p), 'pending'); eq(d.extrasPurchaseCancelled, Number(pc), 'purchase cancelled');
    eq(d.extrasNeedingAction.length, Math.min(Number(pc), 20), 'needs-action list');
    ok(d.extrasNeedingAction.every((x) => x.sourceStatus === 'PurchaseCancelled'), 'every row is a cancelled purchase');
    const fmBadge = await api('GET', '/api/kitchen/extras/badge', fm);
    const kmBadge = await api('GET', '/api/kitchen/extras/badge', km);
    const allPending = Number(sql1(`select count(*) from kit."ProductionExtras" where "Status"=1`));
    log(`kx 31 badge: FM ${JSON.stringify(fmBadge)} (SQL pending everywhere ${allPending}); KM ${JSON.stringify(kmBadge)}`);
    eq(fmBadge.pendingApproval, allPending, 'FM pending = every kitchen'); eq(kmBadge.pendingApproval, 0, 'KM is not an approver');
    const kmAll = await api('GET', '/api/kitchen-dashboard', km);
    eq(kmBadge.needsAction, kmAll.extrasPurchaseCancelled, 'KM needs action = its kitchens');
    const hit = await api('GET', `/api/search?q=${encodeURIComponent(pending.number)}`, fm);
    const docs = hit.groups.find((g) => g.key === 'documents');
    log(`kx 31 search: ${JSON.stringify(docs?.items)}`);
    ok(docs?.items.some((i) => i.id === pending.id && i.kind === 'production-extra' && i.labelAr === pending.number), 'the FM finds the extra by number');
    const cookHit = await api('GET', `/api/search?q=${encodeURIComponent(pending.number)}`, cook);
    ok((cookHit.groups.find((g) => g.key === 'documents')?.items ?? []).some((i) => i.id === pending.id), 'the Cook (View, staffed) finds it too');
    await api('PUT', `/api/kitchen/extras/${pending.id}/reject`, fm, { note: 'تنظيف' }, [204]);
  });

  // ---------------- KX-A6: scenario H (FRS), end to end ----------------
  await s.proof(32, 'Scenario H: «أرز بالدجاج» + «سلطة خضراء» released; empty submit → 400; 2 kg spices approved at once (an Extra request line); 2 kg ghee (0 available, 520) → FM → a PO of 2; both Extra order lines; no produce until the ghee is received and issued; then produce → both consumed under the rice meal, its per-meal cost includes them, the salad unaffected', async () => {
    const gheeH = await f.product('سمن سيناريو H');
    await f.receipt(f.ids.main, [[gheeH, 1, 260]]); // priced 260, nothing in the kitchen or its store
    await f.storeReceipt([[ctx.rice, 30, 100], [ctx.spice, 2, 40]]);
    const rice = await f.meal('أرز بالدجاج H', [[ctx.rice, 10]]);
    const salad = await f.meal('سلطة خضراء H', [[ctx.rice, 1]]);
    const plan = await f.plan([[rice, 10], [salad, 10]]);
    await f.release(plan);
    const orderOf = (meal) => sql1(`select o."Id" from kit."ProductionOrders" o join kit."ProductionPlanLines" l on l."Id"=o."PlanLineId" where l."PlanId"='${plan}' and o."MealId"='${meal}'`);
    const [orderRice, orderSalad] = [orderOf(rice), orderOf(salad)];
    const meals = await api('GET', `/api/kitchen/lookups/production-meals?planId=${plan}`, km);
    eq(meals.length, 2, 'the request\'s two meals');

    const before = sql1(`select count(*) from kit."ProductionExtras"`);
    const zero = '00000000-0000-0000-0000-000000000000';
    const empty = await attempt('POST', '/api/kitchen/extras', km, { productionOrderId: zero, productId: ctx.spice, quantity: 2, reasonCategory: null, reasonText: null, charge: null, planId: plan });
    log(`kx 32 empty submit (no meal, no reason): ${empty.status} ${empty.code} ${JSON.stringify(empty.data?.errors)}`);
    eq(empty.status, 400, 'blocked'); ok(empty.data?.errors?.ProductionOrderId?.[0] === 'اختر الوجبة (أمر الإنتاج).', 'the missing meal is named');
    const noReason = await attempt('POST', '/api/kitchen/extras', km, body(orderRice, ctx.spice, 2, { reasonCategory: null, reasonText: '' }));
    eq(noReason.status, 400, 'no reason'); eq(noReason.code, 'Extra.ReasonRequired', 'the missing reason is named');
    eq(sql1(`select count(*) from kit."ProductionExtras"`), before, 'nothing written');

    const spice = await create(km, orderRice, ctx.spice, 2, { planId: plan, charge: 'Production' });
    eq(spice.status, 'Approved', 'spices approved at once');
    const spiceReq = extraRow(spice.id)[4];
    eq(sql1(`select r."Purpose"||' | '||l."ProductId"||' | '||l."RequestedQty"||' | '||l."ExtraId" from kit."MaterialRequestLines" l join kit."MaterialRequests" r on r."Id"=l."RequestId" where r."Id"='${spiceReq}'`),
      `5 | ${ctx.spice} | 2.000 | ${spice.id}`, 'an Extra issue line for 2 spices');
    const ghee = await create(km, orderRice, gheeH, 2, { planId: plan, charge: 'Production' });
    eq(ghee.status, 'PendingApproval', 'the ghee goes to the finance manager');
    eq(Number(extraRow(ghee.id)[3]), 2, 'all 2 kg to purchase'); eq(Number(extraRow(ghee.id)[8]), 520, 'value 520');
    await api('PUT', `/api/kitchen/extras/${ghee.id}/approve`, fm, { note: 'سيناريو H' });
    const po = extraPo(ghee.id);
    await waitFor(() => sql1(`select "Quantity" from inv."PurchaseOrderLines" where "PurchaseOrderId"='${po}' and "ProductId"='${gheeH}'`) === '2.000', 'PO line 2 ghee');
    eq(sql(`select "ProductId" from kit."ProductionOrderLines" where "OrderId"='${orderRice}' and "IsExtra" order by 1`).split('\n').sort().join(','),
      [ctx.spice, gheeH].sort().join(','), 'both are Extra lines of the rice order');
    eq(sql1(`select count(*) from kit."ProductionOrderLines" where "OrderId"='${orderSalad}' and "IsExtra"`), '0', 'the salad has none');

    const blocked = await attempt('PUT', `/api/production-orders/${orderRice}/produce`, km);
    log(`kx 32 produce before the ghee: ${blocked.status} ${blocked.code} (order ${f.status(orderRice)})`);
    eq(blocked.status, 409, 'cannot complete before the ghee is received and issued');

    await f.readyPo(po);
    await f.receipt(f.ids.store, [[gheeH, 2, 260]], { purchaseOrderId: po, token: km });
    await waitFor(() => extraRequests(ghee.id, po) === 1, 'ghee Extra request');
    const open = () => sql(`select distinct r."Id" from kit."MaterialRequests" r join kit."ProductionOrderRequests" x on x."MaterialRequestId"=r."Id" and x."IsActive"
      where x."ProductionOrderId" in ('${orderRice}','${orderSalad}') and r."Status" in (2,3)`).split('\n').filter(Boolean);
    for (const req of open()) await f.issueAndReceive(req);
    await f.waitStatus(orderRice, ORDER.Ready, 'rice Ready'); await f.waitStatus(orderSalad, ORDER.Ready, 'salad Ready');

    await f.produce(orderRice); await f.produce(orderSalad);
    const cons = (o) => sql(`select "ProductId"||':'||sum("Quantity") from kit."ProductionConsumption" where "OrderId"='${o}' group by "ProductId" order by 1`).replace(/\n/g, ', ');
    const costRow = (o) => sql1(`select "TotalCost"||' | '||coalesce("ExtrasChargedCost"::text,'null')||' | '||coalesce("OverheadCost"::text,'null') from kit."ProductionOrders" where "Id"='${o}'`);
    const mcRice = await api('GET', `/api/production-orders/${orderRice}/meal-cost`, km);
    const mcSalad = await api('GET', `/api/production-orders/${orderSalad}/meal-cost`, km);
    log(`kx 32 rice: consumption ${cons(orderRice)}; TotalCost | charged | overhead ${costRow(orderRice)}; per meal ${mcRice.moneyPerMeal} (recipe ${mcRice.recipeMaterialsCost}, extras ${mcRice.extrasChargedCost})`);
    log(`kx 32 salad: consumption ${cons(orderSalad)}; ${costRow(orderSalad)}; per meal ${mcSalad.moneyPerMeal}; split fields ${JSON.stringify([mcSalad.recipeMaterialsCost, mcSalad.extrasChargedCost])}`);
    ok(cons(orderRice).includes(`${ctx.spice}:2.000`) && cons(orderRice).includes(`${gheeH}:2.000`), 'spices and ghee consumed under the rice meal');
    eq(costRow(orderRice), '1600.0000 | 600.0000 | 0.0000', 'rice: 10 × 100 + 2 × 40 + 2 × 260');
    eq(mcRice.moneyPerMeal, 160, 'per meal 1600 ÷ 10'); eq(mcRice.extrasChargedCost, 600, 'extras 600');
    eq(cons(orderSalad), `${ctx.rice}:1.000`, 'the salad consumed only its rice');
    ok(costRow(orderSalad).endsWith('| null | null') && mcSalad.extrasChargedCost === undefined, 'the salad carries no extras split');
    eq(mcSalad.moneyPerMeal, 10, 'salad per meal 1 × 100 ÷ 10');
  });

  // ---------------- KXF-1: one source of truth for an extra's requests (H1, M3, M4, L5, F1, F3, F6, F10) ----------------
  const approveIfPending = async (id) => { if (extraStatus(id) !== EXTRA.Approved) await api('PUT', `/api/kitchen/extras/${id}/approve`, fm, {}); };
  /** The extra's requests as «side | status | requested | issued» rows, oldest first. */
  const sides = (id) => sql(`select coalesce(r."SourcePurchaseOrderId"::text,'store')||' | '||r."Status"||' | '||l."RequestedQty"||' | '||l."IssuedQty"
    from kit."MaterialRequests" r join kit."MaterialRequestLines" l on l."RequestId"=r."Id" where r."SourceExtraId"='${id}' order by r."Number"`).split('\n').filter(Boolean)
    .map((l) => l.split(' | ')).map(([side, status, req, iss]) => ({ side: side === 'store' ? 'store' : 'purchase', status: Number(status), requested: Number(req), issued: Number(iss) }));
  const liveRequested = (id) => sides(id).filter((r) => [REQ.Draft, REQ.Submitted, REQ.PartiallyIssued].includes(r.status)).reduce((a, r) => a + r.requested, 0);
  const qty = (id) => sql1(`select "Quantity"||' | '||"FromKitchenQty"||' | '||"FromStoreQty"||' | '||"ToPurchaseQty" from kit."ProductionExtras" where "Id"='${id}'`);
  const detailOf = (id) => api('GET', `/api/kitchen/extras/${id}`, km);
  const cancelPo = async (id, po) => {
    await api('PUT', `/api/inventory/purchase-orders/${po}/cancel`, km, { reason: 'KPROOF KXF إلغاء أمر الشراء' }, [204]);
    await waitFor(() => sql1(`select coalesce("SourceStatus"::text,'') from kit."ProductionExtras" where "Id"='${id}'`) === '1', 'PurchaseCancelled');
  };

  // Scenario H (32) used up the kitchen's rice; every KXF order below is a readyOrder (1 rice from the kitchen).
  await f.storeReceipt([[ctx.rice, 20, 100]]);
  await f.toKitchen([[ctx.rice, 12]]);

  await s.proof(33, 'kxf1 a (H1): an all-purchase extra of 6, received in full → a purchase-side request for 6; reduce to 4 → that request is LOWERED to 4 (Submitted), not cancelled; ToPurchase 4; detail receivedSurplusQty 2 (F10), reduceMinimum 0', async () => {
    const p = await f.product('زعفران KXF-a');
    await f.receipt(f.ids.main, [[p, 1, 50]]);
    const { order } = await readyOrder('KXF-a');
    const e = await create(km, order, p, 6);
    await approveIfPending(e.id);
    const po = extraPo(e.id);
    await f.readyPo(po);
    await f.receipt(f.ids.store, [[p, 6, 50]], { purchaseOrderId: po, token: km });
    await poProcessed(po);
    await waitFor(() => extraRequests(e.id, po) === 1, 'purchase-side request');
    log(`kxf1 a before: ${JSON.stringify(sides(e.id))}; extra ${qty(e.id)}`);
    await api('PUT', `/api/kitchen/extras/${e.id}/reduce`, km, { quantity: 4, note: 'خفّض الراعي الكمية' }, [204]);
    const after = sides(e.id); const d = await detailOf(e.id);
    log(`kxf1 a after: ${JSON.stringify(after)}; extra ${qty(e.id)}; detail surplus ${d.receivedSurplusQty}, minimum ${d.reduceMinimum}, received ${d.receivedQty}`);
    eq(after.length, 1, 'one request'); eq(after[0].side, 'purchase', 'purchase side');
    eq(after[0].status, REQ.Submitted, 'still Submitted - lowered, not cancelled'); eq(after[0].requested, 4, 'requested 4');
    eq(qty(e.id), '4.000 | 0.000 | 0.000 | 4.000', 'extra 4 = purchase 4');
    eq(d.receivedSurplusQty, 2, 'surplus 6 − 4 stays in the store'); eq(d.reduceMinimum, 0, 'minimum = issued 0 + kitchen 0');
  });

  await s.proof(34, 'kxf1 b + f (F1): store 4 + purchase 6 (not received); reduce to 5 → store request 4, ToPurchase 1 (total 5); receive the 6 → the purchase-side request = 1, the order line 5; surplus 5', async () => {
    const p = await f.product('هيل KXF-b');
    await f.storeReceipt([[p, 4, 30]]);
    const { order } = await readyOrder('KXF-b');
    const e = await create(km, order, p, 10);
    await approveIfPending(e.id);
    eq(qty(e.id), '10.000 | 0.000 | 4.000 | 6.000', 'split store 4 + purchase 6');
    await api('PUT', `/api/kitchen/extras/${e.id}/reduce`, km, { quantity: 5, note: 'عدد أقل' }, [204]);
    const mid = sides(e.id);
    log(`kxf1 b after reduce: ${JSON.stringify(mid)}; extra ${qty(e.id)}`);
    eq(qty(e.id), '5.000 | 0.000 | 4.000 | 1.000', 'extra 5 = store 4 + purchase 1');
    eq(liveRequested(e.id) + 1, 5, 'requested 4 + still to buy 1 = 5');
    const po = extraPo(e.id);
    await f.readyPo(po);
    await f.receipt(f.ids.store, [[p, 6, 30]], { purchaseOrderId: po, token: km });
    await poProcessed(po);
    await waitFor(() => extraRequests(e.id, po) === 1, 'purchase-side request');
    const after = sides(e.id); const d = await detailOf(e.id);
    const line = sql1(`select "PlannedQty"||' | '||"ActualQty" from kit."ProductionOrderLines" where "ExtraId"='${e.id}'`);
    log(`kxf1 f after receipt: ${JSON.stringify(after)}; line ${line}; surplus ${d.receivedSurplusQty}`);
    eq(after.find((r) => r.side === 'purchase').requested, 1, 'F1: purchase-side request 1, not 6');
    eq(liveRequested(e.id), 5, 'requested in total 5'); eq(line, '5.000 | 5.000', 'line 5');
    eq(d.receivedSurplusQty, 5, 'surplus 6 − 1');
  });

  await s.proof(35, 'kxf1 c + d (M3, M4): store-only extra of 5, rejected by Inventory; reduce to 3; re-request → the new request = 3 (the new outstanding, not the old remainder 5); reduce to 2 → lowered 3 → 2, nothing ever raised', async () => {
    const p = await f.product('قرفة KXF-c');
    await f.storeReceipt([[p, 5, 30]]);
    const { order } = await readyOrder('KXF-c');
    const e = await create(km, order, p, 5);
    await approveIfPending(e.id);
    const req = extraRow(e.id)[4];
    await api('PUT', `/api/material-requests/${req}/reject`, admin, { reason: 'KPROOF KXF رفض' }, [204]);
    await f.waitStatus(order, ORDER.MaterialsRejected, 'MaterialsRejected');
    await api('PUT', `/api/kitchen/extras/${e.id}/reduce`, km, { quantity: 3, note: 'عدد أقل' }, [204]);
    const rr = await api('POST', `/api/production-orders/re-request?materialRequestId=${req}`, km, undefined);
    const newLine = Number(sql1(`select "RequestedQty" from kit."MaterialRequestLines" where "RequestId"='${rr.materialRequestId}'`));
    log(`kxf1 c: after reduce + re-request ${JSON.stringify(sides(e.id))}; extra ${qty(e.id)}`);
    eq(newLine, 3, 'c: re-request sized from the new outstanding (3)');
    eq(extraRow(e.id)[4], req, 'MaterialRequestId stays the approval request (H1)');
    const history = [];
    await api('PUT', `/api/kitchen/extras/${e.id}/reduce`, km, { quantity: 2, note: 'أقل أيضًا' }, [204]);
    history.push(liveRequested(e.id));
    log(`kxf1 d: after reduce to 2 ${JSON.stringify(sides(e.id))}; live requested ${history}`);
    eq(Number(sql1(`select "RequestedQty" from kit."MaterialRequestLines" where "RequestId"='${rr.materialRequestId}'`)), 2, 'd: lowered 3 → 2');
    ok(sides(e.id).every((r) => r.requested <= 5), 'd: no line was ever raised above its original quantity');
    eq(liveRequested(e.id), 2, 'live requested = the extra (2)');
  });

  await s.proof(36, 'F3: store 5, 3 issued, the request closed; reduce to 2 → 409 Extra.ReduceInvalid with minimum 3 (issued on a Closed request still counts)', async () => {
    const p = await f.product('كمون KXF-g');
    await f.storeReceipt([[p, 5, 30]]);
    const { order } = await readyOrder('KXF-g');
    const e = await create(km, order, p, 5);
    await approveIfPending(e.id);
    const req = extraRow(e.id)[4];
    const issueId = (await api('POST', '/api/inventory/kitchen-issues', km, { warehouseId: f.ids.store, kitchenId: f.ids.kitchen, requestId: req })).id;
    await api('POST', `/api/inventory/kitchen-issues/${issueId}/items`, km, { productId: p, quantity: 3, overrideBatchId: null });
    await api('PUT', `/api/inventory/kitchen-issues/${issueId}/confirm`, km, undefined, [204]);
    await waitFor(() => sql1(`select "IssuedQty" from kit."MaterialRequestLines" where "RequestId"='${req}'`) === '3.000', 'issued 3');
    await api('PUT', `/api/material-requests/${req}/close`, km, undefined, [204]);
    eq(sides(e.id)[0].status, REQ.Closed, 'request Closed');
    const a = await attempt('PUT', `/api/kitchen/extras/${e.id}/reduce`, km, { quantity: 2, note: 'تخفيض' });
    log(`kxf1 F3: ${a.status} ${a.code} «${a.data?.detail}»`);
    eq(a.status, 409, 'refused'); eq(a.code, 'Extra.ReduceInvalid', 'code');
    ok(String(a.data?.detail).includes('3'), 'minimum 3 in the message');
    eq((await detailOf(e.id)).reduceMinimum, 3, 'detail minimum 3');
  });

  await s.proof(37, 'kxf1 e + F6: store 2 + purchase 3; a PARTIAL receipt (1 of 3) is cancelled, then the PO → PurchaseCancelled; reduce to 3 → 409 (maximum = kitchen 0 + store 2 + purchase held 0); reduce to 2 → ToPurchase 0', async () => {
    const p = await f.product('زنجبيل KXF-e');
    await f.storeReceipt([[p, 2, 30]]);
    const { order } = await readyOrder('KXF-e');
    const e = await create(km, order, p, 5);
    await approveIfPending(e.id);
    eq(qty(e.id), '5.000 | 0.000 | 2.000 | 3.000', 'store 2 + purchase 3');
    const po = extraPo(e.id);
    await f.readyPo(po);
    const partial = await f.receipt(f.ids.store, [[p, 1, 30]], { purchaseOrderId: po, token: km });
    await api('PUT', `/api/inventory/receipts/${partial}/cancel`, km, { reason: 'KPROOF KXF إلغاء الاستلام الجزئي' }, [204]);
    await cancelPo(e.id, po);
    eq(extraRequests(e.id, po), 0, 'no purchase-side request (never fully received)');
    const a = await attempt('PUT', `/api/kitchen/extras/${e.id}/reduce`, km, { quantity: 3, note: 'أُلغي الشراء' });
    log(`kxf1 e: reduce 3 → ${a.status} ${a.code} «${a.data?.detail}»`);
    eq(a.status, 409, 'above the maximum'); eq(a.code, 'Extra.ReduceInvalid', 'code'); ok(String(a.data?.detail).includes('2'), 'maximum 2 in the message');
    await api('PUT', `/api/kitchen/extras/${e.id}/reduce`, km, { quantity: 2, note: 'أُلغي الشراء؛ نكتفي بالمخزن' }, [204]);
    log(`kxf1 e: after reduce 2 ${qty(e.id)}; ${JSON.stringify(sides(e.id))}`);
    eq(qty(e.id), '2.000 | 0.000 | 2.000 | 0.000', 'ToPurchase 0');
  });

  await s.proof(38, 'kxf1 e (L5): a purchase of 6 received in full (request 6), the receipt cancelled and the PO cancelled (pointer cleared); reduce to 4 → the purchase-side request 4, ToPurchase 4; cancel the extra → 409 Extra.AlreadyInUse (the receipt is in the request history)', async () => {
    const p = await f.product('كركم KXF-e2');
    await f.receipt(f.ids.main, [[p, 1, 30]]);
    const { order } = await readyOrder('KXF-e2');
    const e = await create(km, order, p, 6);
    await approveIfPending(e.id);
    const po = extraPo(e.id);
    await f.readyPo(po);
    const rcpt = await f.receipt(f.ids.store, [[p, 6, 30]], { purchaseOrderId: po, token: km });
    await poProcessed(po);
    await waitFor(() => extraRequests(e.id, po) === 1, 'purchase-side request');
    await api('PUT', `/api/inventory/receipts/${rcpt}/cancel`, km, { reason: 'KPROOF KXF إلغاء الاستلام' }, [204]);
    await cancelPo(e.id, po);
    eq(extraPo(e.id), '', 'pointer cleared');
    await api('PUT', `/api/kitchen/extras/${e.id}/reduce`, km, { quantity: 4, note: 'أقل' }, [204]);
    log(`kxf1 e2: after reduce ${qty(e.id)}; ${JSON.stringify(sides(e.id))}`);
    eq(qty(e.id), '4.000 | 0.000 | 0.000 | 4.000', 'purchase held 4');
    eq(sides(e.id)[0].requested, 4, 'request lowered to 4');
    const c = await attempt('PUT', `/api/kitchen/extras/${e.id}/cancel`, km, { reason: 'لم نعد نحتاجها' });
    log(`kxf1 e2: cancel → ${c.status} ${c.code}`);
    eq(c.status, 409, 'in use'); eq(c.code, 'Extra.AlreadyInUse', 'code'); eq(extraStatus(e.id), EXTRA.Approved, 'still Approved');
  });

  // ---------------- KXF-2: stuck states and stale reads (H2, M1, M2, L1, L2, F4, F5) ----------------
  const initialRequestOf = (order) => sql1(`select r."Id" from kit."MaterialRequests" r join kit."ProductionOrderRequests" x on x."MaterialRequestId"=r."Id"
    where x."ProductionOrderId"='${order}' and x."IsActive" and r."Purpose" <> 5 order by r."Number" desc limit 1`);

  await s.proof(39, 'kxf2 a (H2, F4): a plan order waits on its Initial request AND an extra\'s store request; Inventory rejects both → MaterialsRejected; cancel the extra → its rejected link superseded; plan re-request → a request with the recipe product only (none for the cancelled extra); issued → the order reaches Ready', async () => {
    const rec = await f.product('عدس KXF2-a');
    const add = await f.product('كزبرة KXF2-a');
    await f.storeReceipt([[rec, 10, 20], [add, 5, 20]]);
    const meal = await f.meal('KXF2-a', [[rec, 1]]);
    const plan = await f.plan([[meal, 10]]);
    await f.release(plan);
    const order = sql1(`select o."Id" from kit."ProductionOrders" o join kit."ProductionPlanLines" l on l."Id"=o."PlanLineId" where l."PlanId"='${plan}'`);
    const initial = initialRequestOf(order);
    const e = await create(km, order, add, 2, { planId: plan });
    await approveIfPending(e.id);
    const extraReq = extraRow(e.id)[4];
    await api('PUT', `/api/material-requests/${initial}/reject`, admin, { reason: 'KPROOF KXF2 رفض' }, [204]);
    await api('PUT', `/api/material-requests/${extraReq}/reject`, admin, { reason: 'KPROOF KXF2 رفض' }, [204]);
    await f.waitStatus(order, ORDER.MaterialsRejected, 'MaterialsRejected');
    await api('PUT', `/api/kitchen/extras/${e.id}/cancel`, km, { reason: 'لم يعد مطلوبًا' }, [204]);
    const extraLinks = sql1(`select count(*) from kit."ProductionOrderRequests" where "MaterialRequestId"='${extraReq}' and "IsActive"`);
    log(`kxf2 a: after the cancel the extra request's active links ${extraLinks}; order ${f.status(order)}`);
    eq(extraLinks, '0', 'H2: the rejected extra request no longer holds the order');
    const single = await attempt('POST', `/api/production-orders/re-request?materialRequestId=${extraReq}`, km);
    log(`kxf2 a F4: re-request of the cancelled extra's request → ${single.status} ${single.code}`);
    eq(single.status, 409, 'F4: a cancelled extra is not re-requested');
    const rr = await api('POST', `/api/production-orders/re-request?planId=${plan}`, km, undefined);
    const lines = sql(`select "ProductId"||':'||"RequestedQty" from kit."MaterialRequestLines" where "RequestId"='${rr.materialRequestId}'`).split('\n').filter(Boolean);
    log(`kxf2 a: plan re-request ${rr.materialRequestNumber}: ${lines.join(', ')}`);
    eq(lines.join(','), `${rec}:1.000`, 'F4: the recipe product only - nothing for the cancelled extra');
    await f.issueAndReceive(rr.materialRequestId);
    await f.waitStatus(order, ORDER.Ready, 'Ready');
  });

  await s.proof(40, 'kxf2 b (M1): create an over-limit extra (approval path) ∥ Produce on a Ready order, 20 times → never a pending extra on a Produced order; no 40P01 in the API log', async () => {
    const logPath = process.env.AMS_API_LOG;
    const deadlocks = () => (logPath ? Number(execSync(`grep -c '40P01' ${logPath} || true`, { encoding: 'utf8' }).trim()) : 0);
    const before = deadlocks();
    await f.storeReceipt([[ctx.rice, 25, 100]]);
    await f.toKitchen([[ctx.rice, 22]]);
    const tally = { produced: 0, pending: 0, bad: 0 };
    for (let i = 0; i < 20; i += 1) {
      const { order } = await readyOrder(`KXF2-b${i}`);
      // Odd iterations start the create a little late, so Produce wins some races (both orders are exercised).
      const delay = i % 2 === 0 ? 0 : 20 + 15 * i;
      const [c, p] = await Promise.all([
        new Promise((r) => { setTimeout(r, delay); }).then(() => attempt('POST', '/api/kitchen/extras', km, body(order, ctx.ghee, 2))),
        attempt('PUT', `/api/production-orders/${order}/produce`, km),
      ]);
      const produced = f.status(order) === ORDER.Produced;
      const pendingOnIt = Number(sql1(`select count(*) from kit."ProductionExtras" where "ProductionOrderId"='${order}' and "Status"=${EXTRA.PendingApproval}`));
      if (produced && pendingOnIt > 0) tally.bad += 1;
      if (produced) tally.produced += 1; else tally.pending += 1;
      log(`kxf2 b ${i}: create ${c.status}${c.code ? ` ${c.code}` : ''}, produce ${p.status}${p.code ? ` ${p.code}` : ''} → order ${f.status(order)}, pending extras on it ${pendingOnIt}`);
    }
    const after = deadlocks();
    log(`kxf2 b: ${JSON.stringify(tally)}; 40P01 in the log ${before} → ${after}`);
    eq(tally.bad, 0, 'never a pending extra on a Produced order');
    ok(tally.produced > 0 && tally.pending > 0, 'both orders of the race happened');
    eq(after, before, 'no 40P01');
  });

  await s.proof(41, 'kxf2 c (M2): a manual Draft order gets an approved extra (1 spice, within the limit) whose request is open → Produce 409 Production.ExtrasOutstanding naming it; the order stays Draft; issued and received → Produce passes', async () => {
    await f.storeReceipt([[ctx.spice, 2, 40]]);
    await f.toKitchen([[ctx.rice, 10]]);
    const meal = await f.meal('KXF2-c', [[ctx.rice, 1]]);
    const order = await f.manualOrder(meal, 100);
    const e = await create(km, order, ctx.spice, 1);
    await approveIfPending(e.id);
    eq(f.status(order), ORDER.Draft, 'the manual order stays Draft');
    const number = sql1(`select "Number" from kit."ProductionExtras" where "Id"='${e.id}'`);
    const p = await attempt('PUT', `/api/production-orders/${order}/produce`, km);
    log(`kxf2 c: produce → ${p.status} ${p.code} «${p.data?.detail}»`);
    eq(p.status, 409, 'blocked'); eq(p.code, 'Production.ExtrasOutstanding', 'code'); ok(String(p.data?.detail).includes(number), 'names the KXR_ number');
    await f.issueAndReceive(extraRow(e.id)[4]);
    await f.produce(order);
    eq(f.status(order), ORDER.Produced, 'produced once the extra arrived');
  });

  await s.proof(42, 'kxf2 d (L2): a user with Kitchen.Kitchens.OperateAll (no KitchenStaff row) cancels an order → its pending and approved extras are cancelled', async () => {
    const op = await newUser(admin, 'kxf2op', ['Employee']);
    for (const perm of ['Kitchen.Kitchens.OperateAll', 'Kitchen.Production.View', 'Kitchen.Production.Cancel']) await grantPermission(admin, op, perm);
    const token = await userToken(admin, op);
    eq(sql1(`select count(*) from kit."KitchenStaff" where "EmployeeId"='${op.id}'`), '0', 'not kitchen staff');
    const { order } = await readyOrder('KXF2-d');
    const approved = await create(km, order, ctx.spice, 1);
    await approveIfPending(approved.id);
    const pending = await create(km, order, ctx.ghee, 2);
    eq(pending.status, 'PendingApproval', 'one pending');
    const perms = JSON.parse(Buffer.from(token.split('.')[1], 'base64url').toString()).permissions ?? [];
    log(`kxf2 d: token has OperateAll ${perms.includes('Kitchen.Kitchens.OperateAll')}, ViewAll ${perms.includes('Kitchen.Kitchens.ViewAll')} (implied)`);
    await api('PUT', `/api/production-orders/${order}/cancel`, token, undefined, [204]);
    log(`kxf2 d: extras ${extraStatus(approved.id)} / ${extraStatus(pending.id)}`);
    eq(extraStatus(approved.id), EXTRA.Cancelled, 'approved extra cancelled'); eq(extraStatus(pending.id), EXTRA.Cancelled, 'pending extra cancelled');
  });

  // ---------------- KXF-3: the approver's view and hygiene (H3, M5, L3, L6) ----------------
  await s.proof(43, 'kxf3 a (H3): the FinanceManager (an approver, WITHOUT Kitchen.Costing.View) sees estimatedValue on the inbox (list ?status=PendingApproval) and the detail; the Cook does not', async () => {
    const fmCosting = sql1(`select count(*) from hr."AspNetRoleClaims" c join hr."AspNetRoles" r on r."Id"=c."RoleId" where r."Name"='FinanceManager' and c."ClaimValue"='Kitchen.Costing.View'`);
    eq(fmCosting, '0', 'FinanceManager holds no Kitchen.Costing.View');
    const { order } = await readyOrder('KXF3-a');
    const e = await create(km, order, ctx.ghee, 2); // 2 × 260 = 520 > 300
    eq(e.status, 'PendingApproval', 'pending');
    const inbox = (await api('GET', '/api/kitchen/extras?status=PendingApproval', fm)).find((x) => x.id === e.id);
    const listAll = (await api('GET', `/api/kitchen/extras?productionOrderId=${order}`, fm)).find((x) => x.id === e.id);
    const detail = await api('GET', `/api/kitchen/extras/${e.id}`, fm);
    const cookRow = (await api('GET', `/api/kitchen/extras?productionOrderId=${order}`, cook)).find((x) => x.id === e.id);
    const cookDetail = await api('GET', `/api/kitchen/extras/${e.id}`, cook);
    log(`kxf3 a: FM inbox ${inbox?.estimatedValue}, FM list ${listAll?.estimatedValue}, FM detail ${detail.extra.estimatedValue} (unit ${detail.estimatedUnitValue}); Cook list ${cookRow?.estimatedValue}, Cook detail ${cookDetail.extra.estimatedValue} (unit ${cookDetail.estimatedUnitValue})`);
    eq(inbox?.estimatedValue, 520, 'FM inbox value'); eq(detail.extra.estimatedValue, 520, 'FM detail value'); eq(detail.estimatedUnitValue, 260, 'FM unit value');
    ok(cookRow && cookRow.estimatedValue == null && cookDetail.extra.estimatedValue == null && cookDetail.estimatedUnitValue == null, 'the Cook sees no value');
    ctx.kxf3Pending = e.id;
  });

  await s.proof(44, 'kxf3 b (M5): approving with a 600-character note → 400 (validation); the extra stays PendingApproval', async () => {
    const a = await attempt('PUT', `/api/kitchen/extras/${ctx.kxf3Pending}/approve`, fm, { note: 'م'.repeat(600) });
    log(`kxf3 b: ${a.status} ${a.code} ${JSON.stringify(a.data?.errors ?? a.data?.detail)}`);
    eq(a.status, 400, '600 characters refused'); eq(extraStatus(ctx.kxf3Pending), EXTRA.PendingApproval, 'still pending');
    await api('PUT', `/api/kitchen/extras/${ctx.kxf3Pending}/reject`, fm, { note: 'تنظيف KXF-3' }, [204]);
  });

  await s.proof(45, 'kxf3 c (L6): an approver\'s badge leaves out its own requests - Admin creates a pending extra: the Admin\'s pendingApproval = SQL pending minus its own; the FinanceManager\'s counts it', async () => {
    const { order } = await readyOrder('KXF3-c');
    const own = await create(admin, order, ctx.ghee, 2);
    eq(own.status, 'PendingApproval', 'pending');
    const adminId = sql1(`select "RequestedByEmployeeId" from kit."ProductionExtras" where "Id"='${own.id}'`);
    const all = Number(sql1(`select count(*) from kit."ProductionExtras" where "Status"=1`));
    const notMine = Number(sql1(`select count(*) from kit."ProductionExtras" where "Status"=1 and "RequestedByEmployeeId" <> '${adminId}'`));
    const adminBadge = await api('GET', '/api/kitchen/extras/badge', admin);
    const fmBadge = await api('GET', '/api/kitchen/extras/badge', fm);
    log(`kxf3 c: SQL pending ${all}, not the admin's ${notMine}; badge admin ${adminBadge.pendingApproval}, FM ${fmBadge.pendingApproval}`);
    eq(adminBadge.pendingApproval, notMine, 'admin badge = pending minus its own');
    eq(fmBadge.pendingApproval, all, 'FM badge = every pending (the FM requested none)');
    ok(all > notMine, 'the admin\'s own pending extra exists');
    await api('PUT', `/api/kitchen/extras/${own.id}/reject`, fm, { note: 'تنظيف KXF-3' }, [204]);
  });

  await s.proof(46, 'kxf3 (L3): a shortage names products by their Arabic name and an extra line by its KXR_ number, recipe first - never a GUID', async () => {
    const rec = await f.product('فول KXF3');
    const add = await f.product('شطة KXF3');
    await f.storeReceipt([[add, 2, 5]]);
    const meal = await f.meal('KXF3-L3', [[rec, 1]]);
    const order = await f.manualOrder(meal, 10);
    const e = await create(km, order, add, 2);
    await approveIfPending(e.id);
    const delivery = await f.issue(extraRow(e.id)[4]);
    await f.receivePart(delivery, 0.5, 'KPROOF KXF3 وصل النصف');
    const number = sql1(`select "Number" from kit."ProductionExtras" where "Id"='${e.id}'`);
    const p = await attempt('PUT', `/api/production-orders/${order}/produce`, km);
    const names = sql(`select "NameAr" from inv."Products" where "Id" in ('${rec}','${add}') order by "Id"='${add}'`).split('\n');
    log(`kxf3 L3: ${p.status} ${p.code} «${p.data?.detail}»`);
    eq(p.status, 409, 'short'); eq(p.code, 'Production.InsufficientStock', 'code');
    const detail = String(p.data?.detail);
    ok(detail.includes(`«${names[0]}»`) && detail.includes(`«${names[1]}» (${number})`), 'Arabic names and the KXR_ number');
    ok(detail.indexOf(names[0]) < detail.indexOf(names[1]), 'the recipe line first');
    ok(!/[0-9a-f]{8}-[0-9a-f]{4}-/.test(detail), 'no GUID');
  });

  // ---------------- KXF-4: the KXF review follow-ups (N1, N2) ----------------
  await s.proof(47, 'kxf4 N1: store 2 + purchase 3 on a manual Draft order, approved; the PO cancelled (PurchaseCancelled) while the store request is still open → Produce 409 Production.ExtrasOutstanding naming it; reduce to 2, issued and received → Produce passes', async () => {
    const p = await f.product('قرفة KXF4');
    await f.storeReceipt([[p, 2, 30], [ctx.rice, 10, 100]]);
    await f.toKitchen([[ctx.rice, 10]]);
    const meal = await f.meal('KXF4-N1', [[ctx.rice, 1]]);
    const order = await f.manualOrder(meal, 10);
    const e = await create(km, order, p, 5);
    await approveIfPending(e.id);
    eq(qty(e.id), '5.000 | 0.000 | 2.000 | 3.000', 'store 2 + purchase 3');
    await cancelPo(e.id, extraPo(e.id));
    const store = sides(e.id);
    log(`kxf4 N1: after the PO cancel ${JSON.stringify(store)}; extra ${qty(e.id)}`);
    eq(store.length, 1, 'one request'); eq(store[0].side, 'store', 'the store request'); eq(store[0].status, REQ.Submitted, 'still open');
    const number = sql1(`select "Number" from kit."ProductionExtras" where "Id"='${e.id}'`);
    const a = await attempt('PUT', `/api/production-orders/${order}/produce`, km);
    log(`kxf4 N1: produce → ${a.status} ${a.code} «${a.data?.detail}»`);
    eq(a.status, 409, 'blocked'); eq(a.code, 'Production.ExtrasOutstanding', 'code'); ok(String(a.data?.detail).includes(number), 'names the KXR_ number');
    eq(f.status(order), ORDER.Draft, 'the order stays Draft');
    await api('PUT', `/api/kitchen/extras/${e.id}/reduce`, km, { quantity: 2, note: 'أُلغي الشراء؛ نكتفي بالمخزن' }, [204]);
    await f.issueAndReceive(extraRow(e.id)[4]);
    await f.produce(order);
    eq(f.status(order), ORDER.Produced, 'produced once the store part arrived');
  });

  await s.proof(48, 'kxf4 N2: an Extra request shows purpose "Extra" and extra {number, mealNameAr, reasonCategory, reasonText} on the Kitchen list, the Kitchen detail and Inventory\'s open kitchen requests; a recipe request keeps exactly its old keys', async () => {
    await f.storeReceipt([[ctx.spice, 1, 40]]);
    const { order, meal } = await readyOrder('KXF4-N2');
    const e = await create(km, order, ctx.spice, 1);
    await approveIfPending(e.id);
    const requestId = extraRow(e.id)[4];
    const recipeId = await f.manualRequest([[ctx.rice, 1]]);
    const want = {
      number: sql1(`select "Number" from kit."ProductionExtras" where "Id"='${e.id}'`),
      mealNameAr: sql1(`select "NameAr" from kit."Meals" where "Id"='${meal}'`),
      reasonCategory: { 1: 'SponsorTaste', 2: 'MoreBeneficiaries', 3: 'RecipeShortfall', 4: 'Packaging', 5: 'Other' }[sql1(`select "ReasonCategory" from kit."ProductionExtras" where "Id"='${e.id}'`)],
      reasonText: sql1(`select "ReasonText" from kit."ProductionExtras" where "Id"='${e.id}'`),
    };
    const kitchen = f.ids.kitchen;
    const list = await api('GET', `/api/material-requests?kitchenId=${kitchen}`, km);
    const detail = await api('GET', `/api/material-requests/${requestId}`, km);
    const recipeDetail = await api('GET', `/api/material-requests/${recipeId}`, km);
    const open = [];
    for (let page = 0; ; page += 1) {
      const r = await api('GET', `/api/inventory/kitchen-requests?kitchenId=${kitchen}&page=${page}&pageSize=200`, f.tokens.sk);
      open.push(...r.items);
      if (open.length >= r.totalCount || r.items.length === 0) break;
    }
    const pick = (arr, id) => arr.find((r) => r.id === id) ?? fail(`request ${id} not in the list`);
    const reads = { list: pick(list, requestId), detail, inventory: pick(open, requestId) };
    for (const [name, r] of Object.entries(reads)) {
      log(`kxf4 N2 ${name}: purpose ${r.purpose}, extra ${JSON.stringify(r.extra)}`);
      eq(r.purpose, 'Extra', `${name}: purpose`);
      eq(JSON.stringify(r.extra), JSON.stringify(want), `${name}: extra`);
    }
    const keys = (o) => Object.keys(o).join(',');
    const recipe = { list: keys(pick(list, recipeId)), detail: keys(recipeDetail), inventory: keys(pick(open, recipeId)) };
    log(`kxf4 N2 recipe keys: ${JSON.stringify(recipe)}`);
    eq(recipe.list, 'id,number,kitchenId,neededBy,status', 'recipe summary keys');
    eq(recipe.detail, 'id,number,kitchenId,neededBy,status,rejectReason,sourcePlanId,lines', 'recipe detail keys');
    eq(recipe.inventory, 'id,number,kitchenId,neededBy,status,lines', 'recipe Inventory keys');
  });

  // ---------------- KXF-5: needs action is resolved by a reduce (W1), one server filter (W2), the requester name (W9) ----------------
  /** The list's total (`X-Total-Count`) and rows for one query - `request` drops the headers. */
  const listWithTotal = async (token, query) => {
    const res = await fetch(`${API_URL}/api/kitchen/extras?${query}`, { headers: { Accept: 'application/json', Authorization: `Bearer ${token}` } });
    if (res.status !== 200) fail(`GET /api/kitchen/extras?${query} -> ${res.status}`);
    return { total: Number(res.headers.get('x-total-count')), rows: await res.json() };
  };
  /** The four needs-action reads of one caller: badge, dashboard count, dashboard list, list total (page 0). */
  const needsActionReads = async (token) => {
    const badge = await api('GET', '/api/kitchen/extras/badge', token);
    // The dashboard needs Kitchen.Dashboard.View (the FinanceManager has none): null there, never a 403 asserted away.
    const dashRes = await request('GET', '/api/kitchen-dashboard', { token });
    const dash = dashRes.status === 200 ? dashRes.data : null;
    const list = await listWithTotal(token, 'status=needsAction&page=0&pageSize=500');
    return { badge: badge.needsAction, dashboard: dash?.extrasPurchaseCancelled ?? null, dashboardIds: (dash?.extrasNeedingAction ?? []).map((a) => a.id), list: list.total, listIds: list.rows.map((r) => r.id) };
  };
  /** SQL: approved, purchase cancelled, not resolved, in the kitchens the KitchenManager staffs. */
  const kmEmployee = f.users.km.id;
  const sqlNeedsAction = () => Number(sql1(`select count(*) from kit."ProductionExtras" e where e."Status"=2 and e."SourceStatus"=1 and e."SourceResolvedAtUtc" is null
    and e."KitchenId" in (select "KitchenId" from kit."KitchenStaff" where "EmployeeId"='${kmEmployee}')`));

  await s.proof(49, 'kxf5 W1/W2: store 2 + purchase 3, approved; the PO cancelled → the extra needs action on the badge, the dashboard and ?status=needsAction (all = SQL); reduce to 2 → it leaves all three, SourceResolvedAtUtc set, SourceStatus still PurchaseCancelled, a history row says so', async () => {
    const p = await f.product('هيل KXF5');
    await f.storeReceipt([[p, 2, 30]]);
    const { order } = await readyOrder('KXF5-W1');
    const e = await create(km, order, p, 5);
    await approveIfPending(e.id);
    eq(qty(e.id), '5.000 | 0.000 | 2.000 | 3.000', 'store 2 + purchase 3');
    const before = await needsActionReads(km);
    await cancelPo(e.id, extraPo(e.id));
    const after = await needsActionReads(km);
    const want = sqlNeedsAction();
    log(`kxf5 49: before ${JSON.stringify({ ...before, dashboardIds: undefined, listIds: undefined })}; after PO cancel ${JSON.stringify({ ...after, dashboardIds: undefined, listIds: undefined })}; SQL ${want}`);
    eq(after.badge, before.badge + 1, 'badge +1'); eq(after.badge, want, 'badge = SQL');
    eq(after.dashboard, want, 'dashboard extrasPurchaseCancelled = SQL'); eq(after.list, want, 'list total = SQL');
    ok(after.listIds.includes(e.id), 'in the needsAction list');
    // The dashboard lists the OLDEST 20 only (GetKitchenDashboard: OrderBy RequestedAtUtc, Take(20)); once a proof database
    // holds more than 20 unresolved extras in these kitchens, the newest one is (correctly) past the cut (KXF-6 fix).
    if (want <= 20) ok(after.dashboardIds.includes(e.id), 'in extrasNeedingAction');
    else ok(after.dashboardIds.length === 20 && !after.dashboardIds.includes(e.id), 'extrasNeedingAction capped at the oldest 20');
    await api('PUT', `/api/kitchen/extras/${e.id}/reduce`, km, { quantity: 2, note: 'أُلغي الشراء؛ نكتفي بالمخزن' }, [204]);
    const resolved = await needsActionReads(km);
    const d = await detailOf(e.id);
    const row = sql1(`select coalesce("SourceStatus"::text,'')||' | '||("SourceResolvedAtUtc" is not null) from kit."ProductionExtras" where "Id"='${e.id}'`);
    const lastNote = d.history.at(-1)?.note;
    log(`kxf5 49: after reduce ${JSON.stringify({ ...resolved, dashboardIds: undefined, listIds: undefined })}; SQL ${sqlNeedsAction()}; row ${row}; summary sourceStatus ${d.extra.sourceStatus}, sourceResolvedAtUtc ${d.extra.sourceResolvedAtUtc}; last history «${lastNote}»`);
    eq(resolved.badge, before.badge, 'badge back'); eq(resolved.badge, sqlNeedsAction(), 'badge = SQL');
    eq(resolved.dashboard, resolved.badge, 'dashboard = badge'); eq(resolved.list, resolved.badge, 'list = badge');
    ok(!resolved.listIds.includes(e.id) && !resolved.dashboardIds.includes(e.id), 'gone from the list and the dashboard');
    eq(row, '1 | true', 'PurchaseCancelled kept, resolved set');
    eq(d.extra.sourceStatus, 'PurchaseCancelled', 'summary keeps the history'); ok(d.extra.sourceResolvedAtUtc, 'summary carries sourceResolvedAtUtc');
    eq(lastNote, 'عولج إلغاء الشراء بالتخفيض', 'the resolved history row');
    ctx.kxf5Resolved = e.id;
  });

  await s.proof(50, 'kxf5 W2: for every role the list\'s needsAction total = badge.needsAction (an unresolved extra exists: PO cancelled, not reduced); the FinanceManager - org-wide approver, no staff row - sees 0 on both', async () => {
    const p = await f.product('كمون KXF5');
    const { order } = await readyOrder('KXF5-W2');
    const e = await create(km, order, p, 3);
    await approveIfPending(e.id);
    await cancelPo(e.id, extraPo(e.id));
    const roles = { KitchenManager: km, Cook: cook, FinanceManager: fm, Admin: admin };
    const seen = {};
    for (const [role, token] of Object.entries(roles)) {
      const r = await needsActionReads(token);
      seen[role] = `badge ${r.badge} / list ${r.list} / dashboard ${r.dashboard ?? '(no Dashboard.View)'}`;
      eq(r.list, r.badge, `${role}: list = badge`);
      if (r.dashboard !== null) eq(r.dashboard, r.badge, `${role}: dashboard = badge`);
    }
    log(`kxf5 50: ${JSON.stringify(seen)}`);
    ok((await needsActionReads(km)).badge >= 1, 'the KitchenManager has one to act on');
    eq((await needsActionReads(fm)).badge, 0, 'the FinanceManager acts on none');
    await api('PUT', `/api/kitchen/extras/${e.id}/cancel`, km, { reason: 'تنظيف KXF-5' }, [204]);
  });

  await s.proof(51, 'kxf5 W9: GET /api/kitchen/extras as the FinanceManager - every row\'s requestedByNameAr = the HR name of requestedByEmployeeId; the command count does not grow with the page size', async () => {
    const page = await listWithTotal(fm, 'status=all&page=0&pageSize=50');
    const ids = [...new Set(page.rows.map((r) => r.requestedByEmployeeId))];
    const hr = Object.fromEntries(sql(`select "Id", "FirstNameAr"||' '||"LastNameAr" from hr."AspNetUsers" where "Id" in (${ids.map((i) => `'${i}'`).join(',')})`)
      .split('\n').map((l) => l.split(' | ')));
    log(`kxf5 51: ${page.rows.length} rows, ${ids.length} requesters: ${ids.map((i) => hr[i]).join(' / ')}`);
    ok(page.rows.length >= 2, 'rows to check');
    for (const r of page.rows) eq(r.requestedByNameAr, hr[r.requestedByEmployeeId], `${r.number}: requester name`);
    const counts = {};
    for (const size of [1, 50]) {
      const runs = [];
      for (let i = 0; i < 3; i += 1) {
        const before = apiLogCount('Executed DbCommand');
        await listWithTotal(fm, `status=all&page=0&pageSize=${size}`);
        runs.push(apiLogCount('Executed DbCommand') - before);
      }
      counts[size] = Math.min(...runs);
    }
    log(`kxf5 51: commands per list call (auth baseline included) - pageSize 1: ${counts[1]}, pageSize 50: ${counts[50]}`);
    eq(counts[50], counts[1], 'no N+1');
  });

  await s.proof(52, 'kxf5 W2: status=needsAction → 200; an unknown status → 400', async () => {
    eq((await attempt('GET', '/api/kitchen/extras?status=needsAction', km)).status, 200, 'needsAction accepted');
    const bad = await attempt('GET', '/api/kitchen/extras?status=needsActionX', km);
    log(`kxf5 52: unknown → ${bad.status} ${JSON.stringify(bad.data?.errors ?? bad.data?.detail)}`);
    eq(bad.status, 400, 'unknown refused');
  });

  ctx.fm = fm;
  f.kx = ctx; // the later KX sessions continue from here
  return s.results;
}

export { EXTRA, REQ, body, fail, waitFor };
