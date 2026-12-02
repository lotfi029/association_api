// KN (names instead of codes): a production request and a production line carry an Arabic name a person reads; the lists search
// it, a line falls back to its meal's name, the names lookup and the request timeline answer names.
//   node scripts/kproof/kv2/run.mjs kn
import { suite } from '../proofs/lib.mjs';
import { acceptanceMeals, addDays, api, eq, log, ok, world } from './kv2lib.mjs';

const line = (mealId, servings, nameAr) =>
  ({ mealId, servings, plannedDate: addDays(1), sponsorSupplierId: null, operationalPlanId: null, recipeVersionId: null, nameAr });

export default async function kn(admin) {
  const s = suite('kv2-kn');
  const w = await world(admin);
  const m = await acceptanceMeals(admin, w);
  const tagName = `KPROOF طلب رمضان ${Date.now() % 100000}`;
  const named = (await api('POST', '/api/kitchen/production-requests', admin, {
    kitchenId: w.kitchenId, seasonId: null, sponsorSupplierId: null, requestedOn: null, periodFrom: null, periodTo: null, responsibleEmployeeId: null,
    notes: 'KPROOF KN', nameAr: tagName, lines: [line(m.lentilSoup.id, 30, 'إفطار الجمعة'), line(m.riceChicken.id, 20, null)],
  })).id;
  const k = `kitchenId=${w.kitchenId}`;

  await s.proof('KN.1', 'a request keeps its name; one created without a name is named after its kitchen and date; the list searches the name', async () => {
    const detail = await api('GET', `/api/kitchen/production-requests/${named}`, admin);
    eq(detail.request.nameAr, tagName, 'request name');
    const unnamed = (await api('POST', '/api/kitchen/production-requests', admin, {
      kitchenId: w.kitchenId, seasonId: null, sponsorSupplierId: null, requestedOn: null, periodFrom: null, periodTo: null, responsibleEmployeeId: null,
      notes: 'KPROOF KN', lines: [],
    })).id;
    const d2 = await api('GET', `/api/kitchen/production-requests/${unnamed}`, admin);
    log(`  default name «${d2.request.nameAr}»`);
    ok(d2.request.nameAr.includes(' — '), 'default name = kitchen — date');
    const found = await api('GET', `/api/kitchen/production-requests?${k}&search=${encodeURIComponent(tagName)}`, admin);
    eq(found.map((r) => r.id).join(), named, 'search by name');
    const pct = await api('GET', `/api/kitchen/production-requests?${k}&search=${encodeURIComponent('%')}`, admin);
    eq(pct.length, 0, '"%" is a literal');
  });

  await s.proof('KN.2', 'a line shows its own name, else its meal; it carries its request name; rename any time; too long is 400', async () => {
    const lines = (await api('GET', `/api/kitchen/production-requests/${named}`, admin)).lines;
    const own = lines.find((l) => l.nameAr === 'إفطار الجمعة');
    const plain = lines.find((l) => l.nameAr == null);
    ok(own && plain, 'one named, one not');
    eq(own.displayNameAr, 'إفطار الجمعة', 'own name shown');
    eq(plain.displayNameAr, plain.mealNameAr, 'meal name when unnamed');
    eq(own.requestNameAr, tagName, 'request name on the line');
    await api('PUT', `/api/kitchen/production-lines/${plain.id}/name`, admin, { nameAr: 'غداء السبت' }, [204]);
    const after = await api('GET', `/api/kitchen/production-lines/${plain.id}`, admin);
    eq(after.line.nameAr, 'غداء السبت', 'renamed');
    await api('PUT', `/api/kitchen/production-lines/${plain.id}/name`, admin, { nameAr: '  ' }, [204]);
    const cleared = (await api('GET', `/api/kitchen/production-lines?${k}&search=${encodeURIComponent(plain.number)}`, admin))[0];
    eq(cleared.nameAr ?? null, null, 'blank clears the name');
    eq(cleared.displayNameAr, cleared.mealNameAr, 'back to the meal name');
    await api('PUT', `/api/kitchen/production-lines/${plain.id}/name`, admin, { nameAr: 'س'.repeat(121) }, [400]);
    const byLine = await api('GET', `/api/kitchen/production-lines?${k}&search=${encodeURIComponent('إفطار الجمعة')}`, admin);
    ok(byLine.some((l) => l.id === own.id), 'lines search the line name');
    const byRequest = await api('GET', `/api/kitchen/production-lines?${k}&search=${encodeURIComponent(tagName)}`, admin);
    eq(byRequest.length, 2, 'lines search the request name');
  });

  await s.proof('KN.3', 'the names lookup and the request timeline answer names', async () => {
    const lines = (await api('GET', `/api/kitchen/production-requests/${named}`, admin)).lines;
    const names = await api('GET', `/api/kitchen/production-lines/names?${lines.map((l) => `ids=${l.id}`).join('&')}`, admin);
    eq(names.length, 2, 'two names');
    ok(names.every((n) => n.nameAr && n.requestNameAr === tagName), 'name + request name for each');
    await api('GET', `/api/kitchen/production-lines/names?${Array.from({ length: 151 }, () => `ids=${crypto.randomUUID()}`).join('&')}`, admin, undefined, [400]);
    await api('POST', `/api/kitchen/production-requests/${named}/approve?supply=false`, admin, {}, [200, 204]);
    const t = await api('GET', `/api/kitchen/production-requests/${named}/timeline`, admin);
    eq(t.nameAr, tagName, 'timeline names the request');
    const lineEvents = t.events.filter((e) => e.lineNumber);
    ok(lineEvents.length > 0 && lineEvents.every((e) => e.lineNameAr), 'every line event has the line name');
  });

  await s.proof('KN.4', 'the request name is edited through the request update; blank is refused', async () => {
    const d = await api('GET', `/api/kitchen/production-requests/${named}`, admin);
    const body = { sponsorSupplierId: null, requestedOn: d.request.requestedOn, periodFrom: null, periodTo: null, responsibleEmployeeId: null, notes: null };
    await api('PUT', `/api/kitchen/production-requests/${named}`, admin, { ...body, nameAr: `${tagName} - معدل` }, [204]);
    eq((await api('GET', `/api/kitchen/production-requests/${named}`, admin)).request.nameAr, `${tagName} - معدل`, 'renamed');
    await api('PUT', `/api/kitchen/production-requests/${named}`, admin, { ...body, nameAr: ' ' }, [400]);
    await api('PUT', `/api/kitchen/production-requests/${named}`, admin, body, [204]);
    eq((await api('GET', `/api/kitchen/production-requests/${named}`, admin)).request.nameAr, `${tagName} - معدل`, 'no name sent = kept');
  });

  return s.results;
}
