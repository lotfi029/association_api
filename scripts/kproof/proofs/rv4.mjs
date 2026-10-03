// RV4 (API review): Kitchen workflow - KIT-M1, M2, L1, L2, L3, L4, L5, L6, L7, L8. One case per finding: the bug refused
// with its status and code, and the legitimate path still working. KPROOF data on the run's fixture kitchen, plus a fresh
// kitchen for the season/reactivation cases.

import { api, dayOffset, eq, log, ok, sql, sql1, suite, today } from './lib.mjs';
import { expectError } from './finlib.mjs';
import { attempt, refreshTokens } from './rvlib.mjs';

export default async function rv4(f) {
  const s = suite('rv4');
  const t = await refreshTokens(f); // the fixture tokens are past their 15-minute life by now (helpers read them too)
  const { admin, km } = t;
  const { kitchen } = f.ids;
  const lots = (productId) => sql(`select "SourceBatchId","WarehouseId","Quantity","ExpiryDate" from kit."KitchenStock"
    where "KitchenId"='${kitchen}' and "ProductId"='${productId}' and "Quantity" > 0 order by "Quantity" desc`).split('\n').filter(Boolean)
    // split on '|' and trim: sql() trims the whole output, so a NULL expiry on the last row loses the trailing space.
    .map((l) => { const [batch, warehouse, qty, expiry] = l.split('|').map((x) => x.trim()); return { batch, warehouse, qty: Number(qty), expiry }; });
  const writeOff = async (lines) => {
    const w = (await api('POST', '/api/material-write-offs', km, { kitchenId: kitchen, reason: 'Spoiled' })).id;
    for (const [lot, productId, quantity] of lines) {
      await api('POST', `/api/material-write-offs/${w}/lines`, km, { productId, sourceBatchId: lot.batch, warehouseId: lot.warehouse, quantity });
    }
    return w;
  };

  // A product E with 10 in the kitchen, and a plan order Ready holding all 10 (release: the kitchen covers it).
  const E = await f.product('RV4 محجوز');
  await f.storeReceipt([[E, 10, 5]]);
  await f.toKitchen([[E, 10]]);
  const meal = await f.meal('RV4', [[E, 10]], { yieldServings: 10 }); // 10 servings need all 10 of E
  const plan = await f.plan([[meal, 10]]);
  await f.release(plan);
  const ready = sql1(`select o."Id" from kit."ProductionOrders" o join kit."ProductionPlanLines" pl on pl."Id"=o."PlanLineId" where pl."PlanId"='${plan}'`);
  eq(sql1(`select "Status" from kit."ProductionOrders" where "Id"='${ready}'`), 5, 'setup: the plan order is Ready'); // 5 = Ready
  const [lot1] = lots(E);

  await s.proof(1, 'KIT-M1 a write-off of an in-date lot that would eat a Ready order\'s reservation gets 409; an expired lot still writes off', async () => {
    const w = await writeOff([[lot1, E, 5]]);
    await expectError('PUT', `/api/material-write-offs/${w}/confirm`, km, undefined, 409, 'KitchenStock.Reserved');
    eq(Number(sql1(`select sum("Quantity") from kit."KitchenStock" where "KitchenId"='${kitchen}' and "ProductId"='${E}'`)), 10, 'the reserved lot is untouched');
    await api('PUT', `/api/material-write-offs/${w}/cancel`, km, undefined, [204]);
    // A second lot of E, expired yesterday (KPROOF time shift): never reserved, so it writes off freely.
    await f.storeReceipt([[E, 5, 6]]);
    await f.toKitchen([[E, 5]]);
    const lot2 = lots(E).find((l) => l.qty === 5) ?? (() => { throw new Error('no second lot'); })();
    sql(`update kit."KitchenStock" set "ExpiryDate"='${dayOffset(-1)}' where "KitchenId"='${kitchen}' and "ProductId"='${E}' and "SourceBatchId"='${lot2.batch}'`);
    const w2 = await writeOff([[lot2, E, 5]]);
    await api('PUT', `/api/material-write-offs/${w2}/confirm`, km, undefined, [204]);
    eq(sql1(`select "Status" from kit."ProductionOrders" where "Id"='${ready}'`), 5, 'the Ready order stays Ready');
  });

  await s.proof(2, 'KIT-M1 a manual produce cannot consume another Ready order\'s reservation (409); the Ready order still produces', async () => {
    const manual = await f.manualOrder(meal, 6);
    await expectError('PUT', `/api/production-orders/${manual}/produce`, km, undefined, 409, 'KitchenStock.Reserved');
    await api('PUT', `/api/production-orders/${manual}/cancel`, km, undefined, [204]);
    // (The Ready order is produced at the end of proof 3, after its line-quantity checks.)
  });

  await s.proof(3, 'KIT-M2 raising a Ready order\'s line beyond free stock gets 409; within free stock it succeeds; then it produces', async () => {
    const line = sql1(`select "Id" from kit."ProductionOrderLines" where "OrderId"='${ready}'`);
    await expectError('PUT', `/api/production-orders/lines/${line}`, km, { actualQty: 12 }, 409, 'KitchenStock.Reserved');
    await api('PUT', `/api/production-orders/lines/${line}`, km, { actualQty: 8 }, [204]);
    await api('PUT', `/api/production-orders/lines/${line}`, km, { actualQty: 10 }, [204]);
    eq(Number(sql1(`select "ActualQty" from kit."ProductionOrderLines" where "Id"='${line}'`)), 10, 'line back to 10');
    await api('PUT', `/api/production-orders/${ready}/produce`, km, undefined, [204]);
  });

  await s.proof(4, 'KIT-L3 a quantity of 0.0004 gets 400, not 500; 0.5 passes', async () => {
    const P = await f.product('RV4 L3');
    await f.storeReceipt([[P, 3, 5]]);
    await f.toKitchen([[P, 3]]);
    const [lot] = lots(P);
    const w = (await api('POST', '/api/material-write-offs', km, { kitchenId: kitchen, reason: 'Damaged' })).id;
    await expectError('POST', `/api/material-write-offs/${w}/lines`, km, { productId: P, sourceBatchId: lot.batch, warehouseId: lot.warehouse, quantity: 0.0004 }, 400);
    await expectError('POST', `/api/material-write-offs/${w}/lines`, km, { productId: P, sourceBatchId: lot.batch, warehouseId: lot.warehouse, quantity: 2000000000 }, 400);
    await api('POST', `/api/material-write-offs/${w}/lines`, km, { productId: P, sourceBatchId: lot.batch, warehouseId: lot.warehouse, quantity: 0.5 });
    await api('PUT', `/api/material-write-offs/${w}/confirm`, km, undefined, [204]);
  });

  await s.proof(5, 'KIT-L4 a second line for the same product on a request gets 409', async () => {
    const P = await f.product('RV4 L4');
    const r = (await api('POST', '/api/material-requests', km, { kitchenId: kitchen, neededBy: today() })).id;
    await api('POST', `/api/material-requests/${r}/lines`, km, { productId: P, requestedQty: 2 });
    await expectError('POST', `/api/material-requests/${r}/lines`, km, { productId: P, requestedQty: 3 }, 409, 'Request.DuplicateProduct');
    await api('PUT', `/api/material-requests/${r}/cancel`, km, undefined, [204]);
  });

  await s.proof(6, 'KIT-L6 approving an empty plan gets 409; a plan with a line approves', async () => {
    const empty = (await api('POST', '/api/production-plans', km, { kitchenId: kitchen, planDate: today() })).id;
    await expectError('PUT', `/api/production-plans/${empty}/approve`, km, undefined, 409, 'Plan.NoLines');
    await api('PUT', `/api/production-plans/${empty}/close`, km, undefined, [200, 204, 409]); // tidy (a Draft plan may refuse close)
    const one = await f.plan([[meal, 10]]);
    await api('PUT', `/api/production-plans/${one}/approve`, km, undefined, [204]);
    await api('PUT', `/api/production-plans/${one}/close`, km, undefined, [200, 204]);
  });

  await s.proof(7, 'KIT-L7 a Draft plan order from generate-orders cannot be produced (409 MaterialsNotReceived)', async () => {
    const p = await f.plan([[meal, 10]]);
    await api('PUT', `/api/production-plans/${p}/approve`, km, undefined, [204]);
    await api('POST', `/api/production-plans/${p}/generate-orders`, km);
    const o = sql1(`select o."Id" from kit."ProductionOrders" o join kit."ProductionPlanLines" pl on pl."Id"=o."PlanLineId" where pl."PlanId"='${p}' and o."Status" <> 3`);
    eq(sql1(`select "Status" from kit."ProductionOrders" where "Id"='${o}'`), 1, 'a Draft plan order'); // 1 = Draft
    await expectError('PUT', `/api/production-orders/${o}/produce`, km, undefined, 409, 'Production.MaterialsNotReceived');
    await api('PUT', `/api/production-orders/${o}/cancel`, km, undefined, [204]);
    await api('PUT', `/api/production-plans/${p}/close`, km, undefined, [200, 204]);
  });

  await s.proof(8, 'KIT-L5 an unknown meal batch gets 404 MealBatch.NotFound in Arabic', async () => {
    const r = await expectError('GET', `/api/meal-batches/${'00000000-0000-7000-8000-000000000001'}`, km, undefined, 404, 'MealBatch.NotFound');
    ok(/[؀-ۿ]/.test(r?.detail ?? ''), `Arabic detail «${r?.detail}»`);
  });

  // A fresh kitchen with an Active season for the season cases (admin: Kitchens.OperateAll).
  const k2 = (await api('POST', '/api/kitchens', admin, { nameAr: `KPROOF-RV4 مطبخ ${f.tag}`, nameEn: null, location: null })).id;
  const newSeason = async (kitchenId) => {
    const id = (await api('POST', '/api/kitchen/seasons', admin, { kitchenId, nameAr: `KPROOF-RV4 موسم ${f.tag}-${Date.now()}`, startDate: today(), endDate: dayOffset(30) })).id;
    await api('POST', `/api/kitchen/seasons/${id}/activate`, admin, undefined, [204]);
    return id;
  };

  await s.proof(9, 'KIT-L2/N12 a season close racing a plan create: never a plan on the closed season', async () => {
    const season = await newSeason(k2);
    const [plan2, close] = await Promise.all([
      attempt('POST', '/api/production-plans', admin, { kitchenId: k2, planDate: today() }),
      attempt('POST', `/api/kitchen/seasons/${season}/close`, admin, { notes: 'KPROOF RV4 race' }),
    ]);
    log(`  plan create ${plan2.status} ${plan2.code ?? ''} / close ${close.status} ${close.code ?? ''}`);
    // Serialised by the kitchen row (create FOR SHARE, close FOR UPDATE): either the create came first - it committed
    // while the season was Active, and the close check then saw it (a Draft plan is not a close blocker, so the close may
    // still succeed) - or the close came first and the create met an inactive kitchen (409 Kitchen.Inactive). What must
    // never happen is a plan created AFTER the close committed.
    ok(close.status === 204 || close.status === 409, `close ${close.status}`);
    if (plan2.status === 201) {
      const created = sql1(`select p."CreatedAtUtc" <= coalesce(s."ClosedAtUtc", 'infinity') from kit."ProductionPlans" p, kit."Seasons" s where p."Id"='${plan2.data.id}' and s."Id"='${season}'`);
      eq(created, 't', 'the plan was created before the season closed');
      eq(sql1(`select "SeasonId" from kit."ProductionPlans" where "Id"='${plan2.data.id}'`), season, 'stamped with the season it was created in');
    } else {
      eq(plan2.status, 409, 'create after the close');
      eq(plan2.code, 'Kitchen.Inactive', 'refused by the inactive kitchen');
      eq(close.status, 204, 'the close won');
    }
    if (close.status === 409) {
      if (plan2.status === 201) await api('PUT', `/api/production-plans/${plan2.data.id}/close`, admin, undefined, [200, 204, 409]);
      await api('POST', `/api/kitchen/seasons/${season}/close`, admin, { notes: 'KPROOF RV4' }, [204]);
    }
  });

  await s.proof(10, 'KIT-L1 reactivating a kitchen with no season gets 409; activating a season reopens it', async () => {
    eq(sql1(`select "IsActive" from kit."Kitchens" where "Id"='${k2}'`), 'f', 'the closed season deactivated the kitchen');
    await expectError('PUT', `/api/kitchens/${k2}/active`, admin, { isActive: true }, 409, 'Season.NoActiveSeason');
    eq(sql1(`select "IsActive" from kit."Kitchens" where "Id"='${k2}'`), 'f', 'still inactive');
    await newSeason(k2);
    eq(sql1(`select "IsActive" from kit."Kitchens" where "Id"='${k2}'`), 't', 'reopened by the season');
  });

  await s.proof(11, 'KIT-L8 removing kitchen staff is the recorded BR-007 exception: the row goes, the audit log keeps it', async () => {
    await api('POST', `/api/kitchens/${k2}/staff`, admin, { employeeId: f.users.cook.id });
    await api('DELETE', `/api/kitchens/${k2}/staff/${f.users.cook.id}`, admin, undefined, [204]);
    eq(sql1(`select count(*) from kit."KitchenStaff" where "KitchenId"='${k2}' and "EmployeeId"='${f.users.cook.id}'`), 0, 'assignment row removed');
    ok(Number(sql1(`select count(*) from shared.audit_logs where entity_name='KitchenStaff' and old_values::text like '%${f.users.cook.id}%'`)) >= 1, 'the removal is in the audit log');
  });

  return s.results;
}
