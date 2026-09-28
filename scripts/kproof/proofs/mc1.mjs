// MC-A1 regression: ingredient price list, meal cost extras, the per-meal standard cost (hand-checked), dated prices, order
// extras prefilled, R1 section 4b, and the Cook's 403 on costing (KITCHEN-COSTING-PLAN §7 proofs 1, 2, 4b).
import { api, dayOffset, eq, ok, suite, today } from './lib.mjs';

export default async function mc1(f) {
  const s = suite('mc1');
  const { km, cook } = f.tokens;
  const A = await f.product('أرز MC'); const B = await f.product('لحم MC'); const C = await f.product('زيت MC'); const D = await f.product('ملح MC');
  const M = await f.meal('تكلفة', [[A, 0.8], [B, 0.67], [C, 0.25], [D, 0.1]]);
  const in5 = dayOffset(5);

  await s.proof(1, 'prices for 3 of 4 ingredients + extras → per meal 8.58 (hand: 2.40 + 2.68 + 1.50 + 1.50 + 5 ÷ 10), 1 unpriced', async () => {
    for (const [p, price] of [[A, 30], [B, 40], [C, 60]]) {
      await api('POST', '/api/kitchen/ingredient-prices', km, { productId: p, unitPrice: price, effectiveFrom: today(), notes: 'KPROOF' }, [201]);
    }
    await api('POST', '/api/kitchen/ingredient-prices', km, { productId: D, unitPrice: -1, effectiveFrom: today(), notes: null }, [400]);
    await api('POST', `/api/kitchen/meals/${M}/cost-extras`, km, { nameAr: 'تغليف', basis: 'PerMeal', amount: 1.5 }, [201]);
    await api('POST', `/api/kitchen/meals/${M}/cost-extras`, km, { nameAr: 'غاز', basis: 'PerBatch', amount: 5 }, [201]);
    const std = await api('GET', `/api/kitchen/meals/${M}/standard-cost?servings=1`, km);
    eq(std.perMeal.total, 8.58, 'per meal');
    eq(std.perMeal.unpricedCount, 1, 'unpriced');
    const std500 = await api('GET', `/api/kitchen/meals/${M}/standard-cost?servings=500`, km);
    eq(std500.forServings.total, 8.58 * 500, '500 meals = 500 × per meal');
  });

  await s.proof(2, 'a price from a later date leaves today\'s standard alone and applies from its date (9.06)', async () => {
    await api('POST', '/api/kitchen/ingredient-prices', km, { productId: A, unitPrice: 36, effectiveFrom: in5, notes: 'KPROOF' }, [201]);
    eq((await api('GET', `/api/kitchen/meals/${M}/standard-cost?servings=1&date=${today()}`, km)).perMeal.total, 8.58, 'today');
    eq((await api('GET', `/api/kitchen/meals/${M}/standard-cost?servings=1&date=${in5}`, km)).perMeal.total, 9.06, `on ${in5}`);
  });

  await s.proof('4b', 'order extras are prefilled; produce; R1 4b: per meal first, standard 8.58 at the production date', async () => {
    await f.storeReceipt([[A, 10, 28], [B, 10, 41], [C, 10, 60], [D, 10, 2]]);
    await f.toKitchen([[A, 2], [B, 2], [C, 1], [D, 1]]);
    const o = await f.manualOrder(M, 20);
    const extras = await api('GET', `/api/production-orders/${o}/extras`, km);
    ok(extras.length === 2, `prefilled extras: ${extras.length}`);
    await f.produce(o);
    const r1 = await api('GET', `/api/kitchen/reports/production/${o}`, km);
    ok(r1.perMeal && r1.perMeal.mealTotalActual !== null, '4b present');
    eq(r1.perMeal.standardPerMeal, 8.58, 'standard at the production date');
    eq(r1.perMeal.batch.batches, 2, 'two batches');
  });

  await s.proof('Cook', 'the Cook gets 403 on the costing routes', async () => {
    await api('GET', '/api/kitchen/costing/meals', cook, undefined, [403]);
    await api('GET', '/api/kitchen/ingredient-prices', cook, undefined, [403]);
    await api('GET', `/api/kitchen/meals/${M}/standard-cost`, cook, undefined, [403]);
  });

  return s.results;
}
