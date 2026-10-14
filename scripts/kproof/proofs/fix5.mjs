// FIX-5 regression (docs/KITCHEN-MEAL-COST-PLAN.md §6, with the plan-review revisions V2-V5, V8, V12): the cost of one meal
// in a batch (/meal-cost), the batch money override (/batch-money), its refusals, R1/R2 agreement, and the removed costing
// routes. Every figure asserted here is hand-computed in the comments (and in PROGRESS).
import { api, dayOffset, eq, log, ok, ORDER, sql, sql1, suite, today, userToken } from './lib.mjs';

export default async function fix5(f) {
  const s = suite('fix5');
  const { admin, km, cook } = f.tokens;
  const { kitchen, main, donor, season } = f.ids;
  const mealCost = (orderId, token = km, expected = [200]) => api('GET', `/api/production-orders/${orderId}/meal-cost`, token, undefined, expected);
  const setMoney = (orderId, amount, note, token = km, expected = [200]) =>
    api('PUT', `/api/production-orders/${orderId}/batch-money`, token, { amount, note }, expected);
  const line = (mc, productId) => mc.lines.find((l) => l.productId === productId) ?? {};
  const orderOfPlan = (planId) => sql1(`select o."Id" from kit."ProductionOrders" o join kit."ProductionPlanLines" l on l."Id"=o."PlanLineId" where l."PlanId"='${planId}'`);
  let RICE; let OIL; let SALT; let MEAL; let P1; let P2; let P1PLAN;

  await s.proof(1, 'Open order, hand-checked: rice 18 @ 32 (lots 30/34, an expired lot left out) «فعلي», oil 6 @ 20 «تقديري», salt «بلا سعر» → 696 / 120 = 5.80', async () => {
    [RICE, OIL, SALT] = [await f.product('أرز FIX5'), await f.product('زيت FIX5'), await f.product('ملح FIX5')];
    await f.receipt(main, [[OIL, 1, 20]]); // E4: oil's last confirmed receipt = 20
    await f.storeReceipt([[RICE, 10, 30]]);
    await f.storeReceipt([[RICE, 10, 34]]);
    await f.storeReceipt([[OIL, 10, null]], { supplierId: donor }); // donated, unvalued
    await f.storeReceipt([[SALT, 5, null]], { supplierId: donor }); // donated, unvalued, no estimate anywhere
    await f.toKitchen([[RICE, 20], [OIL, 10], [SALT, 5]]);
    await f.storeReceipt([[RICE, 5, 100]]);
    await f.toKitchen([[RICE, 5]]);
    sql(`update kit."KitchenStock" set "ExpiryDate"='${dayOffset(-1)}' where "KitchenId"='${kitchen}' and "ProductId"='${RICE}' and "UnitValue"=100`); // V5: expired KPROOF lot
    MEAL = await f.meal('تكلفة FIX5', [[RICE, 1.5], [OIL, 0.5], [SALT, 0.1]], { yieldServings: 10 });
    P1PLAN = await f.plan([[MEAL, 120]]);
    await f.release(P1PLAN);
    P1 = orderOfPlan(P1PLAN);
    await f.waitStatus(P1, ORDER.Ready);
    const mc = await mealCost(P1);
    log(`fix5 1: ${JSON.stringify({ basis: mc.basis, servings: mc.servings, lines: mc.lines.map((l) => [l.batchQuantity, l.quantityPerMeal, l.unitValue, l.valueSource, l.batchMoney, l.moneyPerMeal]), computed: mc.computedBatchMoney, perMeal: mc.moneyPerMeal, unpriced: mc.unpricedLines })}`);
    eq(mc.basis, 'Planned', 'basis'); eq(mc.servings, 120, 'servings (planned)'); eq(mc.status, 'Ready', 'status');
    const r = line(mc, RICE); const o = line(mc, OIL); const sa = line(mc, SALT);
    eq(r.batchQuantity, 18, 'rice qty'); eq(r.quantityPerMeal, 0.15, 'rice per meal'); eq(r.unitValue, 32, 'rice (10×30 + 10×34) ÷ 20, the 100 lot expired');
    eq(r.valueSource, 'Actual', 'rice «فعلي»'); eq(r.batchMoney, 576, 'rice 18 × 32'); eq(r.moneyPerMeal, 4.8, 'rice 576 ÷ 120');
    eq(o.batchQuantity, 6, 'oil qty'); eq(o.unitValue, 20, 'oil E4'); eq(o.valueSource, 'Estimate', 'oil «تقديري»'); eq(o.batchMoney, 120, 'oil 6 × 20'); eq(o.moneyPerMeal, 1, 'oil 120 ÷ 120');
    eq(sa.batchQuantity, 1.2, 'salt qty'); eq(sa.unitValue, null, 'salt no value'); eq(sa.valueSource, 'None', 'salt «بلا سعر»'); eq(sa.batchMoney, 0, 'salt 0');
    eq(mc.computedBatchMoney, 696, '576 + 120 + 0'); eq(mc.batchMoney, 696, 'used = computed'); eq(mc.moneyPerMeal, 5.8, '696 ÷ 120');
    eq(mc.computedMoneyPerMeal, 5.8, 'computed per meal'); eq(mc.unpricedLines, 1, 'one unpriced line'); ok(mc.override === null, 'no override');
  });

  await s.proof('1b', 'V12: a plan dated D+5, past the 34 lot\'s expiry (D+2) → rice @ 30 only → 660 / 120 = 5.50; the today order keeps 32', async () => {
    sql(`update kit."KitchenStock" set "ExpiryDate"='${dayOffset(2)}' where "KitchenId"='${kitchen}' and "ProductId"='${RICE}' and "UnitValue"=34`); // KPROOF lot
    const p = await f.plan([[MEAL, 120]], { planDate: dayOffset(5) });
    await f.release(p);
    const o = orderOfPlan(p);
    const mc = await mealCost(o);
    log(`fix5 1b: rice ${JSON.stringify(line(mc, RICE))} computed ${mc.computedBatchMoney} perMeal ${mc.moneyPerMeal} status ${mc.status}`);
    ok([ORDER.AwaitingMaterials, ORDER.AwaitingPurchase].includes(f.status(o)), 'open, not Ready (the D+5 kitchen can\'t cover it)');
    eq(line(mc, RICE).unitValue, 30, 'rice on D+5 = the 30 lot only'); eq(line(mc, RICE).batchMoney, 540, '18 × 30');
    eq(mc.computedBatchMoney, 660, '540 + 120'); eq(mc.moneyPerMeal, 5.5, '660 ÷ 120');
    eq(line(await mealCost(P1), RICE).unitValue, 32, 'the plan-today order still sees both lots');
  });

  await s.proof(3, 'Override: PUT 1200 + note → used 1200, 10.00 per meal, computed 696 still shown; PUT null → back; audit has both', async () => {
    await setMoney(P1, 1200, '', km, [400]); // the note is required with an amount
    const set = await setMoney(P1, 1200, 'KPROOF FIX-5 تعديل تكلفة الدفعة');
    eq(set.batchMoney, 1200, 'used'); eq(set.moneyPerMeal, 10, '1200 ÷ 120'); eq(set.computedBatchMoney, 696, 'computed kept'); eq(set.computedMoneyPerMeal, 5.8, 'computed per meal');
    eq(set.override.amount, 1200, 'override amount'); ok(set.override.byNameAr && set.override.atUtc, 'who and when'); eq(set.overrideSetBeforeProduce, false, 'not produced');
    const cleared = await setMoney(P1, null, null);
    ok(cleared.override === null, 'override cleared'); eq(cleared.batchMoney, 696, 'back to computed');
    const audits = sql(`select new_values::text from shared.audit_logs where entity_name='ProductionOrder' and entity_id='${P1}' and changed_columns::text like '%BatchMoneyOverride%' order by timestamp`).split('\n').filter(Boolean);
    ok(audits.length >= 2 && audits[0].includes('1200') && audits.at(-1).includes('"BatchMoneyOverride": null'), `audit rows (${audits.length})`);
    log(`fix5 3: audit ${audits.length} rows: ${audits.map((a) => a.slice(0, 120)).join(' || ')}`);
  });

  await s.proof(2, 'Produced (V2-V4): 2 batches × yield 59 = 118 served; flour 11.8 @ 8 + sugar 5.9 @ frozen 5 = 123.90 = EstimatedFullCost; 900 set before produce stays; TotalCost untouched', async () => {
    const [FL, SU] = [await f.product('دقيق FIX5'), await f.product('سكر FIX5')];
    await f.receipt(main, [[SU, 1, 5]]); // E4 for the donated sugar = 5 (frozen at produce)
    await f.storeReceipt([[FL, 30, 8]]);
    await f.storeReceipt([[SU, 30, null]], { supplierId: donor });
    await f.toKitchen([[FL, 30], [SU, 30]]);
    const M = await f.meal('منتج FIX5', [[FL, 5.9], [SU, 2.95]], { yieldServings: 59 });
    P2 = await f.manualOrder(M, 100); // ceil(100 ÷ 59) = 2 batches → 118 produced
    // FIX-6 (N2): planned divides by the servings the 2 whole batches make (118), not the requested 100 - so planned
    // flour 11.8 × 8 + sugar 5.9 × 5 = 123.90 ÷ 118 = 1.05 per meal, the same as after produce below.
    const planned = await mealCost(P2);
    eq(planned.servings, 118, 'planned: 2 batches × 59'); eq(planned.requestedServings, 100, 'requested');
    eq(planned.computedBatchMoney, 123.9, 'planned 94.40 + 29.50'); eq(planned.computedMoneyPerMeal, 1.05, 'planned 123.90 ÷ 118');
    await setMoney(P2, 900, 'KPROOF FIX-5 قبل الإنتاج');
    await f.produce(P2);
    const mc = await mealCost(P2);
    const [totalCost, fullCost, unitCost] = sql1(`select o."TotalCost", o."EstimatedFullCost", b."UnitCost" from kit."ProductionOrders" o join kit."MealBatches" b on b."ProductionOrderId"=o."Id" where o."Id"='${P2}'`).split(' | ').map(Number);
    log(`fix5 2: ${JSON.stringify({ basis: mc.basis, servings: mc.servings, computed: mc.computedBatchMoney, used: mc.batchMoney, perMeal: mc.moneyPerMeal, computedPerMeal: mc.computedMoneyPerMeal, before: mc.overrideSetBeforeProduce, totalCost, fullCost, unitCost })}`);
    eq(mc.basis, 'Produced', 'basis'); eq(mc.servings, 118, 'produced servings'); eq(mc.requestedServings, 100, 'requested (produced)'); eq(mc.estimatesLive, false, 'frozen estimates');
    eq(line(mc, FL).valueSource, 'Actual', 'flour «فعلي»'); eq(line(mc, FL).batchMoney, 94.4, 'flour 11.8 × 8');
    eq(line(mc, SU).valueSource, 'Estimate', 'sugar «تقديري» (frozen)'); eq(line(mc, SU).batchMoney, 29.5, 'sugar 5.9 × 5');
    eq(mc.computedBatchMoney, 123.9, '94.40 + 29.50'); eq(mc.computedBatchMoney, Math.round(fullCost * 100) / 100, 'V2: = EstimatedFullCost');
    eq(mc.computedMoneyPerMeal, 1.05, '123.90 ÷ 118'); eq(mc.batchMoney, 900, 'V4: the override set before produce stays'); eq(mc.moneyPerMeal, 7.63, '900 ÷ 118');
    eq(mc.overrideSetBeforeProduce, true, 'V4 flag');
    eq(totalCost, 94.4, 'V3: TotalCost = the valued actual, not 900'); eq(Math.round(unitCost * 10000) / 10000, 0.8, 'V3: MealBatch.UnitCost = 94.40 ÷ 118');
  });

  await s.proof(4, 'Refusals: cancelled → 409 Costing.OrderCancelled; closed season → 409 Costing.SeasonClosed; the Cook → 403 on both routes', async () => {
    const c = await f.manualOrder(MEAL, 10);
    await api('PUT', `/api/production-orders/${c}/cancel`, km, undefined, [204]);
    eq((await setMoney(c, 5, 'KPROOF', km, [409])).title, 'Costing.OrderCancelled', 'cancelled');
    const K = (await api('POST', '/api/kitchens', admin, { nameAr: `KPROOF-مطبخ FIX5 ${f.tag}`, nameEn: null, location: null })).id;
    await api('POST', `/api/kitchens/${K}/staff`, admin, { employeeId: f.users.km.id });
    const k2 = await userToken(admin, f.users.km);
    const S = (await api('POST', '/api/kitchen/seasons', k2, { kitchenId: K, nameAr: `KPROOF-موسم FIX5 ${f.tag}`, startDate: today(), endDate: dayOffset(10) })).id;
    await api('POST', `/api/kitchen/seasons/${S}/activate`, k2, undefined, [204]);
    const o = (await api('POST', '/api/production-orders', k2, { kitchenId: K, mealId: MEAL, servings: 10 })).id;
    sql(`update kit."Seasons" set "Status"=3 where "Id"='${S}'`); // time shift: the order's season is Closed (KPROOF), the kitchen still active
    eq((await setMoney(o, 5, 'KPROOF', k2, [409])).title, 'Costing.SeasonClosed', 'closed season');
    sql(`update kit."Seasons" set "Status"=2 where "Id"='${S}'`); // put the KPROOF season back
    await mealCost(P1, cook, [403]);
    await setMoney(P1, 5, 'KPROOF', cook, [403]);
  });

  await s.proof(5, 'R1 agrees with /meal-cost; the plan row carries it; live R2 moves by exactly the override and counts the edited batch', async () => {
    const [r1, mc] = [await api('GET', `/api/kitchen/reports/production/${P1}`, km), await mealCost(P1)];
    eq(JSON.stringify(r1.mealCost), JSON.stringify(mc), 'R1 mealCost = /meal-cost');
    const row = (await api('GET', `/api/kitchen/reports/production-plan/${P1PLAN}`, km)).orders.find((x) => x.orderId === P1);
    eq(row.batchMoney, mc.batchMoney, 'plan row batch money'); eq(row.moneyPerMeal, mc.moneyPerMeal, 'plan row per meal'); eq(row.batchMoneyEdited, false, 'not edited');
    const edited = await api('GET', `/api/kitchen/reports/season/${season}`, km); // P2 carries the 900 override
    await setMoney(P2, null, null);
    const plain = await api('GET', `/api/kitchen/reports/season/${season}`, km);
    log(`fix5 5: R2 full ${edited.summary.estimatedFullCost} (edited ${edited.summary.editedBatches}) → ${plain.summary.estimatedFullCost} (edited ${plain.summary.editedBatches})`);
    eq(edited.summary.estimatedFullCost - plain.summary.estimatedFullCost, 900 - 123.9, 'live R2 full cost uses the override (900 − 123.90)');
    eq(edited.summary.editedBatches - plain.summary.editedBatches, 1, 'edited batches flag');
    await setMoney(P2, 900, 'KPROOF FIX-5 قبل الإنتاج'); // leave P2 edited, as proof 2 left it
  });

  await s.proof(6, 'Removed routes → 404; catalog 204 (F1: +23 Finance, R2: +16, KX: +4); role counts; kit 33 (KX +2) / inv 28', async () => {
    const M = MEAL;
    for (const [m, path] of [['GET', '/api/kitchen/ingredient-prices'], ['POST', '/api/kitchen/ingredient-prices'], ['GET', `/api/kitchen/meals/${M}/cost-extras`],
      ['GET', `/api/kitchen/meals/${M}/standard-cost`], ['GET', `/api/kitchen/meals/${M}/standard-costs`], ['GET', '/api/kitchen/costing/meals'],
      ['GET', '/api/kitchen/costing/dashboard'], ['GET', `/api/production-orders/${P1}/extras`], ['GET', '/api/kitchen/donation-quotes'],
      ['POST', '/api/kitchen/donation-quotes'], ['GET', `/api/kitchen/donation-quotes/${M}`]]) {
      await api(m, path, admin, m === 'POST' ? {} : undefined, [404]);
    }
    eq((await api('GET', '/api/permissions/catalog', admin)).length, 204, 'catalog');
    const roles = Object.fromEntries(sql(`select r."Name", count(c."Id") from hr."AspNetRoles" r left join hr."AspNetRoleClaims" c on c."RoleId"=r."Id" group by 1`).split('\n').map((l) => l.split(' | ')));
    log(`fix5 6: roles ${JSON.stringify(roles)}`);
    for (const [role, n] of Object.entries({ Admin: 204, KitchenManager: 48, InventoryManager: 78, Cook: 26, Storekeeper: 39, HR: 27, Manager: 7, Employee: 3, FinanceManager: 41, Accountant: 25, LoansOfficer: 3 } /* KX: +4 Admin, +3 KM, +1 Cook, +2 FM */)) {
      eq(Number(roles[role]), n, `${role} claims`);
    }
    eq(sql1(`select count(*) from hr."AspNetRoleClaims" where "ClaimValue" like 'Kitchen.DonationQuotes.%'`), '0', 'no stale quote claims');
    eq(sql1(`select count(*) from pg_tables where schemaname='kit'`), '33', 'kit tables (KX-A1: + ProductionExtras, ProductionExtraStatusHistory)');
    eq(sql1(`select count(*) from pg_tables where schemaname='inv'`), '28', 'inv tables');
    eq(sql1(`select count(*) from information_schema.sequences where sequence_name='dq_number_seq'`), '0', 'dq sequence dropped');
  });

  return s.results;
}
