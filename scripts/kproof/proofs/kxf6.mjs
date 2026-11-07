// KXF-6 (docs: KITCHEN-EXTRAS-KXW-FINAL-REVIEW.md "API follow-ups" P4-P7, with KXF6-PLAN-REVIEW.md F1-F9).
//   0  P4: the seeded loan-fund account's note is Arabic (psql and the API), and there is exactly one seeded account
//   1  P5: a new extra's create row stores «أُنشئ الطلب»; an older "created" row reads «أُنشئ الطلب» on the detail
//   2  P6: Extra.ReduceInvalid carries args [min, max]; a second module's with-args error (Inventory Adjustment.DuplicateLine)
//      carries its args; a no-args error has no "args" key
//   3  P7: GET /api/inventory/kitchen-requests/{id} - an Extra request equals its list item (purpose + extra); a recipe
//      request has exactly the list's keys; a fully issued one still reads (Issued, the extra kept); Draft and an unknown id
//      → 404 KitchenRequest.NotFound; HR (neither permission) → 403
// Runs on any proof database; every write is KPROOF data in the run's own fixture.
import { api, eq, fail, log, ok, ORDER, roleUser, sql, sql1, suite, today, userToken } from './lib.mjs';
import { attempt } from './rvlib.mjs';

const EXTRA = { Approved: 2 };
const REQ = { Draft: 1, Submitted: 2, Issued: 4 };
const LATIN = /[A-Za-z]/;

