// KRP (kitchen reports «تقارير المطبخ», 2026-12-11): GET /api/kitchen/reports/overview, the draft-PO decision
// («بانتظار الإرسال»), partial periods, late lines, and money hidden from a Cook. Ticket 102: the value of wasted meals, the value
// of the store now and each sponsor's lines are compared with the meal-waste, store-stock and production period reports. The home's
// servings produced of the day's plan are compared with the servings whose production ended that day.
//   node scripts/kproof/kv2/run.mjs krp
import { suite, userToken } from '../proofs/lib.mjs';
import { roleOnlyUser } from '../inv3/inv3lib.mjs';
import { addDays, api, eq, log, ok, opening, sql1 } from './kv2lib.mjs';
import { pnkWorld } from './pnk.mjs';

const BASE = process.env.AMS_API_URL ?? 'http://localhost:5280';
async function get(token, path) {
  const r = await fetch(`${BASE}${path}`, { headers: { Authorization: `Bearer ${token}` } });
  return { status: r.status, body: await r.json().catch(() => null) };
}
const wait = (ms) => new Promise((r) => setTimeout(r, ms));
const DONOR_TYPE = '019ae000-0000-7000-8000-000000005702'; // SupplierType.DonorIndividualId: may sponsor a line
const total = (rows, field) => Number(rows.reduce((t, r) => t + Number(r[field] ?? 0), 0).toFixed(2));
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
  // Ticket 102. A sponsor with three lines: one produced today (6 servings: materials 0.48 × 45 + 0.12 × 15 + 0.06 × 70 = 27.60,
  // other costs 12, so 39.60 and 6.60 a meal), one planned today and not produced, one planned after the period. A line with no
  // sponsor is produced too. Two meals of the sponsor's batch are wasted (13.20). A second kitchen warehouse holds 5 × 45 = 225.
  const sponsorName = `KPROOF KRP كفيل ${w.t}`;
  const sponsor = (await api('POST', '/api/suppliers', admin, {
    nameAr: sponsorName, supplierType: null, phone: null, email: null, address: null, contactPerson: null, taxNumber: null,
    notes: 'KPROOF KRP', supplierTypeId: DONOR_TYPE,
  }, [201])).id;
  const produce = async (servings, extra) => {
    const id = await newLine(servings, { warehouseId: w.main, plannedDate: to, ...extra });
    await api('POST', `/api/kitchen/production-lines/${id}/activate`, admin, {});
    await api('POST', `/api/kitchen/production-lines/${id}/other-costs`, admin, { nameAr: 'عمالة', unitAmount: 12, quantity: 1, note: 'KPROOF KRP' }, [201]);
    await api('POST', `/api/kitchen/production-lines/${id}/start`, admin, {});
    await api('POST', `/api/kitchen/production-lines/${id}/finish`, admin, { servings, ingredients: null, notes: 'KPROOF KRP' });
    return id;
  };
  const sponsored = await produce(6, { sponsorSupplierId: sponsor });
  await newLine(4, { sponsorSupplierId: sponsor, plannedDate: to });
  await newLine(3, { sponsorSupplierId: sponsor, plannedDate: addDays(1) });
  await produce(5, {});
  const batch = sql1(`select "Id" from kit."MealBatches" where "ProductionLineId"='${sponsored}'`);
  const waste = (await api('POST', '/api/kitchen/meal-waste', admin, { mealBatchId: batch, quantity: 2, reason: 'Spoiled', notes: 'KPROOF KRP' })).id;
  const second = await w.warehouse(`KPROOF KRP مخزن ثان ${w.t}`);
  await api('POST', '/api/kitchen/warehouses', admin, { warehouseId: second, makeDefault: false });
  await opening(admin, second, [[w.items.lentils, 5, 45]]);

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
    // Ticket 102: the new money is null too, never 0; counts, names and ids stay.
    eq(r.body.meals.wastedValue, null, 'value of wasted meals');
    ok(r.body.meals.wasted >= 2, 'the wasted servings stay');
    eq(r.body.materials.storeValueNow, null, 'value of the store');
    ok(r.body.sponsors.every((x) => x.cost === null), 'every sponsor cost');
    const own = r.body.sponsors.find((x) => x.supplierId === sponsor);
    ok(own, 'the sponsor stays');
    eq(own.supplierNameAr, sponsorName, 'sponsor name');
    eq(own.lines, 2, 'sponsor lines');
    eq(own.produced, 6, 'sponsor meals');
  });

  await s.proof('KRP.5', 'validation: an unknown groupBy or a reversed period is 400', async () => {
    eq((await get(admin, `/api/kitchen/reports/overview?${q}&groupBy=hour`)).status, 400, 'groupBy');
    eq((await get(admin, `/api/kitchen/reports/overview?from=${to}&to=${from}`)).status, 400, 'reversed');
    log('  KRP.5 ok');
  });

  await s.proof('KRP.6', 'the value of wasted meals = the meal-waste report over the same dates', async () => {
    const o = (await get(admin, `/api/kitchen/reports/overview?${q}`)).body;
    const rows = await api('GET', `/api/kitchen/reports/meal-waste?${q}`, admin);
    eq(rows.find((r) => r.wasteId === waste)?.value, 13.2, 'the report values the two wasted meals');
    eq(o.meals.wastedValue, total(rows, 'value'), 'overview = report');
    ok(o.meals.wastedValue >= 13.2, 'more than zero');
    const before = `from=${from}&to=${addDays(-1)}`; // ends before today's waste
    const past = (await get(admin, `/api/kitchen/reports/overview?${before}`)).body;
    eq(past.meals.wastedValue, total(await api('GET', `/api/kitchen/reports/meal-waste?${before}`, admin), 'value'), 'overview = report, up to yesterday');
    ok(o.meals.wastedValue - past.meals.wastedValue > 13.1999, 'today\'s waste is only in the period that holds it');
  });

  await s.proof('KRP.7', 'the value of the store = the store-stock report over every kitchen warehouse, and it is today\'s value whatever the period', async () => {
    const o = (await get(admin, `/api/kitchen/reports/overview?${q}`)).body;
    const rows = await api('GET', '/api/kitchen/reports/store-stock', admin);
    eq(o.materials.storeValueNow, total(rows, 'value'), 'overview = report');
    const main = total(await api('GET', `/api/kitchen/reports/store-stock?warehouseId=${w.main}`, admin), 'value');
    const other = total(await api('GET', `/api/kitchen/reports/store-stock?warehouseId=${second}`, admin), 'value');
    ok(main > 0, 'the first warehouse has stock');
    eq(other, 225, 'the second warehouse has stock');
    ok(o.materials.storeValueNow >= main + other - 0.0001, 'both warehouses are in the total');
    const past = (await get(admin, `/api/kitchen/reports/overview?from=${from}&to=${addDays(-10)}`)).body;
    eq(past.materials.storeValueNow, o.materials.storeValueNow, 'a past period shows the same value of now');
  });

  await s.proof('KRP.8', 'each sponsor\'s lines, meals and cost = the production period report over the same dates; a line with no sponsor is in neither', async () => {
    const o = (await get(admin, `/api/kitchen/reports/overview?${q}`)).body;
    const p = await api('GET', `/api/kitchen/reports/production?${q}`, admin);
    const pick = (x) => [x.supplierId, x.supplierNameAr, x.lines, x.produced, x.cost];
    eq(JSON.stringify(o.sponsors.map(pick)), JSON.stringify(p.sponsors.map(pick)), 'overview = report, row by row');
    const own = o.sponsors.find((x) => x.supplierId === sponsor);
    ok(own, 'the sponsor is listed');
    eq(own.supplierNameAr, sponsorName, 'name');
    eq(own.lines, 2, 'the two lines planned in the period, not the one after it');
    eq(own.produced, 6, 'meals produced');
    eq(own.cost, 39.6, 'materials + other costs');
    ok(o.sponsors.every((x) => x.supplierId), 'no row without a sponsor');
    ok(o.sponsors.reduce((t, x) => t + x.lines, 0) < p.production.lines, 'the lines with no sponsor are only in the report\'s totals');
    const past = (await get(admin, `/api/kitchen/reports/overview?from=${from}&to=${addDays(-1)}`)).body;
    ok(!past.sponsors.some((x) => x.supplierId === sponsor), 'not in a period that ends before his lines');
  });

  await s.proof('KRP.9', 'names carry the id of their record: a purchase order\'s line, a batch\'s meal', async () => {
    const o = (await get(admin, `/api/kitchen/reports/overview?${q}`)).body;
    eq(o.purchases.orders.find((x) => x.id === poId)?.lineId, late, 'the order names its line');
    for (const po of o.purchases.orders) {
      if (po.lineNumber === null) eq(po.lineId, null, `${po.number}: no line, no id`);
      else eq(sql1(`select "Number" from kit."ProductionLines" where "Id"='${po.lineId}'`), po.lineNumber, `${po.number}: the id is the line's`);
    }
    ok(o.meals.batches.length > 0, 'a batch expires within 24 hours');
    for (const b of o.meals.batches) eq(b.mealId, sql1(`select "MealId" from kit."MealBatches" where "Id"='${b.batchId}'`), `${b.number}: the meal`);
  });

  await s.proof('KRP.10', 'the home\'s producedOfPlannedToday counts the lines planned for the day whatever day they finished; producedToday, the notice and the reports count by the day production ended', async () => {
    const FIGURES = ['plannedToday', 'producedToday', 'producedOfPlannedToday', 'plannedInPeriod', 'producedInPeriod'];
    const home = (last = to) => api('GET', `/api/kitchen/home?from=${from}&to=${last}&groupBy=day`, admin);
    // Every figure moves by exactly the given amount (0 when not named): the database holds other lines.
    const moved = (before, after, by, what) => {
      for (const f of FIGURES) eq(Number(after.kpis[f].value) - Number(before.kpis[f].value), by[f] ?? 0, `${what}: ${f}`);
    };
    const previousMoved = (before, after, by, what) => {
      for (const f of FIGURES.slice(0, 3)) eq(Number(after.kpis[f].previous) - Number(before.kpis[f].previous), by[f] ?? 0, `${what}: ${f}, a week earlier`);
    };
    // A line made for today, moved back by SQL while it waits, then finished today with `servings` of its `planned` meals.
    const finishToday = async (planned, servings, daysBack = 0) => {
      const id = await newLine(planned, { warehouseId: w.main, plannedDate: to });
      await api('POST', `/api/kitchen/production-lines/${id}/activate`, admin, {});
      if (daysBack) sql1(`update kit."ProductionLines" set "PlannedDate" = '${addDays(-daysBack)}' where "Id"='${id}' returning 1`);
      await api('POST', `/api/kitchen/production-lines/${id}/start`, admin, {});
      await api('POST', `/api/kitchen/production-lines/${id}/finish`, admin, { servings, ingredients: null, notes: 'KPROOF KRP' });
      eq(sql1(`select l."ProducedServings" || ' / ' || (select sum(r."Servings") from kit."ProductionRuns" r where r."LineId"=l."Id") from kit."ProductionLines" l where l."Id"='${id}'`),
        `${servings} / ${servings}`, 'the line\'s produced servings = its runs');
    };

    const h0 = await home(), y0 = await home(addDays(-1));
    ok(h0.kpis.producedOfPlannedToday, 'the home has the figure');

    await finishToday(7, 7, 1);
    const h1 = await home(), y1 = await home(addDays(-1));
    moved(h0, h1, { producedToday: 7, plannedInPeriod: 7, producedInPeriod: 7 }, 'planned yesterday, finished today');
    previousMoved(h0, h1, {}, 'planned yesterday, finished today');
    moved(y0, y1, { plannedToday: 7, producedOfPlannedToday: 7, plannedInPeriod: 7 }, 'the same line on the home of yesterday');

    await finishToday(8, 5);
    const h2 = await home();
    moved(h1, h2, { plannedToday: 8, producedToday: 5, producedOfPlannedToday: 5, plannedInPeriod: 8, producedInPeriod: 5 }, 'planned 8 today, finished today with 5');

    const cancelled = await newLine(4, { warehouseId: w.main, plannedDate: to });
    moved(h2, await home(), { plannedToday: 4, plannedInPeriod: 4 }, 'a line planned today, not produced');
    await api('POST', `/api/kitchen/production-lines/${cancelled}/cancel`, admin, { reason: 'KPROOF KRP' });
    const h3 = await home();
    moved(h2, h3, {}, 'the line cancelled');

    await finishToday(6, 6, 7);
    const h4 = await home();
    moved(h3, h4, { producedToday: 6, plannedInPeriod: 6, producedInPeriod: 6 }, 'planned a week ago, finished today');
    previousMoved(h3, h4, { plannedToday: 6, producedOfPlannedToday: 6 }, 'planned a week ago, finished today');
    const kpi = h4.kpis.producedOfPlannedToday;
    ok(Math.abs(kpi.changePercent - (kpi.value - kpi.previous) * 100 / kpi.previous) < 0.0501, 'the change is against the same weekday a week earlier');

    // At most three notices can apply, so the production one is never cut off the list.
    const change = h4.kpis.producedToday.changePercent;
    const notice = change === null ? undefined : change >= 20 ? 'ProductionUp' : change <= -20 ? 'ProductionDown' : undefined;
    eq(h4.insights.find((x) => x.kind.startsWith('Production'))?.kind, notice, 'the notice follows producedToday');
    eq(h4.series.reduce((t, b) => t + b.produced, 0), Number(h4.kpis.producedInPeriod.value), 'the bars count by the day production ended');
    const o = (await get(admin, `/api/kitchen/reports/overview?${q}&groupBy=day`)).body;
    eq(JSON.stringify(o.home.kpis), JSON.stringify(h4.kpis), 'the overview shares the home\'s figures');
    eq(o.production.produced, Number(h4.kpis.producedInPeriod.value), 'the overview\'s production counts by the day production ended');
  });

  return s.results;
}
