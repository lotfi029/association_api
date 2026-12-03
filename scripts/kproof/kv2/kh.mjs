// KH (the kitchen home, option ز): GET /api/kitchen/home and GET /api/kitchen/decisions.
//   node scripts/kproof/kv2/run.mjs kh
import { suite, userToken } from '../proofs/lib.mjs';
import { roleOnlyUser, supplier } from '../inv3/inv3lib.mjs';
import { acceptanceMeals, addDays, api, eq, log, ok, sql1, today, world } from './kv2lib.mjs';

const BASE = process.env.AMS_API_URL ?? 'http://localhost:5280';
async function get(token, path) {
  const r = await fetch(`${BASE}${path}`, { headers: { Authorization: `Bearer ${token}` } });
  return { status: r.status, body: await r.json().catch(() => null) };
}
const lineBody = (mealId, servings) => ({ mealId, servings, plannedDate: addDays(0), sponsorSupplierId: null, operationalPlanId: null, recipeVersionId: null, nameAr: null });

export default async function kh(admin) {
  const s = suite('kv2-kh');
  const w = await world(admin);
  const m = await acceptanceMeals(admin, w);
  const req = (await api('POST', '/api/kitchen/production-requests', admin, {
    kitchenId: w.kitchenId, seasonId: null, sponsorSupplierId: null, requestedOn: null, periodFrom: null, periodTo: null, responsibleEmployeeId: null,
    notes: 'KPROOF KH', nameAr: `KPROOF KH ${w.t}`, lines: [lineBody(m.lentilSoup.id, 100), lineBody(m.lentilSoup.id, 20)],
  })).id;
  await api('POST', `/api/kitchen/production-requests/${req}/approve?supply=false`, admin, {});
  const [soup, second] = (await api('GET', `/api/kitchen/production-requests/${req}`, admin)).lines.sort((a, b) => b.plannedServings - a.plannedServings);
  for (const l of [soup, second]) {
    const mr = await api('POST', '/api/kitchen/dev/line-transfer', admin, { lineId: l.id, sourceWarehouseId: w.main });
    await api('POST', `/api/inventory/stock-transfers/${mr.transferDocumentId}/dispatch`, admin, {});
    await api('POST', `/api/kitchen/transfers/${mr.transferDocumentId}/receive`, admin, { lines: null, shortfallReason: null });
    await api('POST', `/api/kitchen/production-lines/${l.id}/start`, admin, {});
  }
  await api('POST', `/api/kitchen/production-lines/${soup.id}/finish`, admin, { servings: 100, ingredients: null, notes: 'KPROOF KH' });
  // The second line has been «قيد الإنتاج» for 3 hours (a line to finish).
  sql1(`update kit."ProductionLines" set "FirstRunAtUtc" = now() - interval '3 hours' where "Id"='${second.id}' returning 1`);
  const k = `kitchenId=${w.kitchenId}`;

  await s.proof('KH.1', 'home: today\'s produced figure, the 7-day chart, the season and the fund for a named kitchen; every kitchen without a fund', async () => {
    const h = await get(admin, `/api/kitchen/home?${k}`);
    eq(h.status, 200, 'home');
    log(`  kpis ${JSON.stringify(h.body.kpis)}`);
    eq(Number(h.body.kpis.producedToday.value), 100, 'produced today');
    eq(h.body.daily.length, 7, '7 days');
    eq(h.body.daily.at(-1).date, today(), 'last day = today');
    eq(h.body.daily.at(-1).produced, 100, 'chart today');
    eq(h.body.season?.seasonId, w.season, 'the active season');
    ok(h.body.fund?.fundId, 'fund for a named kitchen');
    eq(h.body.mealCost?.weeks?.length, 8, '8 meal-cost weeks');
    ok(h.body.kpis.batchesExpiringIn24h >= 1, 'a 6-hour batch expires in 24h');
    const all = await get(admin, '/api/kitchen/home');
    eq(all.status, 200, 'every kitchen');
    eq(all.body.fund, null, 'no fund without a kitchen');
    eq(all.body.season, null, 'no season without a kitchen');
  });

  await s.proof('KH.2', 'money: a Cook reads the home with cost per serving, meal cost, fund and pledges null', async () => {
    const cook = await userToken(admin, await roleOnlyUser(admin, 'Cook', 'khcook'));
    const h = await get(cook, `/api/kitchen/home?${k}`);
    eq(h.status, 200, 'cook home');
    eq(h.body.kpis.costPerServing, null, 'cost per serving');
    eq(h.body.mealCost, null, 'meal cost');
    eq(h.body.fund, null, 'fund');
    eq(h.body.season?.pledged ?? null, null, 'pledged');
    eq(Number(h.body.kpis.producedToday.value), 100, 'figures still shown');
  });

  await s.proof('KH.3', 'an unknown kitchen is 404 on both reads; a future date is read as today', async () => {
    const bad = '00000000-0000-0000-0000-0000000000a1';
    eq((await get(admin, `/api/kitchen/home?kitchenId=${bad}`)).status, 404, 'home');
    eq((await get(admin, `/api/kitchen/decisions?kitchenId=${bad}`)).status, 404, 'decisions');
    const f = await get(admin, `/api/kitchen/home?${k}&date=${addDays(30)}`);
    eq(f.body.date, today(), 'future date');
  });

  await s.proof('KH.4', 'decisions: the expiring batch and the line to finish, most severe first, each with its actions; keys stable across reads', async () => {
    const d = await get(admin, `/api/kitchen/decisions?${k}`);
    eq(d.status, 200, 'decisions');
    log(`  ${d.body.total} decisions: ${d.body.items.map((x) => `${x.kind}/${x.severity}`).join(', ')}`);
    const exp = d.body.items.find((x) => x.kind === 'MealsExpiring');
    ok(exp, 'expiring batch');
    eq(exp.severity, 'Danger', 'within 6 hours = Danger');
    eq(exp.actions.join(','), 'distribute,waste', 'expiring actions');
    const fin = d.body.items.find((x) => x.kind === 'LineToFinish' && x.entityId === second.id);
    ok(fin, 'line to finish');
    eq(fin.actions.join(','), 'finish,openLine', 'finish actions');
    ok(d.body.items.every((x) => x.kitchenId === w.kitchenId), 'only this kitchen');
    const rank = { Danger: 0, Warning: 1, Info: 2, Good: 3 };
    ok(d.body.items.every((x, i, a) => i === 0 || rank[a[i - 1].severity] <= rank[x.severity]), 'most severe first');
    ok(d.body.items.length <= 20 && d.body.total >= d.body.items.length, 'at most 20, total counts all');
    const again = await get(admin, `/api/kitchen/decisions?${k}`);
    eq(again.body.items.map((x) => x.key).join('|'), d.body.items.map((x) => x.key).join('|'), 'stable keys');
    ok(!/[0-9a-f]{8}-[0-9a-f]{4}-/.test(d.body.items.map((x) => `${x.titleAr} ${x.detailAr}`).join(' ')), 'no id in the text');
  });

  await s.proof('KH.5', 'decisions per role: the fund decision only with Costing.View (and only when the home calls the fund low); a Cook still gets the batch and the line', async () => {
    const admins = (await get(admin, `/api/kitchen/decisions?${k}`)).body.items;
    // The Kitchen fund is shared by every proof run, so its balance depends on what ran before: the decision follows the home's rule.
    const fund = (await get(admin, `/api/kitchen/home?${k}`)).body.fund;
    eq(admins.some((x) => x.kind === 'FundLow'), Boolean(fund.low), `admin: fund decision follows the home's low flag (balance ${fund.balance})`);
    const cook = await userToken(admin, await roleOnlyUser(admin, 'Cook', 'khcook'));
    const c = await get(cook, `/api/kitchen/decisions?${k}`);
    eq(c.status, 200, 'cook decisions');
    ok(!c.body.items.some((x) => x.kind === 'FundLow' || x.kind === 'ExtraPending'), 'no fund or extra approval for a Cook');
    ok(c.body.items.some((x) => x.kind === 'MealsExpiring'), 'cook: expiring batch');
    ok(c.body.items.some((x) => x.kind === 'LineToFinish'), 'cook: line to finish');
  });

  await s.proof('KH.6', 'a purchase order made by hand into the kitchen store is a decision: waiting for finance as a Draft, to receive once sent; gone once cancelled', async () => {
    const vendor = await supplier(admin, true);
    const po = (await api('POST', '/api/inventory/purchase-orders', admin, { warehouseId: w.store, supplierId: vendor, notes: 'KPROOF KH manual' })).id;
    await api('POST', `/api/inventory/purchase-orders/${po}/lines`, admin, { productId: w.items.rice, quantity: 5, uomId: null, notes: null }, [200, 201]);
    const find = async () => (await get(admin, `/api/kitchen/decisions?${k}`)).body.items.find((x) => x.entityId === po);
    const draft = await find();
    eq(`${draft?.kind}|${draft?.kitchenId}`, `PoAwaitingFinance|${w.kitchenId}`, 'draft PO waits for finance');
    await api('PUT', `/api/inventory/purchase-orders/${po}/send`, admin, {}, [200, 204]);
    const sent = await find();
    eq(sent?.kind, 'PoReadyToReceive', 'sent PO is to receive');
    ok(sent.actions.includes('receive'), 'receive action');
    await api('PUT', `/api/inventory/purchase-orders/${po}/cancel`, admin, { reason: 'KPROOF KH' }, [200, 204]);
    eq(await find(), undefined, 'cancelled PO is no decision');
  });

  return s.results;
}
