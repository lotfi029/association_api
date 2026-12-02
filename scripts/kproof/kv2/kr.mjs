// K-R0 (kitchen redesign, the API side): the lines list's paging + search, its status facets, and the production board.
//   node scripts/kproof/kv2/run.mjs kr
import { suite, userToken } from '../proofs/lib.mjs';
import { roleOnlyUser } from '../inv3/inv3lib.mjs';
import { acceptanceMeals, addDays, api, eq, log, ok, world } from './kv2lib.mjs';

const BASE = process.env.AMS_API_URL ?? 'http://localhost:5280';
const hoursAgo = (h) => new Date(Date.now() - h * 3600_000).toISOString();

async function get(token, path) {
  const r = await fetch(`${BASE}${path}`, { headers: { Authorization: `Bearer ${token}` } });
  return { status: r.status, total: r.headers.get('x-total-count'), body: await r.json().catch(() => null) };
}

export default async function kr(admin) {
  const s = suite('kv2-kr');
  const w = await world(admin);
  const m = await acceptanceMeals(admin, w);
  const q = (await api('POST', '/api/kitchen/production-requests', admin, {
    kitchenId: w.kitchenId, seasonId: null, sponsorSupplierId: null, requestedOn: null, periodFrom: null, periodTo: null, responsibleEmployeeId: null, notes: 'KPROOF KR',
    lines: [
      { mealId: m.lentilSoup.id, servings: 40, plannedDate: addDays(0), sponsorSupplierId: null, operationalPlanId: null, recipeVersionId: null },
      { mealId: m.lentilSoup.id, servings: 10, plannedDate: addDays(0), sponsorSupplierId: null, operationalPlanId: null, recipeVersionId: null },
      { mealId: m.riceChicken.id, servings: 20, plannedDate: addDays(3), sponsorSupplierId: null, operationalPlanId: null, recipeVersionId: null },
    ],
  })).id;
  const lines = (await api('GET', `/api/kitchen/production-requests/${q}`, admin)).lines;
  const soup = lines.find((l) => l.plannedServings === 40) ?? lines[0];
  const k = `kitchenId=${w.kitchenId}`;

  await s.proof('KR.1', 'lines paging: a page answers its size and X-Total-Count; no page = the whole list; search matches the meal name and the number', async () => {
    const all = await get(admin, `/api/kitchen/production-lines?${k}`);
    const page = await get(admin, `/api/kitchen/production-lines?${k}&page=0&pageSize=2`);
    const page2 = await get(admin, `/api/kitchen/production-lines?${k}&page=1&pageSize=2`);
    log(`  all ${all.body.length} (total ${all.total}); page0 ${page.body.length} total ${page.total}; page1 ${page2.body.length}`);
    eq(all.body.length, 3, 'whole list');
    eq(`${page.body.length}/${page.total}`, '2/3', 'first page');
    eq(page2.body.length, 1, 'second page');
    ok(new Set([...page.body, ...page2.body].map((l) => l.id)).size === 3, 'pages do not overlap');
    const byMeal = await get(admin, `/api/kitchen/production-lines?${k}&search=${encodeURIComponent('شوربة')}`);
    eq(byMeal.body.length, 2, 'search by meal name');
    const byNumber = await get(admin, `/api/kitchen/production-lines?${k}&search=${encodeURIComponent(soup.number)}`);
    ok(byNumber.body.some((l) => l.id === soup.id), 'search by number');
    const pct = await get(admin, `/api/kitchen/production-lines?${k}&search=${encodeURIComponent('%')}`);
    eq(pct.body.length, 0, '"%" is a literal, never a wildcard');
  });

  await s.proof('KR.2', 'facets: status counts over the same filters (the status filter itself left out), summing to the total; comma status filter', async () => {
    const f = await get(admin, `/api/kitchen/production-lines/facets?${k}&status=Draft`);
    log(`  facets ${JSON.stringify(f.body)}`);
    eq(f.body.total, 3, 'total ignores the status filter');
    eq(Object.values(f.body.facets.status).reduce((a, b) => a + b, 0), 3, 'counts sum to the total');
    const two = await get(admin, `/api/kitchen/production-lines?${k}&status=Draft,Ready`);
    eq(two.body.length, 3, 'comma list');
    const bad = await get(admin, `/api/kitchen/production-lines?${k}&status=Nope`);
    eq(bad.status, 400, 'unknown status');
    const big = await get(admin, `/api/kitchen/production-lines?${k}&page=0&pageSize=501`);
    eq(big.status, 400, 'page size above 500');
  });

  await s.proof('KR.3', 'board: an approved line with nothing received is Waiting at 0 %; received → Ready at 100 %; a run → InProduction; a future line is not on today\'s board', async () => {
    await api('POST', `/api/kitchen/production-requests/${q}/approve?supply=false`, admin, {});
    let b = await get(admin, `/api/kitchen/board?${k}`);
    let card = b.body.cards.find((c) => c.line.id === soup.id);
    log(`  approved: lane ${card.lane}, coverage ${card.coveragePercent}, missing ${card.missingItems}; cards ${b.body.cards.length}`);
    eq(card.lane, 'Waiting', 'waiting lane');
    ok(card.coveragePercent < 100 && card.missingItems >= 1, 'not covered');
    ok(!b.body.cards.some((c) => c.line.plannedDate > b.body.date), 'no future line');
    const mr = await api('POST', `/api/kitchen/production-lines/${soup.id}/request-materials`, admin, { sourceWarehouseId: w.main, purchase: false, requestedDeliveryDate: null, notes: null });
    await api('POST', `/api/inventory/stock-transfers/${mr.transferDocumentId}/dispatch`, admin, {});
    await api('POST', `/api/kitchen/transfers/${mr.transferDocumentId}/receive`, admin, { lines: null, shortfallReason: null });
    b = await get(admin, `/api/kitchen/board?${k}`);
    card = b.body.cards.find((c) => c.line.id === soup.id);
    log(`  received: lane ${card.lane}, coverage ${card.coveragePercent}`);
    eq(`${card.lane} ${card.coveragePercent}`, 'Ready 100', 'ready and covered');
    await api('POST', '/api/kitchen/production-runs', admin, { lineId: soup.id, runDate: null, startAtUtc: hoursAgo(3), endAtUtc: hoursAgo(2), servings: 30, ingredients: null, notes: null });
    b = await get(admin, `/api/kitchen/board?${k}`);
    card = b.body.cards.find((c) => c.line.id === soup.id);
    log(`  after a run: lane ${card.lane}, produced ${b.body.producedServings}/${b.body.plannedServings}; expiring ${b.body.expiringBatches.length}`);
    eq(card.lane, 'InProduction', 'in production');
    eq(b.body.producedServings, 30, 'produced today');
    ok(b.body.expiringBatches.some((x) => x.remaining === 30 && x.mealNameAr), 'the 6-hour batch is expiring within 24 h');
  });

  await s.proof('KR.4', 'board: money is null without Kitchen.Costing.View; a Cook of another kitchen sees none of these lines', async () => {
    const cook = await roleOnlyUser(admin, 'Cook', 'kv2krcook');
    const t = await userToken(admin, cook);
    const b = await get(t, `/api/kitchen/board?${k}`);
    log(`  Cook (not staffed): ${b.status}, cards ${b.body?.cards?.length}`);
    ok(b.status === 200 && b.body.cards.length === 0, 'out of scope');
    await api('POST', `/api/kitchens/${w.kitchenId}/staff`, admin, { employeeId: cook.id }, [204]);
    const b2 = await get(t, `/api/kitchen/board?${k}`);
    ok(b2.body.cards.length > 0 && b2.body.cards.every((c) => c.line.estCost === null && c.line.estPerServing === null), 'staffed: cards, no money');
  });

  await s.proof('KR.5', 'store item movements: newest first, by line, at most 200; values null without Kitchen.Costing.View; a Cook of another kitchen gets 404', async () => {
    const store = await get(admin, `/api/kitchen/store?${k}`);
    let item, mv;
    for (const i of store.body.items) {
      mv = await get(admin, `/api/kitchen/store/items/${i.itemId}?${k}`);
      item = i;
      if (mv.body?.movements?.some((r) => r.lineId === soup.id)) break;
    }
    const rows = mv.body.movements;
    log(`  ${item.itemNameAr}: ${rows.length} movements, kinds ${[...new Set(rows.map((r) => r.kind))].join(',')}`);
    ok(mv.status === 200 && rows.length > 0 && rows.length <= 200, 'some movements, capped');
    ok(rows.every((r, i) => i === 0 || rows[i - 1].atUtc >= r.atUtc), 'newest first');
    ok(rows.some((r) => r.lineId === soup.id && r.lineNumber === soup.number), 'names the line');
    ok(rows.some((r) => r.value !== null), 'admin sees values');
    const cook = await roleOnlyUser(admin, 'Cook', 'kv2krcook');
    const staffed = await get(await userToken(admin, cook), `/api/kitchen/store/items/${item.itemId}?${k}`);
    ok(staffed.status === 200 && staffed.body.movements.every((r) => r.value === null), 'staffed Cook: no money');
    const other = await roleOnlyUser(admin, 'Cook', 'kv2krcook2');
    const out = await get(await userToken(admin, other), `/api/kitchen/store/items/${item.itemId}?${k}`);
    log(`  Cook of another kitchen: ${out.status}`);
    eq(out.status, 404, 'out of scope');
  });

  return s.results;
}
