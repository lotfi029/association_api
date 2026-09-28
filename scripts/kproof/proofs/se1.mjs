// SE-A1 regression: kitchen seasons - create/activate, stamping, close check → close (kitchen and store inactive), the
// E3 guard, and the backfill invariant (KITCHEN-SEASONS-PLAN §6). Uses its own kitchen, so the fixture kitchen stays open.
import { api, dayOffset, eq, ok, sql1, suite, today, userToken, waitFor } from './lib.mjs';

export default async function se1(f) {
  const s = suite('se1');
  const { admin } = f.tokens;
  const K = (await api('POST', '/api/kitchens', admin, { nameAr: `KPROOF-مطبخ الموسم ${f.tag}`, nameEn: null, location: null })).id;
  await api('POST', `/api/kitchens/${K}/staff`, admin, { employeeId: f.users.km.id });
  const W = (await api('POST', '/api/inventory/warehouses', admin, { code: `KPR-SEA-${f.tag}`, nameAr: `KPROOF-مخزن الموسم ${f.tag}`, nameEn: null, warehouseType: 'Main', address: null, notes: null, kitchenId: K })).id;
  const km = await userToken(admin, f.users.km); // scope change: staffed on K
  let S1;

  await s.proof(1, 'no season → 409; create (bad dates 400), activate → kitchen and store active; a second activation → 409', async () => {
    await api('POST', '/api/production-plans', km, { kitchenId: K, planDate: today() }, [409]);
    await api('PUT', `/api/kitchens/${K}/active`, admin, { isActive: false }, [204]);
    S1 = (await api('POST', '/api/kitchen/seasons', km, { kitchenId: K, nameAr: `KPROOF-موسم رمضان ${f.tag}`, startDate: today(), endDate: dayOffset(30) }, [201])).id;
    await api('POST', '/api/kitchen/seasons', km, { kitchenId: K, nameAr: `KPROOF-موسم خطأ ${f.tag}`, startDate: today(), endDate: '2020-01-01' }, [400]);
    await api('POST', `/api/kitchen/seasons/${S1}/activate`, km, undefined, [204]);
    await waitFor(() => sql1(`select 1 from inv."Warehouses" where "Id"='${W}' and "IsActive"`), 'store reactivated');
    eq(sql1(`select "IsActive" from kit."Kitchens" where "Id"='${K}'`), 't', 'kitchen active');
    const S2 = (await api('POST', '/api/kitchen/seasons', km, { kitchenId: K, nameAr: `KPROOF-موسم ثانٍ ${f.tag}`, startDate: today(), endDate: dayOffset(30) }, [201])).id;
    await api('POST', `/api/kitchen/seasons/${S2}/activate`, km, undefined, [409]);
    await api('PUT', `/api/kitchens/${K}/active`, admin, { isActive: false }, [409]);
  });

  let plan; let request; let order; let receipt;
  await s.proof(2, 'stamping: plan, request, order and a store receipt carry the Active season', async () => {
    plan = (await api('POST', '/api/production-plans', km, { kitchenId: K, planDate: today() })).id;
    request = (await api('POST', '/api/material-requests', km, { kitchenId: K, neededBy: today() })).id;
    const meal = await f.meal('موسم', [[await f.product('موسم'), 1]]);
    order = (await api('POST', '/api/production-orders', km, { kitchenId: K, mealId: meal, servings: 10 })).id;
    receipt = (await api('POST', '/api/inventory/receipts', km, { supplierId: f.ids.vendor, warehouseId: W, contributionKindId: f.ids.goods, receiptDate: today(), referenceNumber: null, notes: 'KPROOF' })).id;
    for (const [t, id] of [['kit."ProductionPlans"', plan], ['kit."MaterialRequests"', request], ['kit."ProductionOrders"', order], ['inv."StockReceipts"', receipt]]) {
      eq(sql1(`select "SeasonId"='${S1}' from ${t} where "Id"='${id}'`), 't', `${t} stamped`);
    }
  });

  await s.proof(7, 'close check lists the open documents; close → 409; resolve; close → kitchen and store inactive, staff kept', async () => {
    const check = await api('GET', `/api/kitchen/seasons/${S1}/close-check`, km);
    ok(!check.canClose && check.blockers.some((b) => b.kind === 'OpenProductionOrder') && check.blockers.some((b) => b.kind === 'OpenMaterialRequest'), 'blockers listed');
    await api('POST', `/api/kitchen/seasons/${S1}/close`, km, { notes: 'KPROOF' }, [409]);
    await api('PUT', `/api/production-orders/${order}/cancel`, km, undefined, [204]);
    await api('PUT', `/api/material-requests/${request}/cancel`, km, undefined, [204]);
    const empty = await api('GET', `/api/kitchen/seasons/${S1}/close-check`, km);
    ok(empty.canClose, `still blocked: ${JSON.stringify(empty.blockers)}`);
    await api('POST', `/api/kitchen/seasons/${S1}/close`, km, { notes: 'KPROOF' }, [204]);
    await waitFor(() => sql1(`select 1 from inv."Warehouses" where "Id"='${W}' and not "IsActive"`), 'store deactivated');
    eq(sql1(`select k."IsActive" from kit."Kitchens" k where k."Id"='${K}'`), 'f', 'kitchen inactive');
    eq(Number(sql1(`select count(*) from kit."KitchenStaff" where "KitchenId"='${K}'`)), 1, 'staff kept');
  });

  await s.proof('2b', 'after close: no new documents (409); reads stay open', async () => {
    await api('POST', '/api/production-plans', km, { kitchenId: K, planDate: today() }, [409]);
    await api('POST', '/api/material-requests', km, { kitchenId: K, neededBy: today() }, [409]);
    await api('GET', `/api/kitchen/seasons/${S1}`, km, undefined, [200]);
  });

  await s.proof(9, 'backfill invariant: no season-stamped header is left without a season', async () => {
    const q = ['ProductionPlans', 'ProductionOrders', 'MaterialRequests', 'KitchenDeliveries', 'MaterialWriteOffs', 'KitchenMaterialReturns', 'MealBatches', 'MealDistributions', 'MealWaste']
      .map((t) => `(select count(*) from kit."${t}" where "SeasonId" is null)`).join(' + ');
    eq(Number(sql1(`select ${q}`)), 0, 'unstamped headers');
  });

  return s.results;
}