export default async function kxf6(f) {
  const s = suite('kxf6');
  const { km, admin, hr, sk } = f.tokens;
  const fm = await userToken(admin, roleUser('FinanceManager'));
  const body = (orderId, productId, quantity) => ({
    productionOrderId: orderId, productId, quantity, reasonCategory: 'SponsorTaste', reasonText: 'طلب الراعي طعمًا أقوى', charge: null,
  });
  const approveIfPending = async (id) => {
    if (Number(sql1(`select "Status" from kit."ProductionExtras" where "Id"='${id}'`)) !== EXTRA.Approved) await api('PUT', `/api/kitchen/extras/${id}/approve`, fm, {});
  };
  const requestOf = (id) => sql1(`select "MaterialRequestId" from kit."ProductionExtras" where "Id"='${id}'`);

  // A Ready order (1 rice per 10) the extras below are added to.
  const rice = await f.product('أرز KXF6');
  const spice = await f.product('كمون KXF6');
  await f.storeReceipt([[rice, 10, 100], [spice, 5, 40]]);
  await f.toKitchen([[rice, 5]]);
  const meal = await f.meal('KXF6', [[rice, 1]]);
  const plan = await f.plan([[meal, 10]]);
  await f.release(plan);
  const order = sql1(`select o."Id" from kit."ProductionOrders" o join kit."ProductionPlanLines" l on l."Id"=o."PlanLineId" where l."PlanId"='${plan}'`);
  await f.waitStatus(order, ORDER.Ready, 'KXF6 order Ready');

  await s.proof(0, 'P4: the seeded loan-fund account «خزينة القرض الحسن» carries the Arabic note (psql and GET /api/finance/accounts/{id}); exactly one seeded account', async () => {
    const rows = sql(`select a."Id"||' | '||coalesce(a."Notes",'') from fin."FinancialAccounts" a join fin."Funds" f on f."Id"=a."FundId"
      where f."Kind"=4 and a."NameAr"='خزينة القرض الحسن'`).split('\n').filter(Boolean);
    log(`kxf6 0: seeded rows ${JSON.stringify(rows)}`);
    eq(rows.length, 1, 'exactly one seeded loan-fund account');
    const [id, note] = rows[0].split(' | ');
    eq(note, 'أُنشئ تلقائيًا مرة واحدة لأن صندوق القرض الحسن لم يكن له حساب.', 'stored note');
    const account = await api('GET', `/api/finance/accounts/${id}`, admin);
    log(`kxf6 0: API notes «${account.notes}»`);
    eq(account.notes, note, 'API note'); ok(!LATIN.test(account.notes), 'no Latin letter');
    eq(Number(sql1(`select count(*) from fin."FinancialAccounts" where "Notes"='D-LD-1: seeded once because the loan fund had no account.'`)), 0, 'no English note left');
  });

  let extra;
  await s.proof(1, 'P5: a new extra\'s create row stores «أُنشئ الطلب»; a pre-KXF-6 "created" row reads «أُنشئ الطلب» on GET /api/kitchen/extras/{id}', async () => {
    extra = await api('POST', '/api/kitchen/extras', km, body(order, spice, 1), [201]);
    const stored = sql1(`select coalesce("Note",'') from kit."ProductionExtraStatusHistory" where "ExtraId"='${extra.id}' and "FromStatus" is null`);
    log(`kxf6 1: create row stored «${stored}»`);
    eq(stored, 'أُنشئ الطلب', 'stored Arabic');
    // A row in the pre-KXF-6 shape (the history is insert-only: an INSERT is allowed, UPDATE/DELETE are not).
    sql(`insert into kit."ProductionExtraStatusHistory" ("Id","ExtraId","FromStatus","ToStatus","AtUtc","EmployeeId","Note")
      values (gen_random_uuid(), '${extra.id}', null, 1, now() - interval '1 hour', null, 'created')`);
    const d = await api('GET', `/api/kitchen/extras/${extra.id}`, km);
    const notes = d.history.map((h) => h.note);
    log(`kxf6 1: detail notes ${JSON.stringify(notes)}`);
    eq(notes[0], 'أُنشئ الطلب', 'the old "created" row reads Arabic');
    ok(!notes.includes('created'), 'no raw key reaches the API');
    eq(sql1(`select count(*) from kit."ProductionExtraStatusHistory" where "ExtraId"='${extra.id}' and "Note"='created'`), '1', 'the stored key itself is untouched (BR-007)');
  });

  await s.proof(2, 'P6: 409 Extra.ReduceInvalid carries "args":[min,max] (the numbers in detail); Inventory Adjustment.DuplicateLine carries its args; a no-args 404 has no "args"', async () => {
    await approveIfPending(extra.id);
    const r = await attempt('PUT', `/api/kitchen/extras/${extra.id}/reduce`, km, { quantity: 99, note: 'KPROOF KXF6 args' });
    log(`kxf6 2: reduce → ${r.status} args ${JSON.stringify(r.data?.args)} «${r.data?.detail}»`);
    eq(r.status, 409, 'status'); eq(r.code, 'Extra.ReduceInvalid', 'code');
    ok(Array.isArray(r.data.args) && r.data.args.length === 2, 'two args');
    for (const a of r.data.args) ok(String(r.data.detail).includes(a), `detail carries ${a}`);
    ok(Object.keys(r.data).indexOf('args') > Object.keys(r.data).indexOf('errors'), 'appended after errors');

    const p = await f.product('ملح KXF6');
    await f.receipt(f.ids.main, [[p, 5, 10]]);
    // INV2-S5: the duplicate-line args now come from a stock count (StockCount.DuplicateLine, same {productId, "-"} args).
    const adj = await f.count(f.ids.main, [[p, 4]], { reason: 'Other', reasonText: 'KPROOF KXF6 args', submit: false });
    const dup = await attempt('PUT', `/api/inventory/stock-counts/${adj}`, admin, { countDate: today(), reason: 'Other', reasonText: 'KPROOF KXF6 args', notes: null,
      lines: [{ productId: p, batchId: null, countedQuantity: 3 }], removeItemIds: null });
    log(`kxf6 2: duplicate line → ${dup.status} ${dup.code} args ${JSON.stringify(dup.data?.args)}`);
    eq(dup.status, 409, 'status'); eq(dup.code, 'StockCount.DuplicateLine', 'code');
    eq(JSON.stringify(dup.data.args), JSON.stringify([p, '-']), 'args = [productId, "-"] (raw)');
    await api('DELETE', `/api/inventory/stock-counts/${adj}`, admin, undefined, [204]);

    const none = await attempt('GET', '/api/kitchen/extras/00000000-0000-0000-0000-000000000000', km);
    eq(none.status, 404, 'no-args 404'); ok(!('args' in none.data), 'no "args" key without Error.Args');
  });

  await s.proof(3, 'P7: GET /api/inventory/kitchen-requests/{id}: the Extra request = its list item (purpose, extra); a recipe request has the list\'s keys; fully issued still reads; Draft / unknown → 404; HR → 403', async () => {
    const requestId = requestOf(extra.id);
    eq(Number(sql1(`select "Status" from kit."MaterialRequests" where "Id"='${requestId}'`)), REQ.Submitted, 'Submitted');
    const listed = [];
    for (let page = 0; ; page += 1) {
      const r = await api('GET', `/api/inventory/kitchen-requests?kitchenId=${f.ids.kitchen}&page=${page}&pageSize=200`, sk);
      listed.push(...r.items);
      if (listed.length >= r.totalCount || r.items.length === 0) break;
    }
    const byId = await api('GET', `/api/inventory/kitchen-requests/${requestId}`, sk);
    log(`kxf6 3: by id ${JSON.stringify(byId)}`);
    eq(JSON.stringify(byId), JSON.stringify(listed.find((r) => r.id === requestId)), 'by id = the list item, byte for byte');
    eq(byId.purpose, 'Extra', 'purpose'); ok(byId.extra?.number?.startsWith('KXR_'), 'extra number');

    const recipe = await f.manualRequest([[rice, 1]]);
    const recipeById = await api('GET', `/api/inventory/kitchen-requests/${recipe}`, sk);
    eq(Object.keys(recipeById).join(','), 'id,number,kitchenId,neededBy,status,lines', 'recipe keys = the list\'s');

    await f.issueAndReceive(requestId);
    const issued = await api('GET', `/api/inventory/kitchen-requests/${requestId}`, sk);
    log(`kxf6 3: after the full issue: status ${issued.status}, purpose ${issued.purpose}, extra ${issued.extra?.number}`);
    eq(issued.status, 'Issued', 'Issued still reads'); eq(issued.extra?.number, byId.extra.number, 'the extra survives a full issue');

    const draft = await f.manualRequest([[rice, 1]], { submit: false });
    const d = await attempt('GET', `/api/inventory/kitchen-requests/${draft}`, sk);
    eq(d.status, 404, 'Draft → 404'); eq(d.code, 'KitchenRequest.NotFound', 'code');
    const u = await attempt('GET', '/api/inventory/kitchen-requests/00000000-0000-0000-0000-000000000001', sk);
    eq(u.status, 404, 'unknown → 404');
    const h = await attempt('GET', `/api/inventory/kitchen-requests/${requestId}`, hr);
    eq(h.status, 403, 'HR (no KitchenIssues.View, no Kitchen.Store.View) → 403');
    const k = await attempt('GET', `/api/inventory/kitchen-requests/${requestId}`, km);
    eq(k.status, 200, 'KitchenManager (Kitchen.Store.View) → 200, as on the list');
    if (byId.extra?.mealNameAr == null) fail('mealNameAr missing');
  });

  return s.results;
}
