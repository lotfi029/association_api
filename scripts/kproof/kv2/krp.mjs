// KRP (kitchen reports «تقارير المطبخ», 2026-12-11): GET /api/kitchen/reports/overview, the draft-PO decision
// («بانتظار التأكيد»), partial periods, late lines, and money hidden from a Cook. Ticket 102: the value of wasted meals, the value
// of the store now and each sponsor's lines are compared with the meal-waste, store-stock and production period reports. The home's
// servings produced of the day's plan are compared with the servings whose production ended that day.
// Issue 119 (KRP.11 - KRP.15): the ten paged kitchen reports sort by a column title. A transfer to a line is made by a Development API
// only (association_docs#250), so on a stack its report is left out of KRP.12 and KRP.14, and the lines that got one buy instead.
//   node scripts/kproof/kv2/run.mjs krp
import { suite, userToken, waitFor } from '../proofs/lib.mjs';
import { roleOnlyUser } from '../inv3/inv3lib.mjs';
import { instant, missing, parseCsv, sorted } from '../inv3/reports.mjs';
import { addDays, api, eq, hasDevRoutes, log, ok, opening, sql1 } from './kv2lib.mjs';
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

  await s.proof('KRP.3', 'fix 2: a kitchen Draft PO is «بانتظار التأكيد» in the decisions and the purchases section', async () => {
    const dec = await get(admin, '/api/kitchen/decisions');
    eq(dec.status, 200, 'decisions');
    const row = dec.body.items.find((x) => x.key?.startsWith(`PoAwaitingSend:${poId}`));
    ok(row, 'the draft PO is a decision');
    eq(row.kind, 'PoAwaitingSend', 'kind');
    const o = (await get(admin, `/api/kitchen/reports/overview?${q}`)).body;
    const po = o.purchases.orders.find((x) => x.id === poId);
    ok(po, 'the draft PO is listed');
    eq(po.statusAr, 'بانتظار التأكيد', 'status word');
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

  await sorting(s, admin, { w, newLine, day: to });
  return s.results;
}

// ---------------------------------------------------------------- issue 119: the ten paged reports sort by a column title

/** The words the reports show (twins of KitchenLabels and KitchenReportCsv), written again so the proof does not lean on them. */
const WORDS = {
  line: {
    Draft: 'مسودة', AwaitingMaterials: 'بانتظار المواد', AwaitingPurchase: 'بانتظار الشراء', MaterialsRejected: 'رُفضت المواد', Ready: 'جاهز للإنتاج', InProduction: 'قيد الإنتاج',
    PartiallyProduced: 'أُنتج جزئيًا', ToClose: 'بانتظار الإغلاق', Produced: 'مكتمل الإنتاج', ClosedShort: 'أُغلق ناقصًا', Cancelled: 'ملغى',
  },
  transfer: { Draft: 'مسودة', Submitted: 'منفَّذ', InTransit: 'في الطريق', Cancelled: 'ملغى' },
  document: { Draft: 'مسودة', Confirmed: 'مؤكد', Cancelled: 'ملغى' },
  waste: { Expired: 'منتهي الصلاحية', Spoiled: 'فاسد', Leftover: 'فائض غير مستهلك', Other: 'غير ذلك' },
  writeOff: { Expired: 'منتهي الصلاحية', Spoiled: 'فاسد', Damaged: 'تالف', Other: 'غير ذلك' },
  kind: { OutsideRecipe: 'خارج الوصفة', RecipeIncrease: 'زيادة على الوصفة' },
  extra: { SponsorTaste: 'ذوق الكفيل', MoreBeneficiaries: 'زيادة المستفيدين', RecipeShortfall: 'نقص في الوصفة', Packaging: 'تغليف', Other: 'أخرى' },
  charge: { Production: 'على تكلفة الوجبة', KitchenOverhead: 'مصروفات المطبخ العامة' },
  extraStatus: { Approved: 'مضافة', Cancelled: 'ملغاة' },
};
const word = (table, value) => WORDS[table][value] ?? value;
const map = (q) => JSON.parse(sql1(q) || '{}');

async function sorting(s, admin, { w, newLine, day }) {
  const { items: i, meals: m, t } = w;
  const transfers = await hasDevRoutes(admin); // only a Development API makes a transfer to a line
  const url = (path, query) => `${path}${path.includes('?') ? '&' : '?'}${query}`;
  const read = async (path, token) => {
    const r = await fetch(`${BASE}${path}`, { headers: { Authorization: `Bearer ${token}` } });
    ok(r.status === 200, `GET ${path} -> ${r.status}`);
    return r;
  };
  /** Every row, read page by page; the total in the header must be the rows that came. */
  const readAll = async (path, sort, size, token = admin) => {
    const rows = [];
    for (let page = 0; ; page++) {
      const r = await read(url(path, `page=${page}&pageSize=${size}${sort ? `&sort=${sort}` : ''}`), token);
      const part = await r.json();
      rows.push(...part);
      if (part.length === size) continue;
      eq(r.headers.get('x-total-count'), String(rows.length), `${path} sort=${sort}: X-Total-Count`);
      return rows;
    }
  };
  const csv = async (path, sort) =>
    parseCsv((await (await read(url(path, `format=csv${sort ? `&sort=${sort}` : ''}`), admin)).text()).replaceAll('\r', '').trimEnd()).slice(1);
  const same = (actual, expected, what) => {
    const at = actual.findIndex((x, n) => x !== expected[n]);
    if (actual.length !== expected.length || at >= 0) ok(false, `${what}: ${actual.length} rows for ${expected.length}, first difference at ${at}: got ${actual[at]}, expected ${expected[at]}`);
  };
  const pageOf = (rows) => Math.min(200, Math.max(2, Math.ceil(rows.length / 3)));
  const both = (key) => [key, `-${key}`];

  /** Filled by KRP.11: what the rows do not say themselves - the instants, and the order of the numbers that SQL sorts by. */
  const from = {};

  await s.proof('KRP.11', 'sort data: lines, transfers, waste, write-offs, returns and extras whose values differ, tie and are missing', async () => {
    const line = '/api/kitchen/production-lines';
    const meal = async (nameAr, rows) => {
      const id = (await api('POST', '/api/kitchen/meals', admin, { nameAr: `${nameAr} ${t}`, categoryId: null, unitLabel: 'وجبة', shelfLife: 6, shelfLifeUnit: 'Hours', description: 'KPROOF KRP' })).id;
      const version = (await api('POST', `/api/kitchen/meals/${id}/recipe-versions`, admin, { nameAr: `وصفة ${nameAr}`, mode: 'PerMeal', yieldServings: 1, copyFromVersionId: null })).id;
      for (const [itemId, qty] of rows) await api('POST', `/api/kitchen/recipe-versions/${version}/ingredients`, admin, { itemId, uomId: null, qty, notes: null });
      await api('POST', `/api/kitchen/recipe-versions/${version}/activate`, admin, {});
      return id;
    };
    const ten = await meal('KPROOF فول 10', [[i.rice, 0.1], [i.oil, 0.01]]);
    const nine = await meal('KPROOF فول 9', [[i.lentils, 0.05], [i.chicken, 0.1], [i.onion, 0.02]]);
    const kitchen = async (nameAr) => {
      const warehouseId = await w.warehouse(`${nameAr} ${t}`);
      await api('POST', '/api/kitchen/warehouses', admin, { warehouseId, makeDefault: false });
      return warehouseId;
    };
    const stocked = await kitchen('KPROOF KRP إنتاج'), fed = await kitchen('KPROOF KRP تحويلات');
    const back = await w.warehouse(`KPROOF KRP مرتجعات ${t}`);
    await opening(admin, stocked, [[i.rice, 100, 31], [i.chicken, 100, 118], [i.oil, 40, 72], [i.onion, 60, 15], [i.lentils, 80, 44]]);

    const approved = async (mealId, servings, days, warehouseId = stocked) => {
      const id = await newLine(servings, { mealId, warehouseId, plannedDate: addDays(days) });
      await api('POST', `${line}/${id}/activate`, admin, {});
      return id;
    };
    /** Started `hours` ago (the run takes its start from the line's first run), then finished. Returns the batch. */
    const produce = async (id, servings, hours, ingredients = null) => {
      await api('POST', `${line}/${id}/start`, admin, {});
      if (hours) sql1(`update kit."ProductionLines" set "FirstRunAtUtc" = now() - interval '${hours} hours' where "Id"='${id}' returning 1`);
      await api('POST', `${line}/${id}/finish`, admin, { servings, ingredients, notes: 'KPROOF KRP' });
      return sql1(`select "Id" from kit."MealBatches" where "ProductionLineId"='${id}'`);
    };
    const extra = async (lineId, itemId, quantity, kind, reasonCategory, charge) =>
      (await api('POST', '/api/kitchen/extras', admin, { lineId, itemId, quantity, kind, reasonCategory, reasonText: 'KPROOF KRP', charge })).id;

    const a = await approved(m.riceChicken.id, 10, 0);
    await api('POST', `${line}/${a}/other-costs`, admin, { nameAr: 'عمالة', unitAmount: 12, quantity: 1, note: 'KPROOF KRP' }, [201]);
    const batchA = await produce(a, 10, 3, [{ itemId: i.rice, consumed: 1.5, wasted: 0.5, varianceReason: null }]);
    const b = await approved(m.riceChicken.id, 20, 1);
    await extra(b, i.lentils, 2, 'OutsideRecipe', 'SponsorTaste', 'Production');
    const batchB = await produce(b, 15, 1, [{ itemId: i.chicken, consumed: 5, wasted: 0.2, varianceReason: 'KPROOF' }]);
    const c = await approved(m.lentilSoup.id, 12, 0);
    await extra(c, i.rice, 1, 'OutsideRecipe', 'Packaging', 'KitchenOverhead');
    const batchC = await produce(c, 12, 0);
    const d = await approved(ten, 8, 2), e = await approved(nine, 6, 0);
    await extra(d, i.lentils, 1, 'OutsideRecipe', 'Packaging', 'KitchenOverhead');
    await extra(e, i.rice, 1, 'OutsideRecipe', 'Packaging', 'KitchenOverhead');
    const batchD = await produce(d, 8, 2), batchE = await produce(e, 6, 0);
    await newLine(5, { mealId: m.riceChicken.id, warehouseId: stocked, plannedDate: addDays(2) }); // a draft: no estimate, no run
    const open = await approved(m.lentilSoup.id, 9, 1);
    sql1(`update kit."ProductionLines" set "EstReadyDate" = "PlannedDate" + 1 where "Id"='${open}' returning 1`);
    await extra(open, i.rice, 1, 'OutsideRecipe', 'Other', 'Production');
    await extra(open, i.lentils, 2, 'RecipeIncrease', 'MoreBeneficiaries', 'Production');
    await extra(open, i.onion, 1.5, 'RecipeIncrease', 'RecipeShortfall', 'KitchenOverhead');
    await api('POST', `/api/kitchen/extras/${await extra(open, i.chicken, 1, 'OutsideRecipe', 'Packaging', 'Production')}/cancel`, admin, { reason: 'KPROOF KRP' });
    await extra(await approved(m.riceChicken.id, 4, 3, w.empty), i.rice, 3, 'RecipeIncrease', 'Other', 'Production'); // an empty warehouse: no rate, so no value

    for (const [batch, quantity, reason] of [[batchA, 2, 'Expired'], [batchB, 3, 'Spoiled'], [batchC, 1, 'Leftover'], [batchA, 1, 'Other'], [batchE, 1, 'Leftover'], [batchD, 2, 'Spoiled']]) {
      await api('POST', '/api/kitchen/meal-waste', admin, { mealBatchId: batch, quantity, reason, notes: 'KPROOF KRP' });
    }

    /** Buys these for the line, and the kitchen receives them all: they stay on the line. */
    const buy = async (lineId, rows) => {
      await api('POST', `${line}/${lineId}/purchase-order`, admin, {
        lineIds: null, destinationWarehouseId: null, supplierId: null, purchaseOrderId: null, requestedDeliveryDate: null, notes: 'KPROOF KRP', sendForApproval: true,
        items: rows.map(([itemId, quantity]) => ({ itemId, quantity, uomId: null, unitPrice: 30, lineId })),
      });
      const order = await waitFor(async () => (await api('GET', `${line}/${lineId}`, admin)).materialRequests.find((r) => r.purchaseOrderStatus === 'InProgress')?.purchaseOrderId, 'the started order of a line', 30000);
      const { lines } = await api('GET', `/api/inventory/purchase-orders/${order}`, admin);
      await api('POST', `/api/kitchen/purchase-orders/${order}/receive`, admin, { lines: lines.map((l) => ({ purchaseOrderLineId: l.id, qty: l.quantity, rate: 30, updatePrice: false })), notes: 'KPROOF KRP' });
      await waitFor(async () => (await api('GET', `${line}/${lineId}`, admin)).line.status === 'Ready', 'the line has its materials', 30000);
    };

    // Transfers: one received whole, one short, one on its way, one not sent yet.
    if (transfers) await api('PUT', `/api/inventory/warehouses/${fed}/require-receiving`, admin, { requireReceiving: true });
    const transfer = async (lineId, sent) => {
      const { transferDocumentId: id } = await api('POST', '/api/kitchen/dev/line-transfer', admin, { lineId, sourceWarehouseId: w.main });
      if (sent) await api('POST', `/api/inventory/stock-transfers/${id}/dispatch`, admin, {});
      return id;
    };
    const whole = await approved(m.lentilSoup.id, 100, 0, fed);
    if (transfers) await api('POST', `/api/kitchen/transfers/${await transfer(whole, true)}/receive`, admin, { lines: null, shortfallReason: null });
    else await buy(whole, [[i.lentils, 8], [i.onion, 2], [i.oil, 1]]);
    await produce(whole, 60, 0); // the material of 40 servings stays on the line
    const short = await approved(m.riceChicken.id, 40, 1, fed);
    if (transfers) {
      const shortDoc = await transfer(short, true);
      const documentLineId = sql1(`select "Id" from inv."StockDocumentItems" where "DocumentId"='${shortDoc}' and "ItemId"='${i.chicken}'`);
      await api('POST', `/api/kitchen/transfers/${shortDoc}/receive`, admin, { lines: [{ documentLineId, receivedQty: 8 }], shortfallReason: 'KPROOF تلف في الطريق' });
      await transfer(await approved(m.lentilSoup.id, 30, 2, fed), true);
      await transfer(await approved(m.lentilSoup.id, 20, 3, fed), false);
    } else await buy(short, [[i.rice, 6], [i.chicken, 10], [i.oil, 0.8], [i.onion, 1.2]]);

    // Returns and write-offs, of a line and of no line (then they are the default kitchen warehouse's).
    // On a fresh database that is this run's own main warehouse, stocked already; on a used one it is an earlier run's.
    if (w.store !== w.main) await opening(admin, w.store, [[i.rice, 30, 33], [i.onion, 12, 16], [i.oil, 3, 71]]);
    const rowsOf = (lines) => lines.map(([itemId, qty]) => ({ itemId, qty }));
    const giveBack = (lineId, lines) => api('POST', '/api/kitchen/returns', admin, { lineId, targetWarehouseId: back, reason: 'KPROOF KRP', lines: rowsOf(lines) });
    await giveBack(whole, [[i.lentils, 1], [i.onion, 0.3]]);
    await giveBack(null, [[i.rice, 4], [i.onion, 2], [i.oil, 1]]);
    await giveBack(short, [[i.rice, 1]]);
    await giveBack(null, [[i.rice, 4]]);
    await api('POST', `${line}/${whole}/return-leftover`, admin, { items: rowsOf([[i.lentils, 1]]) });
    const writeOff = async (lineId, reason, then, lines) => {
      const { id } = await api('POST', '/api/kitchen/write-offs', admin, { lineId, reason, notes: 'KPROOF KRP', lines: rowsOf(lines) });
      if (then) await api('POST', `/api/kitchen/write-offs/${id}/${then}`, admin, {});
    };
    await writeOff(whole, 'Spoiled', 'confirm', [[i.oil, 0.1]]);
    await writeOff(null, 'Expired', 'confirm', [[i.onion, 2], [i.rice, 1]]);
    await writeOff(null, 'Damaged', null, [[i.rice, 2]]);
    await writeOff(null, 'Other', 'cancel', [[i.oil, 0.5]]);
    await writeOff(short, 'Damaged', 'confirm', [[i.rice, 0.5]]);

    const at = (table, column) => map(`select json_object_agg("Id", (extract(epoch from "${column}") * 1000000)::bigint) from kit."${table}"`);
    const rank = (table, column) => map(`select json_object_agg(k, n) from (select "${column}" k, dense_rank() over (order by "${column}") n from kit."${table}" where "${column}" is not null) x`);
    const sent = 'select "TransferDocumentId" from kit."MaterialRequests"';
    Object.assign(from, {
      wasteAt: at('MealWaste', 'CreatedAtUtc'), writeOffAt: at('MaterialWriteOffs', 'CreatedAtUtc'), returnAt: at('KitchenReturns', 'CreatedAtUtc'), extraAt: at('ProductionExtras', 'RequestedAtUtc'),
      line: rank('ProductionLines', 'Number'), batch: rank('MealBatches', 'Number'), returnDoc: rank('KitchenReturns', 'TransferDocumentNumber'),
      planned: map('select json_object_agg("Id", "PlannedDate") from kit."ProductionLines"'),
      transfer: transfers && map(`select json_object_agg("Id", n) from (select "Id", row_number() over (order by "SubmittedAtUtc" desc nulls last, "Number" collate "C") n from inv."StockDocuments" where "Id" in (${sent})) x`),
      transferLine: transfers && map(`select json_object_agg("DocumentId" || '/' || "ItemId", "LineNo") from inv."StockDocumentItems" where "DocumentId" in (${sent})`),
    });
  });

  const ahead = `from=${day}&to=${addDays(3)}`, now = `from=${day}&to=${day}`;
  /** Newest first; the lines of one document stay together. */
  const newest = (times, id) => (a, b) => times[a[id]] > times[b[id]] || a[id] === b[id];
  const planned = (a, b) => a.plannedDate < b.plannedDate || (a.plannedDate === b.plannedDate && a.number < b.number);
  /** Each report: its rows' unique key, today's order as pairs that must hold, every key of the web's registry (the money keys
   * apart, with their field), `gaps` - the keys that must have a row without a value here - and the sort the CSV proof uses, with
   * what names a row in the list and in the file. */
  const reports = () => [
    {
      name: 'production-cost', query: ahead, id: (r) => r.lineId, before: planned, gaps: ['est', 'per', 'estPer', 'variance'],
      keys: { meal: (r) => r.mealNameAr, status: (r) => word('line', r.status), date: (r) => r.plannedDate, servings: (r) => r.producedServings * 1e7 + r.plannedServings },
      money: {
        est: 'estCost', actual: 'actualCost', per: 'actualPerServing', estPer: 'estPerServing', waste: 'wasteCost', extras: 'extrasCost', overhead: 'overheadExtras', variance: 'variance',
      },
      csv: ['-servings', (r) => r.number, (l) => l[0]],
    },
    {
      name: 'materials', query: ahead, id: (r) => `${r.lineId}/${r.itemId}`, gaps: [], money: {},
      before: (a, b) => (a.lineId === b.lineId ? a.itemNameAr <= b.itemNameAr
        : planned({ plannedDate: from.planned[a.lineId], number: a.lineNumber }, { plannedDate: from.planned[b.lineId], number: b.lineNumber })),
      keys: {
        meal: (r) => r.mealNameAr, item: (r) => r.itemNameAr, planned: (r) => r.planned, received: (r) => r.received, shared: (r) => r.fromShared, returned: (r) => r.returned,
        net: (r) => r.netIssued, consumed: (r) => r.consumed, wasted: (r) => r.wasted, released: (r) => r.released, retained: (r) => r.retained,
      },
      csv: ['-item', (r) => `${r.lineNumber} ${r.itemNameAr}`, (l) => `${l[0]} ${l[2]}`],
    },
    {
      name: 'production-time', query: ahead, id: (r) => r.lineId, before: planned, gaps: ['ready', 'first', 'last', 'perHour', 'delay'], money: {},
      keys: {
        meal: (r) => r.mealNameAr, status: (r) => word('line', r.status), planned: (r) => r.plannedDate, ready: (r) => r.estReadyDate, first: (r) => r.firstRunAtUtc && instant(r.firstRunAtUtc),
        last: (r) => r.lastRunAtUtc && instant(r.lastRunAtUtc), runs: (r) => r.runCount, hours: (r) => r.hours, produced: (r) => r.producedServings, perHour: (r) => r.servingsPerHour,
        delay: (r) => r.delayDays,
      },
      csv: ['-hours', (r) => r.number, (l) => l[0]],
    },
    {
      name: 'cost-per-serving', query: ahead, id: (r) => r.mealId, before: (a, b) => a.mealNameAr <= b.mealNameAr, gaps: [],
      keys: { meal: (r) => r.mealNameAr, lines: (r) => r.lines, servings: (r) => r.servings },
      money: { min: 'min', avg: 'average', max: 'max', est: 'estimate', variance: 'variance' },
      csv: ['-avg', (r) => r.mealNameAr, (l) => l[0]],
    },
    {
      name: 'transfers', query: ahead, id: (r) => `${r.documentId}/${r.itemId}`, gaps: ['reason', 'at'],
      before: (a, b) => (a.documentId === b.documentId ? from.transferLine[`${a.documentId}/${a.itemId}`] < from.transferLine[`${b.documentId}/${b.itemId}`]
        : from.transfer[a.documentId] < from.transfer[b.documentId]),
      keys: {
        item: (r) => r.itemNameAr, status: (r) => word('transfer', r.status), line: (r) => r.lineNumber, sent: (r) => r.sent, received: (r) => r.received, loss: (r) => r.transitLoss,
        reason: (r) => r.shortfallReason, at: (r) => r.receivedAtUtc && instant(r.receivedAtUtc),
      },
      money: { lossValue: 'transitLossValue' },
      csv: ['-item', (r) => `${r.number} ${r.itemNameAr}`, (l) => `${l[0]} ${l[3]}`],
    },
    {
      name: 'meal-waste', query: now, id: (r) => r.wasteId, before: newest(from.wasteAt, 'wasteId'), gaps: [],
      keys: {
        meal: (r) => r.mealNameAr, date: (r) => from.wasteAt[r.wasteId], batch: (r) => from.batch[r.batchNumber], line: (r) => from.line[r.lineNumber], qty: (r) => r.quantity,
        reason: (r) => word('waste', r.reason),
      },
      money: { value: 'value' },
      csv: ['-value', (r) => r.number, (l) => l[0]],
    },
    {
      name: 'write-offs', query: now, id: (r) => `${r.writeOffId}/${r.itemId}`, before: newest(from.writeOffAt, 'writeOffId'), gaps: ['line', 'value'],
      keys: {
        item: (r) => r.itemNameAr, date: (r) => from.writeOffAt[r.writeOffId], line: (r) => from.line[r.lineNumber], reason: (r) => word('writeOff', r.reason),
        status: (r) => word('document', r.status), qty: (r) => r.qty,
      },
      money: { value: 'value' },
      csv: ['-item', (r) => `${r.number} ${r.itemNameAr}`, (l) => `${l[0]} ${l[5]}`],
    },
    {
      // A return is confirmed as it is made, so its status is one word in every row: that sort must leave today's order.
      name: 'returns', query: now, id: (r) => `${r.returnId}/${r.itemId}`, before: newest(from.returnAt, 'returnId'), gaps: ['line'], constant: ['status'],
      keys: {
        item: (r) => r.itemNameAr, date: (r) => from.returnAt[r.returnId], line: (r) => from.line[r.lineNumber], status: (r) => word('document', r.status), qty: (r) => r.qty,
        doc: (r) => from.returnDoc[r.documentNumber],
      },
      money: { value: 'value' },
      csv: ['item', (r) => `${r.number} ${r.itemNameAr}`, (l) => `${l[0]} ${l[4]}`],
    },
    {
      name: 'store-stock', query: '', id: (r) => `${r.storeNameAr}/${r.itemId}`, before: (a, b) => a.itemNameAr <= b.itemNameAr, gaps: [],
      keys: { item: (r) => r.itemNameAr, store: (r) => r.storeNameAr, qty: (r) => r.qty, attributed: (r) => r.attributed, shared: (r) => r.shared },
      money: { rate: 'rate', value: 'value' },
      csv: ['-value', (r) => `${r.storeNameAr} ${r.itemNameAr}`, (l) => `${l[0]} ${l[1]}`],
    },
    {
      name: 'extras', query: now, id: (r) => r.extraId, before: newest(from.extraAt, 'extraId'), gaps: ['value'],
      keys: {
        item: (r) => r.itemNameAr, date: (r) => from.extraAt[r.extraId], line: (r) => from.line[r.lineNumber], meal: (r) => r.mealNameAr, kind: (r) => word('kind', r.kind),
        qty: (r) => r.quantity, reason: (r) => word('extra', r.reason), charge: (r) => word('charge', r.charge), status: (r) => word('extraStatus', r.status),
      },
      money: { value: 'estimatedValue' },
      csv: ['-item', (r) => r.number, (l) => l[0]],
    },
  ].filter((r) => transfers || r.name !== 'transfers').map((r) => ({
    ...r, path: `/api/kitchen/reports/${r.name}${r.query ? `?${r.query}` : ''}`, seen: Object.keys(r.keys)[0],
    keys: { ...r.keys, ...Object.fromEntries(Object.entries(r.money).map(([key, field]) => [key, (row) => row[field]])) },
  }));

  await s.proof('KRP.12', 'no sort: today\'s order; every key both ways over several pages: no row lost or repeated, the order right, a missing value last', async () => {
    for (const r of reports()) {
      const all = await readAll(r.path, null, 200);
      ok(all.length >= 4, `${r.name}: ${all.length} rows are too few to prove an order`);
      eq(new Set(all.map(r.id)).size, all.length, `${r.name}: the rows' key is unique`);
      all.slice(1).forEach((b, n) => ok(r.before(all[n], b), `${r.name}: today's order breaks between ${r.id(all[n])} and ${r.id(b)}`));
      const size = pageOf(all);
      same((await readAll(r.path, null, size)).map(r.id), all.map(r.id), `${r.name} without a sort, paged by ${size}`);
      for (const [key, valueOf] of Object.entries(r.keys)) {
        const values = all.map(valueOf);
        if (!r.constant?.includes(key)) ok(new Set(values).size > 1, `${r.name} ${key}: one value in every row proves nothing`);
        if (r.gaps.includes(key)) ok(values.some(missing) && !values.every(missing), `${r.name} ${key}: needs rows with and without a value`);
        await Promise.all(both(key).map(async (sort) =>
          same((await readAll(r.path, sort, size)).map(r.id), sorted(all, valueOf, sort !== key).map(r.id), `${r.name} sort=${sort}`)));
      }
      // These two are ordered in SQL, by the place of the meal's name: «فول 9» before «فول 10».
      if (['meal-waste', 'extras'].includes(r.name)) {
        const beans = [9, 10].map((n) => `KPROOF فول ${n} ${t}`);
        for (const [sort, expected] of [['meal', beans], ['-meal', [...beans].reverse()]]) {
          same((await readAll(r.path, sort, size)).map((x) => x.mealNameAr).filter((x) => beans.includes(x)), expected, `${r.name} sort=${sort}: 9 and 10`);
        }
      }
      log(`  ${r.name}: ${all.length} rows, pages of ${size}, ${Object.keys(r.keys).length} keys both ways`);
    }
  });

  await s.proof('KRP.13', 'an unknown or empty key is 400 and the Arabic message lists the keys', async () => {
    for (const r of reports()) {
      for (const sort of ['bogus', '', '-', `--${r.seen}`]) {
        const res = await get(admin, url(r.path, `sort=${sort}`));
        eq(res.status, 400, `${r.name} sort=«${sort}»`);
        const text = JSON.stringify(res.body);
        ok(text.includes('الترتيب المتاح') && Object.keys(r.keys).every((k) => text.includes(k)), `${r.name}: the message lists the keys: ${text}`);
      }
    }
  });

  await s.proof('KRP.14', 'without Kitchen.Costing.View every money key of the ten gives the default order both ways and its column is null; the other keys still sort', async () => {
    const cook = await userToken(admin, await roleOnlyUser(admin, 'Cook', 'krpcook'));
    let keys = 0;
    for (const r of reports()) {
      const all = await readAll(r.path, null, 200, cook);
      const size = pageOf(all), plain = all.map(r.id);
      const orders = (key, token) => Promise.all(both(key).map(async (sort) => (await readAll(r.path, sort, size, token)).map(r.id)));
      for (const [key, field] of Object.entries(r.money)) {
        ok(all.every((row) => row[field] === null), `${r.name} ${field}: null for the Cook, never 0`);
        const [mine, theirs] = await Promise.all([orders(key, cook), orders(key, admin)]);
        mine.forEach((ids, n) => same(ids, plain, `${r.name} sort=${both(key)[n]} for the Cook`));
        ok(theirs.some((ids) => ids.join() !== plain.join()), `${r.name} ${key}: the admin's order must differ from the default, or this proves nothing`);
        keys++;
      }
      same((await readAll(r.path, `-${r.seen}`, size, cook)).map(r.id), sorted(all, r.keys[r.seen], true).map(r.id), `${r.name} sort=-${r.seen} for the Cook`);
    }
    eq(keys, transfers ? 20 : 19, 'the money keys of the reports');
  });

  await s.proof('KRP.15', 'the CSV follows the sort, and without one keeps today\'s order: the same rows in the same order as the list', async () => {
    for (const r of reports()) {
      const [key, ofRow, ofLine] = r.csv;
      for (const sort of [null, key]) same((await csv(r.path, sort)).map(ofLine), (await readAll(r.path, sort, 200)).map(ofRow), `${r.name} csv sort=${sort}`);
    }
  });
}
