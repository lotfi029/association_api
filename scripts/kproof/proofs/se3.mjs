// SE-A3 regression: R1 production cost report (per order and per plan, CSV), R2 season report frozen at close, sponsor
// letters, ?live=true (Admin only) - KITCHEN-SEASONS-PLAN §6 proofs 6-8; plus FIX-3 C10/R15 (each plan-report row equals
// its order's own report).
import { api, dayOffset, eq, ok, sql1, suite, today, userToken, waitFor } from './lib.mjs';

export default async function se3(f) {
  const s = suite('se3');
  const { admin } = f.tokens;
  let km = f.tokens.km;

  await s.proof(6, 'R1: cost = Σ consumption (psql), sources per batch, plan report, CSV unknown section → 400', async () => {
    const V = await f.product('قيم SE3'); const G = await f.product('تبرع SE3');
    await f.storeReceipt([[V, 50, 7]]);
    await f.storeReceipt([[G, 50]], { supplierId: f.ids.donor }); // donated, no value
    const M = await f.meal('تقرير', [[V, 1], [G, 1]]);
    const p = await f.plan([[M, 100], [M, 50]]);
    const rel = await f.release(p);
    await f.issueAndReceive(rel.materialRequestId);
    for (const o of rel.orderIds) { await f.waitStatus(o, 5); await f.produce(o); }
    const r1 = await api('GET', `/api/kitchen/reports/production/${rel.orderIds[0]}`, km);
    eq(r1.cost.valuedCost, Number(sql1(`select sum("Quantity"*"UnitValue") from kit."ProductionConsumption" where "OrderId"='${rel.orderIds[0]}' and "UnitValue" is not null`)), 'valued cost = Σ consumption');
    ok(r1.ingredients.every((i) => i.batches.length > 0), 'batch sources listed');
    const plan = await api('GET', `/api/kitchen/reports/production-plan/${p}`, km);
    for (const row of plan.orders) {
      const one = await api('GET', `/api/kitchen/reports/production/${row.orderId}`, km);
      eq(row.valuedCost, one.cost.valuedCost, `plan row ${row.orderNumber} valued = its report`);
      eq(row.estimatedFullCost, one.cost.estimatedFullCost, `plan row ${row.orderNumber} full = its report`);
      eq(row.moneyEstimated, one.money.estimatedTotal, `plan row ${row.orderNumber} money = its report`);
      eq(row.servingsProduced, one.quantities.servingsProduced, `plan row ${row.orderNumber} servings`);
    }
    await api('GET', `/api/kitchen/reports/production/${rel.orderIds[0]}/csv?section=nope`, km, undefined, [400]);
    await api('GET', `/api/kitchen/reports/production/${rel.orderIds[0]}/csv?section=cost`, km, undefined, [200]);
  });

  await s.proof('C10b', 'FIX-3 follow-up: plan rows of OPEN orders (released, not produced) equal their own reports too', async () => {
    const V = await f.product('مفتوح SE3');
    await f.receipt(f.ids.main, [[V, 1, 9]]); // E4 estimate 9 (last receipt)
    const p = await f.plan([[await f.meal('مفتوح', [[V, 2]]), 100], [await f.meal('مفتوح ٢', [[V, 1]]), 50]]);
    const rel = await f.release(p);
    // The PO is created by Inventory from the outbox after release commits - wait for it, or both reports race it.
    if (rel.purchaseOrderId) await waitFor(() => sql1(`select 1 from inv."PurchaseOrders" where "Id"='${rel.purchaseOrderId}'`), 'PO');
    ok(rel.purchaseOrderId, 'the release raised a PO (money rows are exercised)');
    const plan = await api('GET', `/api/kitchen/reports/production-plan/${p}`, km);
    ok(plan.orders.length === 2 && plan.orders.every((r) => r.status !== 'Produced'), 'two open orders');
    for (const row of plan.orders) {
      const one = await api('GET', `/api/kitchen/reports/production/${row.orderId}`, km);
      eq(row.valuedCost, one.cost.valuedCost, `open row ${row.orderNumber} valued = its report`);
      eq(row.estimatedFullCost, one.cost.estimatedFullCost, `open row ${row.orderNumber} full = its report`);
      eq(row.moneyEstimated, one.money.estimatedTotal, `open row ${row.orderNumber} money = its report`);
    }
  });

  // A season to close: its own kitchen + store, a donor's in-kind receipt, one sponsored order, leftovers wasted.
  const K = (await api('POST', '/api/kitchens', admin, { nameAr: `KPROOF-مطبخ التقارير ${f.tag}`, nameEn: null, location: null })).id;
  await api('POST', `/api/kitchens/${K}/staff`, admin, { employeeId: f.users.km.id });
  const W = (await api('POST', '/api/inventory/warehouses', admin, { code: `KPR-RPT-${f.tag}`, nameAr: `KPROOF-مخزن التقارير ${f.tag}`, nameEn: null, warehouseType: 'Main', address: null, notes: null, kitchenId: K })).id;
  km = await userToken(admin, f.users.km);
  const S3 = (await api('POST', '/api/kitchen/seasons', km, { kitchenId: K, nameAr: `KPROOF-موسم التقارير ${f.tag}`, startDate: today(), endDate: dayOffset(30) })).id;
  await api('POST', `/api/kitchen/seasons/${S3}/activate`, km, undefined, [204]);
  await waitFor(() => sql1(`select 1 from inv."Warehouses" where "Id"='${W}' and "IsActive"`), 'store active');

  await s.proof(7, 'close the season: in-kind receipt → production → waste the leftovers → close; the snapshot is written', async () => {
    const D = await f.product('تبرع عيني SE3');
    const rc = (await api('POST', '/api/inventory/receipts', km, { supplierId: f.ids.donor, warehouseId: W, contributionKindId: f.ids.goods, receiptDate: today(), referenceNumber: null, notes: 'KPROOF' })).id;
    await api('POST', `/api/inventory/receipts/${rc}/items`, km, { productId: D, quantity: 10, batchNumber: null, expiryDate: null, unitValue: null, notes: null });
    await api('PUT', `/api/inventory/receipts/${rc}/confirm`, km, undefined, [204]);
    const mr = (await api('POST', '/api/material-requests', km, { kitchenId: K, neededBy: today() })).id;
    await api('POST', `/api/material-requests/${mr}/lines`, km, { productId: D, requestedQty: 10 });
    await api('PUT', `/api/material-requests/${mr}/submit`, km, undefined, [204]);
    const iss = (await api('POST', '/api/inventory/kitchen-issues', km, { warehouseId: W, kitchenId: K, requestId: mr })).id;
    await api('POST', `/api/inventory/kitchen-issues/${iss}/items`, km, { productId: D, quantity: 10, overrideBatchId: null });
    await api('PUT', `/api/inventory/kitchen-issues/${iss}/confirm`, km, undefined, [204]);
    const del = await waitFor(() => sql1(`select "Id" from kit."KitchenDeliveries" where "SourceIssueId"='${iss}'`), 'delivery');
    await api('PUT', `/api/kitchen-deliveries/${del}/receive`, km, { lines: null, discrepancyReason: null }, [204]);
    const M = await f.meal('موسم التقارير', [[D, 1]], { sponsor: f.ids.donor });
    const o = (await api('POST', '/api/production-orders', km, { kitchenId: K, mealId: M, servings: 100 })).id;
    await api('PUT', `/api/production-orders/${o}/produce`, km, undefined, [204]);
    const batch = sql1(`select "Id" from kit."MealBatches" where "ProductionOrderId"='${o}'`);
    await api('POST', '/api/meal-waste', km, { mealBatchId: batch, quantity: 100, reason: 'Leftover', notes: 'KPROOF' }, [200, 201]);
    const check = await api('GET', `/api/kitchen/seasons/${S3}/close-check`, km);
    ok(check.canClose, `blocked: ${JSON.stringify(check.blockers)}`);
    await api('POST', `/api/kitchen/seasons/${S3}/close`, km, { notes: 'KPROOF' }, [204]);
    ok(Number(sql1(`select count(*) from kit."SeasonReportSnapshots" where "SeasonId"='${S3}'`)) >= 2, 'summary + sponsor snapshots');
  });

  await s.proof(8, 'R2 frozen: the donor block reconciles; letter 200; outsider 404; a rename keeps the frozen name; ?live=true Admin only', async () => {
    const r2 = await api('GET', `/api/kitchen/reports/season/${S3}`, km);
    ok(r2.isFrozen, 'frozen');
    eq(r2.summary.servingsProduced, 100, 'servings produced');
    const donorBlock = r2.sponsors.find((b) => b.supplierId === f.ids.donor);
    ok(donorBlock && donorBlock.inKind.lines.length === 1 && donorBlock.meals.servingsProduced === 100, 'donor in-kind + meals');
    eq(r2.sponsors.reduce((n, b) => n + b.meals.servingsProduced, 0), r2.summary.servingsProduced, 'blocks add up to the summary');
    await api('GET', `/api/kitchen/reports/season/${S3}/sponsor/${f.ids.donor}`, km, undefined, [200]);
    await api('GET', `/api/kitchen/reports/season/${S3}/sponsor/${f.ids.vendor}`, km, undefined, [404]);
    const name = donorBlock.nameAr;
    await api('PUT', `/api/suppliers/${f.ids.donor}`, admin, { nameAr: `${name} (معدّل)`, nameEn: null, supplierType: 'DonorIndividual', phone: null, email: null, address: null, contactPerson: null, taxNumber: null, notes: null }, [204]);
    const again = await api('GET', `/api/kitchen/reports/season/${S3}`, km);
    eq(again.sponsors.find((b) => b.supplierId === f.ids.donor).nameAr, name, 'frozen name');
    await api('PUT', `/api/suppliers/${f.ids.donor}`, admin, { nameAr: name, nameEn: null, supplierType: 'DonorIndividual', phone: null, email: null, address: null, contactPerson: null, taxNumber: null, notes: null }, [204]);
    await api('GET', `/api/kitchen/reports/season/${S3}?live=true`, km, undefined, [403]);
    const live = await api('GET', `/api/kitchen/reports/season/${S3}?live=true`, admin);
    ok(!live.isFrozen, 'live for Admin');
  });

  return s.results;
}
