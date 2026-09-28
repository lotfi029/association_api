// MC-A2 regression: donation quotes (three modes, frozen snapshot, send/print/decline/expiry), walk-in donors, convert →
// produce → R1 4c, an inactive (quote-only) meal, and the dashboard's servings-weighted cost (KITCHEN-COSTING-PLAN §7).
import { api, dayOffset, eq, ok, sql1, suite, today } from './lib.mjs';

export default async function mc2(f) {
  const s = suite('mc2');
  const { km, admin } = f.tokens;
  const { kitchen, store } = f.ids;
  const A = await f.product('أرز عرض'); const B = await f.product('دجاج عرض');
  for (const [p, price] of [[A, 30], [B, 40]]) await api('POST', '/api/kitchen/ingredient-prices', km, { productId: p, unitPrice: price, effectiveFrom: today(), notes: 'KPROOF' }, [201]);
  const M = await f.meal('عرض', [[A, 1], [B, 1]]); // per meal 3 + 4 = 7
  const quote = async (body) => (await api('POST', '/api/kitchen/donation-quotes', km, {
    mealId: M, servings: 500, mode: 'Money', validUntil: dayOffset(14), kitchenId: kitchen, seasonId: null, donorSupplierId: null,
    donorNameAr: null, donorPhone: null, notes: 'KPROOF', donorProvidesProductIds: null, ...body,
  }, [201])).id;
  const detail = (id) => api('GET', `/api/kitchen/donation-quotes/${id}`, km);
  let qMix;

  await s.proof(3, 'quotes for 500 meals: money 3500, ingredients all in kind, mixed (donor brings the rice); frozen after send', async () => {
    const qm = await quote({});
    const qi = await quote({ mode: 'Ingredients' });
    qMix = await quote({ mode: 'Mixed', donorProvidesProductIds: [A] });
    const [dm, di, dx] = [await detail(qm), await detail(qi), await detail(qMix)];
    eq(dm.summary.total, 3500, 'money total'); eq(dm.summary.moneyTotal, 3500, 'money part');
    eq(di.inKindTotal, 3500, 'ingredients in kind'); eq(di.summary.moneyTotal, 0, 'nothing in money');
    eq(dx.inKindTotal, 1500, 'mixed in kind (rice)'); eq(dx.summary.moneyTotal, 2000, 'mixed money (chicken)');
    await api('POST', `/api/kitchen/donation-quotes/${qMix}/send`, km, undefined, [204]);
    await api('POST', '/api/kitchen/ingredient-prices', km, { productId: B, unitPrice: 50, effectiveFrom: dayOffset(1), notes: 'KPROOF' }, [201]);
    eq((await detail(qMix)).summary.total, 3500, 'the Sent quote is frozen');
    await api('PUT', `/api/kitchen/donation-quotes/${qMix}`, km, { mealId: M, servings: 10, mode: 'Money', validUntil: dayOffset(14), kitchenId: kitchen, seasonId: null, donorSupplierId: null, donorNameAr: null, donorPhone: null, notes: null, donorProvidesProductIds: null }, [409]);
    await api('GET', `/api/kitchen/donation-quotes/${qMix}/print`, km, undefined, [200]);
    await api('POST', `/api/kitchen/donation-quotes/${qm}/decline`, km, undefined, [204]);
    const expired = await quote({ validUntil: dayOffset(-1) });
    await api('POST', `/api/kitchen/donation-quotes/${expired}/send`, km, undefined, [409]);
  });

  let conv;
  await s.proof(4, 'accept a walk-in donor (created in Suppliers, season stamped) → convert → a production order sponsored by the donor', async () => {
    const phone = `0109${Date.now().toString().slice(-7)}`;
    const q = await quote({ donorNameAr: `KPROOF-متبرع عرض ${f.tag}`, donorPhone: phone });
    const acc = await api('POST', `/api/kitchen/donation-quotes/${q}/accept`, km, { agreedAmount: 3000 });
    ok(acc.donorSupplierId, 'donor created');
    eq(sql1(`select "SeasonId"='${f.ids.season}' from kit."DonationQuotes" where "Id"='${q}'`), 't', 'season stamped at accept');
    await f.storeReceipt([[A, 60, 30], [B, 60, 40]]);
    conv = await api('POST', `/api/kitchen/donation-quotes/${q}/convert`, km, { kitchenId: kitchen, productionDate: today(), storeWarehouseId: store });
    eq(sql1(`select "SponsorSupplierId"='${acc.donorSupplierId}' from kit."ProductionOrders" where "Id"='${conv.productionOrderId}'`), 't', 'sponsor = the donor');
  });

  await s.proof(5, 'run to produce; R1 4b per meal and 4c quote vs actual', async () => {
    if (conv.materialRequestId) await f.issueAndReceive(conv.materialRequestId);
    await f.waitStatus(conv.productionOrderId, 5);
    await f.produce(conv.productionOrderId);
    const r1 = await api('GET', `/api/kitchen/reports/production/${conv.productionOrderId}`, km);
    ok(r1.quote && r1.quote.quotedTotal === 3500 && r1.quote.actualTotal !== null, '4c present');
    ok(r1.perMeal && r1.perMeal.mealTotalFull !== null, '4b present');
  });

  await s.proof('MealInactive', 'an inactive (quote-only) meal can be quoted and accepted but not converted', async () => {
    const qmMeal = await f.meal('عرض فقط', [[A, 1]]);
    await api('PUT', `/api/meals/${qmMeal}/active`, km, { isActive: false }, [204]);
    const q = (await api('POST', '/api/kitchen/donation-quotes', km, { mealId: qmMeal, servings: 10, mode: 'Money', validUntil: dayOffset(7), kitchenId: kitchen, seasonId: null, donorSupplierId: f.ids.donor, donorNameAr: null, donorPhone: null, notes: null, donorProvidesProductIds: null }, [201])).id;
    await api('POST', `/api/kitchen/donation-quotes/${q}/accept`, km, { agreedAmount: null });
    const r = await api('POST', `/api/kitchen/donation-quotes/${q}/convert`, km, { kitchenId: kitchen, productionDate: today(), storeWarehouseId: store }, [409]);
    eq(r.title, 'Quote.MealInactive', 'error code');
  });

  await s.proof(6, 'dashboard: the actual per serving is servings-weighted (Σ cost ÷ Σ servings, hand-checked in SQL)', async () => {
    const X = await f.product('دالّة');
    await f.storeReceipt([[X, 50, 3]]);
    await f.toKitchen([[X, 30]]);
    const MX = await f.meal('لوحة', [[X, 1]]);
    for (const servings of [100, 50]) await f.produce(await f.manualOrder(MX, servings));
    const dash = await api('GET', `/api/kitchen/costing/dashboard?kitchenId=${kitchen}`, km);
    const row = dash.meals.find((m) => m.mealId === MX);
    const hand = Number(sql1(`select round(sum(coalesce(o."EstimatedFullCost", o."TotalCost") + coalesce((select sum(e."Amount") from kit."ProductionOrderExtras" e where e."OrderId"=o."Id"),0)) / sum(b."ProducedQty"), 4)
      from kit."ProductionOrders" o join kit."MealBatches" b on b."ProductionOrderId"=o."Id" where o."MealId"='${MX}' and o."Status"=2`));
    eq(row.actualPerServing, hand, 'servings-weighted actual');
    if (!admin) ok(false, 'no admin');
  });

  return s.results;
}
