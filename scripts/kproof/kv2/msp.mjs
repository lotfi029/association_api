// MSP: meals to sponsors (a donor on each Sponsor-mode line, never a vendor), the sponsor profile's received meals, the
// season-ended decision, «الطريقة» gone and planning routes 410.
//   node scripts/kproof/kv2/run.mjs msp
import { suite } from '../proofs/lib.mjs';
import { supplier } from '../inv3/inv3lib.mjs';
import { acceptanceMeals, addDays, api, eq, expectError, log, ok, sql1, today, world } from './kv2lib.mjs';

const BASE = process.env.AMS_API_URL ?? 'http://localhost:5280';
async function get(token, path) {
  const r = await fetch(`${BASE}${path}`, { headers: { Authorization: `Bearer ${token}` } });
  return { status: r.status, body: await r.json().catch(() => null) };
}
const lineBody = (mealId, servings) => ({ mealId, servings, plannedDate: addDays(0), sponsorSupplierId: null, recipeVersionId: null, nameAr: null });
const supplierBody = (nameAr, supplierType) => ({ nameAr, supplierType, phone: null, email: null, address: null, contactPerson: null, taxNumber: null, notes: null });

export default async function msp(admin) {
  const s = suite('kv2-msp');
  const w = await world(admin);
  const m = await acceptanceMeals(admin, w);
  // Ready meals: one produced batch of 40.
  const req = (await api('POST', '/api/kitchen/production-requests', admin, {
    kitchenId: w.kitchenId, seasonId: null, sponsorSupplierId: null, requestedOn: null, periodFrom: null, periodTo: null, responsibleEmployeeId: null,
    notes: 'KPROOF MSP', nameAr: `KPROOF MSP ${w.t}`, lines: [lineBody(m.lentilSoup.id, 40)],
  })).id;
  await api('POST', `/api/kitchen/production-requests/${req}/approve?supply=false`, admin, {});
  const [line] = (await api('GET', `/api/kitchen/production-requests/${req}`, admin)).lines;
  const mr = await api('POST', '/api/kitchen/dev/line-transfer', admin, { lineId: line.id, sourceWarehouseId: w.main });
  await api('POST', `/api/inventory/stock-transfers/${mr.transferDocumentId}/dispatch`, admin, {});
  await api('POST', `/api/kitchen/transfers/${mr.transferDocumentId}/receive`, admin, { lines: null, shortfallReason: null });
  await api('POST', `/api/kitchen/production-lines/${line.id}/start`, admin, {});
  await api('POST', `/api/kitchen/production-lines/${line.id}/finish`, admin, { servings: 40, ingredients: null, notes: 'KPROOF MSP' });

  const donor = (await api('POST', '/api/suppliers', admin, supplierBody(`KPROOF متبرع وجبات ${w.t}`, 'DonorIndividual'))).id;
  const vendor = await supplier(admin, true);
  const dist = (mode, lines) => ({ kitchenId: w.kitchenId, seasonId: null, mode, destinationId: null, recipientNote: null, plannedDate: today(), lines });
  const sponsorLine = (supplierId, quantity = 5) => ({ mealId: m.lentilSoup.id, familyId: null, quantity, overrideBatchId: null, supplierId });

  let distId;
  await s.proof('MSP.1', 'a Sponsor-mode distribution with a donor line goes Draft → Approved → Dispatched → Delivered', async () => {
    distId = (await api('POST', '/api/kitchen/meal-distributions', admin, dist('Sponsor', [sponsorLine(donor, 5)]))).id;
    const d0 = await api('GET', `/api/kitchen/meal-distributions/${distId}`, admin);
    eq(d0.mode, 'Sponsor', 'mode');
    eq(d0.lines[0].supplierId, donor, 'line supplier');
    ok(d0.lines[0].supplierNameAr?.includes('KPROOF'), 'supplier name');
    ok(!('method' in d0), 'no method field');
    await api('POST', `/api/kitchen/meal-distributions/${distId}/approve`, admin, {});
    await api('POST', `/api/kitchen/meal-distributions/${distId}/dispatch`, admin, {});
    const listed = await api('GET', `/api/kitchen/meal-distributions?supplierId=${donor}`, admin);
    eq(listed.map((x) => x.id).join(), distId, 'supplierId filter');
  });

  await s.proof('MSP.2', 'a donor on a live distribution can\'t become a Vendor (409, names the distribution)', async () => {
    await expectError('PUT', `/api/suppliers/${donor}`, admin, { id: donor, ...supplierBody(`KPROOF متبرع وجبات ${w.t}`, 'Vendor') }, 409, 'Supplier.HasSponsorships');
  });

  await s.proof('MSP.3', 'deliver; the sponsor profile shows the meals the donor received', async () => {
    await api('POST', `/api/kitchen/meal-distributions/${distId}/deliver`, admin, { actualDate: today(), receiverName: 'KPROOF', lines: null, shortfallReason: null });
    const r = await get(admin, `/api/kitchen/reports/sponsors/${donor}`);
    eq(r.status, 200, 'sponsor summary');
    log(`  received ${JSON.stringify(r.body.received)}`);
    eq(r.body.received.distributionCount, 1, 'distributions');
    eq(r.body.received.servingsDelivered, 5, 'delivered');
    eq(r.body.received.latest[0].id, distId, 'latest');
    // Delivered = no longer live: the type change is allowed again (then put back).
    await api('PUT', `/api/suppliers/${donor}`, admin, { id: donor, ...supplierBody(`KPROOF متبرع وجبات ${w.t}`, 'DonorIndividual') });
  });

  await s.proof('MSP.4', 'refused: a vendor (SponsorIsVendor), Sponsor mode with no donor (SponsorRequired), a donor outside Sponsor mode (SponsorNotAllowed)', async () => {
    await expectError('POST', '/api/kitchen/meal-distributions', admin, dist('Sponsor', [sponsorLine(vendor)]), 409, 'MealDistribution.SponsorIsVendor');
    await expectError('POST', '/api/kitchen/meal-distributions', admin, dist('Sponsor', [sponsorLine(null)]), 400, 'MealDistribution.SponsorRequired');
    const bulk = { ...dist('Bulk', [sponsorLine(donor)]), recipientNote: 'KPROOF' };
    await expectError('POST', '/api/kitchen/meal-distributions', admin, bulk, 400, 'MealDistribution.SponsorNotAllowed');
  });

  await s.proof('MSP.5', 'an Active season past its end date is a SeasonEnded decision with «فتح الموسم» (test kitchen only, restored)', async () => {
    const end = sql1(`select "EndDate" from kit."Seasons" where "Id"='${w.season}'`);
    sql1(`update kit."Seasons" set "EndDate" = '${addDays(-3)}' where "Id"='${w.season}' returning 1`);
    try {
      const d = await get(admin, `/api/kitchen/decisions?kitchenId=${w.kitchenId}`);
      const x = d.body.items.find((i) => i.kind === 'SeasonEnded');
      ok(x, 'SeasonEnded listed');
      eq(x.entityId, w.season, 'the season');
      eq(x.actions.join(), 'openSeason', 'action');
      eq(x.severity, 'Warning', '3 days = Warning');
      log(`  «${x.title}» ${x.detail}`);
    } finally {
      sql1(`update kit."Seasons" set "EndDate" = '${end}' where "Id"='${w.season}' returning 1`);
    }
  });

  await s.proof('MSP.6', 'planning routes and reports answer 410', async () => {
    for (const p of ['/api/kitchen/operational-plans', '/api/kitchen/meal-plans', '/api/kitchen/reports/missed', '/api/kitchen/reports/planning-history']) {
      eq((await get(admin, p)).status, 410, p);
    }
    eq(sql1(`select count(*) from information_schema.tables where table_schema='kit' and table_name in ('OperationalPlans','SeasonMealPlans')`), '0', 'tables dropped');
  });
  return s.results;
}
