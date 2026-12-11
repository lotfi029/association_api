// KRP (kitchen reports «تقارير المطبخ», 2026-12-11): GET /api/kitchen/reports/overview, the draft-PO decision
// («بانتظار الإرسال»), partial periods, late lines, and money hidden from a Cook.
//   node scripts/kproof/kv2/run.mjs krp
import { suite, userToken } from '../proofs/lib.mjs';
import { roleOnlyUser } from '../inv3/inv3lib.mjs';
import { addDays, api, eq, log, ok, sql1 } from './kv2lib.mjs';
import { pnkWorld } from './pnk.mjs';

const BASE = process.env.AMS_API_URL ?? 'http://localhost:5280';
async function get(token, path) {
  const r = await fetch(`${BASE}${path}`, { headers: { Authorization: `Bearer ${token}` } });
  return { status: r.status, body: await r.json().catch(() => null) };
}
const wait = (ms) => new Promise((r) => setTimeout(r, ms));
const dow = (iso) => new Date(`${iso}T00:00:00Z`).getUTCDay(); // 0 = Sunday, 5 = Friday, 6 = Saturday

export default async function krp(admin) {
  const s = suite('kv2-krp');
  const w = await pnkWorld(admin);
  const m = w.meals;
  const newLine = async (servings, extra = {}) => {
    const r = await api('POST', '/api/kitchen/production-lines', admin, {
      mealId: m.lentilSoup.id, servings, plannedDate: addDays(1), recipeVersionId: null, sponsorSupplierId: null,
      fundId: w.general, warehouseId: w.empty, nameAr: null, ...extra,
    });
    return r.id ?? r;
  };
  // A late line: approved, planned 3 days ago, nothing produced.
  const late = await newLine(10);
  await api('POST', `/api/kitchen/production-lines/${late}/activate`, admin, {});
  sql1(`update kit."ProductionLines" set "PlannedDate" = (now() at time zone 'Africa/Cairo')::date - 3 where "Id"='${late}' returning 1`);
  // A draft PO for a line that lacks its materials.
  const poId = (await api('POST', `/api/kitchen/production-lines/${late}/purchase-order`, admin, {})).purchaseOrderId;
  for (let k = 0; k < 40 && sql1(`select count(*) from inv."PurchaseOrders" where "Id"='${poId}'`) === '0'; k++) await wait(500);
  const from = addDays(-20), to = addDays(0);
  const q = `from=${from}&to=${to}`;

  await s.proof('KRP.1', 'overview: the shared home figures, periods flagged «فترة جزئية» exactly where a week is cut, at most 5 notes', async () => {
    const r = await get(admin, `/api/kitchen/reports/overview?${q}&groupBy=week`);
    eq(r.status, 200, 'overview');
    const o = r.body;
    eq(o.from, from, 'from'); eq(o.to, to, 'to'); eq(o.groupBy, 'week', 'groupBy');
    eq(o.periods.length, o.home.series.length, 'one period per bucket');
    for (const p of o.periods) {
      const whole = dow(p.from) === 6 && dow(p.to) === 5;
      eq(p.partial, !whole, `partial ${p.from}..${p.to}`);
    }
    eq(o.production.planned, Number(o.home.kpis.plannedInPeriod.value), 'planned = the home figure');
    ok(o.notes.length <= 5, 'at most 5 notes');
    const d = await get(admin, `/api/kitchen/reports/overview?${q}&groupBy=day`);
    ok(d.body.periods.every((p) => !p.partial), 'a day is never partial');
  });

  await s.proof('KRP.2', 'a late line is listed with its days late and raises the LateLines note', async () => {
    const o = (await get(admin, `/api/kitchen/reports/overview?${q}`)).body;
    const row = o.production.late.find((x) => x.lineId === late);
    ok(row, 'the late line is listed');
    eq(row.daysLate, 3, 'days late');
    ok(o.production.lateCount >= 1, 'late count');
    ok(o.notes.some((n) => n.kind === 'LateLines' && n.severity === 'Urgent'), 'LateLines note');
  });

  await s.proof('KRP.3', 'fix 2: a kitchen Draft PO is «بانتظار الإرسال» in the decisions and the purchases section', async () => {
    const dec = await get(admin, '/api/kitchen/decisions');
    eq(dec.status, 200, 'decisions');
    const row = dec.body.items.find((x) => x.key?.startsWith(`PoAwaitingSend:${poId}`));
    ok(row, 'the draft PO is a decision');
    eq(row.kind, 'PoAwaitingSend', 'kind');
    const o = (await get(admin, `/api/kitchen/reports/overview?${q}`)).body;
    const po = o.purchases.orders.find((x) => x.id === poId);
    ok(po, 'the draft PO is listed');
    eq(po.statusAr, 'بانتظار الإرسال', 'status word');
    ok(o.purchases.drafts >= 1, 'drafts counted');
  });

  await s.proof('KRP.4', 'money: a Cook reads the overview with the cost section and every value null', async () => {
    const cook = await userToken(admin, await roleOnlyUser(admin, 'Cook', 'krpcook'));
    const r = await get(cook, `/api/kitchen/reports/overview?${q}`);
    eq(r.status, 200, 'cook overview');
    eq(r.body.cost, null, 'cost section');
    eq(r.body.materials.consumedValue, null, 'consumed value');
    ok(r.body.purchases.orders.every((x) => x.remainingValue === null), 'PO remaining value');
    ok(r.body.periods.every((p) => p.costPerServing === null), 'period cost');
  });

  await s.proof('KRP.5', 'validation: an unknown groupBy or a reversed period is 400', async () => {
    eq((await get(admin, `/api/kitchen/reports/overview?${q}&groupBy=hour`)).status, 400, 'groupBy');
    eq((await get(admin, `/api/kitchen/reports/overview?from=${to}&to=${from}`)).status, 400, 'reversed');
    log('  KRP.5 ok');
  });

  return s.results;
}
