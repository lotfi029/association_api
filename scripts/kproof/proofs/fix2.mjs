// FIX-2 regression (docs/KITCHEN-API-FIX-PLAN.md §4): PO variance on the valued quantity (B1), PO shares (B2), frozen
// per-product estimates (B3), the standard at the production date (B6), price uniqueness (B7), donor matching (B9/B10/B11),
// cost visibility (D2) and CSV formula escaping (B5).
import { api, dayOffset, eq, ok, sql, sql1, suite, today, waitFor } from './lib.mjs';
import { API_URL } from '../../lib/ams-client.mjs';

export default async function fix2(f) {
  const s = suite('fix2');
  const { admin, km, cook } = f.tokens;
  const { kitchen, main, season } = f.ids;
  const r1 = (orderId, token = km) => api('GET', `/api/kitchen/reports/production/${orderId}`, token);
  let produced;

  await s.proof(1, 'B1: PO 10 @ est 12, receive 5 @ 13 → budgeted 120, actual 65, variance +5', async () => {
    const C = await f.product('تباين');
    await f.receipt(main, [[C, 1, 12]]); // E4: last receipt 12
    const rel = await f.release(await f.plan([[await f.meal('تباين', [[C, 1]]), 100]]));
    await f.readyPo(rel.purchaseOrderId);
    await f.storeReceipt([[C, 5, 13]], { purchaseOrderId: rel.purchaseOrderId });
    const m = (await r1(rel.orderIds[0])).money.lines[0];
    eq(m.budgeted, 120, 'budgeted'); eq(m.actualValue, 65, 'actual'); eq(m.variance, 5, 'variance');
  });

  await s.proof(2, 'B2: 3 orders on one PO → rows 40 + 80 + 120 = 240 = the plan total = the PO', async () => {
    const C = await f.product('حصص');
    await f.receipt(main, [[C, 1, 4]]);
    const p = await f.plan([[await f.meal('حصة أ', [[C, 1]]), 100], [await f.meal('حصة ب', [[C, 2]]), 100], [await f.meal('حصة ج', [[C, 3]]), 100]]);
    const rel = await f.release(p);
    await waitFor(() => sql1(`select 1 from inv."PurchaseOrders" where "Id"='${rel.purchaseOrderId}'`), 'PO');
    const rep = await api('GET', `/api/kitchen/reports/production-plan/${p}`, km);
    eq(rep.orders.map((o) => o.moneyEstimated).join('+'), '40+80+120', 'per-order shares');
    eq(rep.moneyEstimated, 240, 'plan total = 60 × 4');
  });

  await s.proof(3, 'B3: the E4 estimate moves after produce → R1 lines and totals unchanged', async () => {
    const D = await f.product('مجمّد');
    await f.receipt(main, [[D, 1, 7]]);
    await f.storeReceipt([[D, 20, null]], { supplierId: f.ids.donor });
    await f.toKitchen([[D, 10]]);
    const o = await f.manualOrder(await f.meal('مجمّد', [[D, 1]]), 100);
    await f.produce(o);
    produced = o;
    const before = await r1(o);
    await f.receipt(main, [[D, 1, 20]]); // E4 now 20
    const after = await r1(o);
    eq(after.cost.lines[0].estimatedUnitCost, 7, 'frozen unit'); eq(after.cost.estimatedFullCost, before.cost.estimatedFullCost, 'full cost');
    eq(after.perMeal.mealTotalFull, before.perMeal.mealTotalFull, '4b');
  });

  await s.proof(4, 'B6: a price that took effect after the latest snapshot → 4b standard 3.00 (not 2.00)', async () => {
    const P = await f.product('معيار');
    const M = await f.meal('معيار', [[P, 2]]);
    await api('POST', '/api/kitchen/ingredient-prices', km, { productId: P, unitPrice: 10, effectiveFrom: dayOffset(-1), notes: 'KPROOF' }, [201]);
    const p15 = (await api('POST', '/api/kitchen/ingredient-prices', km, { productId: P, unitPrice: 15, effectiveFrom: dayOffset(1), notes: 'KPROOF' }, [201])).id;
    sql(`update kit."MealStandardCosts" set "AsOfDate"='${dayOffset(-1)}' where "MealId"='${M}'`); // time shift (KPROOF rows)
    sql(`update kit."IngredientPrices" set "EffectiveFrom"='${today()}' where "Id"='${p15}'`);
    await f.storeReceipt([[P, 20, 10]]);
    await f.toKitchen([[P, 20]]);
    const o = await f.manualOrder(M, 100);
    await f.produce(o);
    eq((await r1(o)).perMeal.standardPerMeal, 3, 'standard at the production date');
  });

  await s.proof(5, 'B7: duplicate price → 409; PUT a new UnitPrice → 400; notes-only PUT → 204', async () => {
    const P = await f.product('فريد');
    const id = (await api('POST', '/api/kitchen/ingredient-prices', km, { productId: P, unitPrice: 8, effectiveFrom: today(), notes: null }, [201])).id;
    await api('POST', '/api/kitchen/ingredient-prices', km, { productId: P, unitPrice: 9, effectiveFrom: today(), notes: null }, [409]);
    await api('PUT', `/api/kitchen/ingredient-prices/${id}`, km, { unitPrice: 9, effectiveFrom: today(), notes: null, isActive: true }, [400]);
    await api('PUT', `/api/kitchen/ingredient-prices/${id}`, km, { notes: 'KPROOF', isActive: true }, [204]);
  });

  let converted;
  await s.proof(6, 'B9/B10/B11: +20 and 0 phones → one donor; phone-less walk-in → 400; inactive match → 409; no kitchen → 400', async () => {
    const X = await f.product('عرض');
    await f.receipt(main, [[X, 1, 5]]);
    const M = await f.meal('عرض', [[X, 1]]);
    const quote = async (body) => (await api('POST', '/api/kitchen/donation-quotes', km, {
      mealId: M, servings: 10, mode: 'Money', validUntil: dayOffset(7), kitchenId: kitchen, seasonId: null, donorSupplierId: null,
      donorNameAr: null, donorPhone: null, notes: 'KPROOF', donorProvidesProductIds: null, ...body,
    }, [201])).id;
    const digits = `10${Date.now().toString().slice(-8)}`;
    const q1 = await quote({ donorNameAr: `KPROOF-متبرع هاتف ${f.tag}`, donorPhone: `+20${digits}` });
    const a1 = await api('POST', `/api/kitchen/donation-quotes/${q1}/accept`, km, { agreedAmount: 100 });
    const q2 = await quote({ donorNameAr: `KPROOF-متبرع آخر ${f.tag}`, donorPhone: `0${digits}` });
    const a2 = await api('POST', `/api/kitchen/donation-quotes/${q2}/accept`, km, { agreedAmount: 50 });
    eq(a2.donorSupplierId, a1.donorSupplierId, 'the same supplier');
    eq(sql1(`select "SeasonId"='${season}' from kit."DonationQuotes" where "Id"='${q1}'`), 't', 'season stamped');
    await api('POST', `/api/kitchen/donation-quotes/${await quote({ donorNameAr: `KPROOF-بلا هاتف ${f.tag}` })}/accept`, km, { agreedAmount: null }, [400]);
    const idigits = `11${Date.now().toString().slice(-8)}`;
    const off = (await api('POST', '/api/suppliers', admin, { nameAr: `KPROOF-متبرع موقوف ${f.tag}`, nameEn: null, supplierType: 'DonorIndividual', phone: `0${idigits}`, email: null, address: null, contactPerson: null, taxNumber: null, notes: null })).id;
    await api('PUT', `/api/suppliers/${off}/active`, admin, { isActive: false }, [204]);
    await api('POST', `/api/kitchen/donation-quotes/${await quote({ donorNameAr: `KPROOF-م ${f.tag}`, donorPhone: `0020${idigits}` })}/accept`, km, { agreedAmount: null }, [409]);
    await api('POST', `/api/kitchen/donation-quotes/${await quote({ kitchenId: null, donorSupplierId: a1.donorSupplierId })}/accept`, km, { agreedAmount: null }, [400]);
    await f.storeReceipt([[X, 5, 5]]);
    converted = (await api('POST', `/api/kitchen/donation-quotes/${q1}/convert`, km, { kitchenId: kitchen, productionDate: today(), storeWarehouseId: f.ids.store })).productionOrderId;
  });

  await s.proof(7, 'D2: the Cook gets no money, 4b, 4c or quotes in R1, R2 or the order detail; the KitchenManager does', async () => {
    const [c, k] = [await r1(produced, cook), await r1(produced, km)];
    ok(c.cost.estimatedFullCost === null && c.perMeal === null && c.cost.lines[0].estimatedValue === null, 'Cook: R1 redacted');
    ok(k.cost.estimatedFullCost !== null && k.perMeal !== null, 'KitchenManager: R1 full');
    ok((await r1(converted, cook)).quote === null && (await r1(converted, km)).quote !== null, '4c: Cook null, KitchenManager present');
    const [c2, k2] = [await api('GET', `/api/kitchen/reports/season/${season}`, cook), await api('GET', `/api/kitchen/reports/season/${season}`, km)];
    ok(c2.summary.actualCost === null && c2.sponsors.every((b) => b.quotes === null || b.quotes === undefined), 'Cook: R2 redacted');
    ok(k2.summary.actualCost !== null && k2.sponsors.some((b) => (b.quotes ?? []).length > 0), 'KitchenManager: R2 full');
    ok((await api('GET', `/api/production-orders/${produced}`, cook)).totalCost === null, 'Cook: order detail redacted');
    ok((await api('GET', `/api/production-orders/${produced}`, km)).totalCost !== null, 'KitchenManager: order detail full');
  });

  await s.proof(8, 'B5: a CSV cell with a donor named =1+1 starts with an apostrophe', async () => {
    const evil = (await api('POST', '/api/suppliers', admin, { nameAr: '=1+1', nameEn: null, supplierType: 'DonorIndividual', phone: null, email: null, address: null, contactPerson: null, taxNumber: null, notes: `KPROOF ${f.tag}` })).id;
    const o = await f.manualOrder(await f.meal('CSV', [[await f.product('CSV'), 1]]), 10);
    await api('PUT', `/api/production-orders/${o}/sponsor`, km, { sponsorSupplierId: evil }, [204]);
    const res = await fetch(`${API_URL}/api/kitchen/reports/production/${o}/csv?section=quantities`, { headers: { Authorization: `Bearer ${km}` } });
    const cell = (await res.text()).replace(/^﻿/, '').split(/\r?\n/)[1].split(',').pop();
    eq(cell, "'=1+1", 'the sponsor cell');
  });

  return s.results;
}
