// KX (FR-017, docs/KITCHEN-EXTRAS-PLAN.md with the reviews docs/KITCHEN-EXTRAS-PLAN-REVIEW.md C1-C12 and
// docs/KITCHEN-EXTRAS-EXEC-PLAN-REVIEW.md R1-R9): extra materials on a production order.
//
// R8: run against BOTH proof databases, each with its own API:
//   AMS_API_URL=http://localhost:5282 AMS_KPROOF_CONFIRM=ams_kx_fresh   node scripts/kproof/proofs/run.mjs kx --db=ams_kx_fresh
//   AMS_API_URL=http://localhost:5281 AMS_KPROOF_CONFIRM=ams_kx_upgrade node scripts/kproof/proofs/run.mjs kx --db=ams_kx_upgrade
// (and on the dev database as part of the whole suite). Every figure asserted is hand-computed in the comments.
import { api, dayOffset, DB, eq, fail, log, ok, ORDER, roleUser, sql, sql1, suite, today, userToken, waitFor } from './lib.mjs';
import { attempt } from './rvlib.mjs';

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

  await s.proof(0, `C2/C12/R8 (${DB}): seeds - KitchenManager has Extras View/Create/Cancel and NOT Approve; FinanceManager View/Approve; Cook View; catalog 204`, async () => {
    const roles = Object.fromEntries(sql(`select r."Name", coalesce(string_agg(c."ClaimValue", ',' order by c."ClaimValue") filter (where c."ClaimValue" like 'Kitchen.Extras.%'), '-')
      from hr."AspNetRoles" r left join hr."AspNetRoleClaims" c on c."RoleId"=r."Id" where r."Name" in ('KitchenManager','Cook','FinanceManager','Admin') group by 1`)
      .split('\n').map((l) => l.split(' | ')));
    log(`kx 0 [${DB}]: ${JSON.stringify(roles)}`);
    eq(roles.KitchenManager, 'Kitchen.Extras.Cancel,Kitchen.Extras.Create,Kitchen.Extras.View', 'KitchenManager extras');
    eq(roles.Cook, 'Kitchen.Extras.View', 'Cook extras');
    eq(roles.FinanceManager, 'Kitchen.Extras.Approve,Kitchen.Extras.View', 'FinanceManager extras');
    eq(roles.Admin, 'Kitchen.Extras.Approve,Kitchen.Extras.Cancel,Kitchen.Extras.Create,Kitchen.Extras.View', 'Admin extras');
    eq(sql1(`select count(*) from hr.settings where "Key" in ('Seed.KitchenRolesV5','Seed.FinanceRolesV3')`), '2', 'both markers');
    eq((await api('GET', '/api/permissions/catalog', admin)).length, 204, 'catalog');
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

  ctx.fm = fm;
  f.kx = ctx; // the later KX sessions continue from here
  return s.results;
}

export { EXTRA, REQ, body, fail, waitFor };
