// KH: response time of the kitchen home and decisions at ~50 production lines in one kitchen (plan Part B, p95 < 300 ms).
//   node scripts/kproof/kv2/kh-perf.mjs
import { adminToken, log } from '../proofs/lib.mjs';
import { acceptanceMeals, addDays, api, world } from './kv2lib.mjs';

const BASE = process.env.AMS_API_URL ?? 'http://localhost:5280';
const admin = await adminToken();
const w = await world(admin);
const m = await acceptanceMeals(admin, w);
for (let r = 0; r < 5; r++) {
  const lines = Array.from({ length: 10 }, (_, i) => ({
    mealId: (i % 2 ? m.lentilSoup : m.riceChicken).id, servings: 20 + i, plannedDate: addDays(i % 7 - 3),
    sponsorSupplierId: null, operationalPlanId: null, recipeVersionId: null, nameAr: null,
  }));
  const req = (await api('POST', '/api/kitchen/production-requests', admin, {
    kitchenId: w.kitchenId, seasonId: null, sponsorSupplierId: null, requestedOn: null, periodFrom: null, periodTo: null,
    responsibleEmployeeId: null, notes: 'KPROOF KH perf', nameAr: `KPROOF KH perf ${w.t} ${r}`, lines,
  })).id;
  await api('POST', `/api/kitchen/production-requests/${req}/approve?supply=false`, admin, {});
}
async function time(path) {
  const ms = [];
  for (let i = 0; i < 40; i++) {
    const t0 = performance.now();
    const r = await fetch(`${BASE}${path}`, { headers: { Authorization: `Bearer ${admin}` } });
    await r.arrayBuffer();
    if (r.status !== 200) throw new Error(`${path} ${r.status}`);
    ms.push(performance.now() - t0);
  }
  ms.sort((a, b) => a - b);
  return { p50: ms[19].toFixed(0), p95: ms[37].toFixed(0), max: ms[39].toFixed(0) };
}
for (const p of [`/api/kitchen/home?kitchenId=${w.kitchenId}`, `/api/kitchen/decisions?kitchenId=${w.kitchenId}`, '/api/kitchen/home', '/api/kitchen/decisions']) {
  log(`${p.replace(w.kitchenId, '<kitchen>')} ${JSON.stringify(await time(p))} ms`);
}
