// FIX-1 regression (docs/KITCHEN-API-FIX-PLAN.md §3): PO close-short (A1, R1), readiness after PO/request changes (A2, A3),
// one free-stock rule (A4, R2), plan close on produce (A5/D1), staff scope (A6), receipt-PO integrity (A7), inactive
// kitchen and season guards (A8).
import { api, dayOffset, eq, ok, ORDER, roleUser, sql, sql1, suite, today, userToken, waitFor } from './lib.mjs';

export default async function fix1(f) {
  const s = suite('fix1');
  const { admin, km, hr } = f.tokens;
  const { kitchen, store, main, vendor, season } = f.ids;
  const po = (id) => sql1(`select "Status" from inv."PurchaseOrders" where "Id"='${id}'`);

  await s.proof(1, 'A1: PO 10 → receive 4 → close short → top-up 4 → (re-request 6) → Ready → produce; close check; R1 lock', async () => {
    const C = await f.product('قصير');
    const rel = await f.release(await f.plan([[await f.meal('قصير', [[C, 1]]), 100]]));
    await f.readyPo(rel.purchaseOrderId);
    const rc = await f.storeReceipt([[C, 4, 12]], { purchaseOrderId: rel.purchaseOrderId });
    eq(po(rel.purchaseOrderId), '3', 'PartiallyReceived');
    const check = await api('GET', `/api/kitchen/seasons/${season}/close-check`, km);
    eq(check.blockers.find((b) => b.documentId === rel.purchaseOrderId)?.action, 'CloseShort', 'close-check action');
    await api('PUT', `/api/inventory/purchase-orders/${rel.purchaseOrderId}/cancel`, km, { reason: 'KPROOF' }, [409]);
    await api('POST', `/api/inventory/purchase-orders/${rel.purchaseOrderId}/close-short`, km, { reason: 'KPROOF' }, [204]);
    eq(po(rel.purchaseOrderId), '6', 'ClosedShort');
    const top = await waitFor(() => sql1(`select "Id" from kit."MaterialRequests" where "Purpose"=3 and "SourcePurchaseOrderId"='${rel.purchaseOrderId}'`), 'top-up');
    eq(sql1(`select string_agg("RequestedQty"::text, ',') from kit."MaterialRequestLines" where "RequestId"='${top}'`), '4.000', 'top-up for what arrived');
    await f.issueAndReceive(top);
    await f.storeReceipt([[C, 6, 12]]);
    const rr = await api('POST', `/api/production-orders/re-request?planId=${sql1(`select l."PlanId" from kit."ProductionPlanLines" l join kit."ProductionOrders" o on o."PlanLineId"=l."Id" where o."Id"='${rel.orderIds[0]}'`)}`, km);
    await f.issueAndReceive(rr.materialRequestId);
    await f.waitStatus(rel.orderIds[0], ORDER.Ready);
    await f.produce(rel.orderIds[0]);
    ok(!(await api('GET', `/api/kitchen/seasons/${season}/close-check`, km)).blockers.some((b) => b.documentId === rel.purchaseOrderId), 'no PO blocker');
    await f.cancelEntry(rc, km, [409]); // INV2-S4: the stock entry cancel
  });

  await s.proof(2, 'A2: request-materials while the PO is Sent → PO fully received → Ready with no other event', async () => {
    const A = await f.product('أ2'); const C = await f.product('ج2');
    await f.storeReceipt([[A, 50, 5]]);
    const rel = await f.release(await f.plan([[await f.meal('مفتوح', [[A, 2], [C, 1]]), 100]]));
    await f.readyPo(rel.purchaseOrderId);
    await f.issueAndReceive(rel.materialRequestId);
    await f.storeReceipt([[C, 10, 5]]);
    const rm = await api('POST', `/api/production-orders/${rel.orderIds[0]}/request-materials`, km);
    await f.issueAndReceive(rm.materialRequestId);
    eq(f.status(rel.orderIds[0]), ORDER.AwaitingMaterials, 'waits while the PO is open');
    await f.storeReceipt([[C, 10, 5]], { purchaseOrderId: rel.purchaseOrderId });
    await f.waitStatus(rel.orderIds[0], ORDER.Ready, 'Ready after the PO is received');
  });

  await s.proof(3, 'A2: cancel a PO → orders AwaitingMaterials with no PO → re-request by planId → Ready', async () => {
    const C = await f.product('ج3');
    const p = await f.plan([[await f.meal('إلغاء', [[C, 1]]), 50]]);
    const rel = await f.release(p);
    await waitFor(() => sql1(`select 1 from inv."PurchaseOrders" where "Id"='${rel.purchaseOrderId}'`), 'PO');
    await api('PUT', `/api/inventory/purchase-orders/${rel.purchaseOrderId}/cancel`, km, { reason: 'KPROOF' }, [204]);
    await f.waitStatus(rel.orderIds[0], ORDER.AwaitingMaterials);
    eq(sql1(`select "PurchaseOrderId" is null from kit."ProductionOrders" where "Id"='${rel.orderIds[0]}'`), 't', 'PO link dropped');
    await f.storeReceipt([[C, 5, 5]]);
    const rr = await api('POST', `/api/production-orders/re-request?planId=${p}`, km);
    await f.issueAndReceive(rr.materialRequestId);
    await f.waitStatus(rel.orderIds[0], ORDER.Ready);
  });

  await s.proof(4, 'A3: cancel a Submitted Initial request → MaterialsRejected → re-request → Ready', async () => {
    const A = await f.product('أ4');
    await f.storeReceipt([[A, 30, 5]]);
    const p = await f.plan([[await f.meal('طلب ملغي', [[A, 2]]), 50]]);
    const rel = await f.release(p);
    await api('PUT', `/api/material-requests/${rel.materialRequestId}/cancel`, km, undefined, [204]);
    eq(f.status(rel.orderIds[0]), ORDER.MaterialsRejected, 'MaterialsRejected');
    const rr = await api('POST', `/api/production-orders/re-request?planId=${p}`, km);
    eq(sql1(`select "IsActive" from kit."ProductionOrderRequests" where "MaterialRequestId"='${rel.materialRequestId}'`), 'f', 'cancelled link superseded');
    await f.issueAndReceive(rr.materialRequestId);
    await f.waitStatus(rel.orderIds[0], ORDER.Ready);
  });

  await s.proof(5, 'A4/R2: plan dated 3 days ago, a lot expired yesterday → requirements show it unavailable; release asks for all → Ready', async () => {
    const E = await f.product('هـ5');
    await f.storeReceipt([[E, 10, 5]]);
    await f.toKitchen([[E, 10]]);
    sql(`update kit."KitchenStock" set "ExpiryDate"='${dayOffset(-1)}' where "KitchenId"='${kitchen}' and "ProductId"='${E}'`); // time shift (KPROOF lot)
    await f.storeReceipt([[E, 30, 6]]); // another batch, so the release's issue lands in its own lot
    const p = await f.plan([[await f.meal('منتهي', [[E, 1]]), 100]], { planDate: dayOffset(-3) });
    await api('PUT', `/api/production-plans/${p}/approve`, km, undefined, [204]);
    eq((await api('GET', `/api/production-plans/${p}/requirements`, km))[0].availableQty, 0, 'available (R2)');
    const rel = await f.release(p);
    eq(sql1(`select string_agg("RequestedQty"::text, ',') from kit."MaterialRequestLines" where "RequestId"='${rel.materialRequestId}'`), '10.000', 'requests all 10');
    await f.issueAndReceive(rel.materialRequestId);
    await f.waitStatus(rel.orderIds[0], ORDER.Ready);
  });

  await s.proof(6, 'A5/D1: line A produced, line B cancelled → Approved + CanClose → release regenerates B → produce → Closed', async () => {
    const A = await f.product('أ6'); const B = await f.product('ب6');
    await f.storeReceipt([[A, 20, 5], [B, 20, 5]]);
    const p = await f.plan([[await f.meal('خط أ', [[A, 1]]), 50], [await f.meal('خط ب', [[B, 1]]), 50]]);
    const rel = await f.release(p);
    await f.issueAndReceive(rel.materialRequestId);
    for (const o of rel.orderIds) await f.waitStatus(o, ORDER.Ready);
    await f.produce(rel.orderIds[0]);
    await api('PUT', `/api/production-orders/${rel.orderIds[1]}/cancel`, km, undefined, [204]);
    const d = await api('GET', `/api/production-plans/${p}`, km);
    ok(d.status === 'Approved' && d.canClose === true, `plan ${d.status}, canClose ${d.canClose}`);
    const again = await f.release(p);
    await f.waitStatus(again.orderIds[0], ORDER.Ready);
    await f.produce(again.orderIds[0]);
    eq(sql1(`select "Status" from kit."ProductionPlans" where "Id"='${p}'`), '3', 'Closed');
  });

  await s.proof(7, 'A6: a department-scoped Manager sees only their department + own kitchens; HR sees all', async () => {
    const mgr = roleUser('Manager');
    const dept = (await api('POST', '/api/departments', admin, { code: `KP7${f.tag}`.slice(0, 20), nameAr: `KPROOF-قسم ${f.tag}` }, [201])).id;
    await api('PUT', `/api/departments/${dept}/manager`, admin, { managerId: mgr.id }, [204]);
    const jobTitle = (await api('GET', '/api/job-titles', admin)).find((j) => j.isActive);
    const contractType = (await api('GET', '/api/contract-types', admin)).find((c) => c.isActive);
    const nid = `290010101${Date.now().toString().slice(-4)}5`; // 2|900101|01 (Cairo)|NNNN|5
    const emp = (await api('POST', '/api/employees', admin, { firstNameAr: 'KPROOF', lastNameAr: `طاهي القسم ${f.tag}`, nationalId: nid, jobTitleId: jobTitle.id, departmentId: dept, contractTypeId: contractType.id, hireDate: '2026-01-01', notes: 'KPROOF', email: null }, [201])).id;
    await api('POST', `/api/kitchens/${kitchen}/staff`, admin, { employeeId: emp });
    const mt = await userToken(admin, mgr);
    const dm = await api('GET', '/api/kitchen/staff-dashboard', mt);
    const allowed = sql(`select u."Id" from hr."AspNetUsers" u join hr.departments d on d."Id"=u."DepartmentId" where d."ManagerId"='${mgr.id}'`).split('\n');
    ok(dm.rows.some((r) => r.employeeId === emp), 'the department employee is listed');
    ok(dm.rows.every((r) => allowed.includes(r.employeeId) || r.employeeId === mgr.id), 'Manager rows: managed departments + self only');
    eq((await api('GET', `/api/kitchen/staff/by-employee/${f.users.km.id}`, mt)).length, 0, 'by-employee outside the department');
    eq((await api('GET', '/api/kitchen/staff-dashboard', hr)).rows.length, Number(sql1('select count(*) from kit."KitchenStaff"')), 'HR sees all');
  });

  await s.proof(8, 'A7: a kitchen PO keeps its warehouse; a linked receipt keeps the PO warehouse; confirm after the PO closed → 409', async () => {
    const C = await f.product('ج8');
    const rel = await f.release(await f.plan([[await f.meal('ربط', [[C, 1]]), 100]]));
    await waitFor(() => sql1(`select 1 from inv."PurchaseOrders" where "Id"='${rel.purchaseOrderId}'`), 'PO');
    await api('PUT', `/api/inventory/purchase-orders/${rel.purchaseOrderId}`, admin, { warehouseId: main, supplierId: vendor, notes: null }, [409]);
    await f.readyPo(rel.purchaseOrderId);
    const r1 = await f.storeReceipt([[C, 3, 5]], { purchaseOrderId: rel.purchaseOrderId, confirm: false });
    // INV2-S4: the entry's header moved to the main warehouse while it is linked to the store's PO -> 409.
    const d1 = await api('GET', `/api/inventory/stock-entries/${r1}`, admin);
    await api('PUT', `/api/inventory/stock-entries/${r1}`, admin, {
      header: { entryType: 'Receipt', purpose: 'Purchase', postingDate: today(), sourceWarehouseId: null, targetWarehouseId: main, supplierId: vendor,
        familyId: null, beneficiaryId: null, kitchenId: null, kitchenRequestId: null, purchaseOrderId: rel.purchaseOrderId, sourceEntryId: null,
        stockSource: null, stockSourceSupplierId: null, reason: null, referenceNumber: null, notes: null },
      lines: d1.items.map((i) => ({ productId: i.productId, quantity: i.quantity, unitValue: i.unitValue, batchNumber: i.batchNumber, expiryDate: i.expiryDate })) }, [409]);
    await api('POST', `/api/inventory/stock-entries/${r1}/submit`, km, undefined, [200]);
    const r2 = await f.storeReceipt([[C, 2, 5]], { purchaseOrderId: rel.purchaseOrderId, confirm: false });
    // FIX-4 (M1): close-short now refuses while the Draft r2 is linked (it could never be confirmed afterwards) - cancel it.
    await api('POST', `/api/inventory/purchase-orders/${rel.purchaseOrderId}/close-short`, km, { reason: 'KPROOF' }, [409]);
    await api('DELETE', `/api/inventory/stock-entries/${r2}`, km, undefined, [204]); // INV2: a Draft is deleted, never cancelled
    await api('POST', `/api/inventory/purchase-orders/${rel.purchaseOrderId}/close-short`, km, { reason: 'KPROOF' }, [204]);
    // a new receipt against the closed PO is refused
    const late = await f.storeReceipt([[C, 2, 5]], { purchaseOrderId: rel.purchaseOrderId, confirm: false }).then((x) => x, (e) => e);
    ok(late instanceof Error && /409/.test(late.message), `receipt against the closed PO refused: ${late?.message ?? late}`);
  });

  await s.proof(9, 'A8: a closed-season kitchen refuses edit plan / generate / cancel / produce (409 Kitchen.Inactive); a new season → 200', async () => {
    const K = (await api('POST', '/api/kitchens', admin, { nameAr: `KPROOF-مطبخ مغلق ${f.tag}`, location: null })).id;
    await api('POST', `/api/kitchens/${K}/staff`, admin, { employeeId: f.users.km.id });
    const k2 = await userToken(admin, f.users.km);
    const S = (await api('POST', '/api/kitchen/seasons', k2, { kitchenId: K, nameAr: `KPROOF-موسم ${f.tag}`, startDate: today(), endDate: dayOffset(10) })).id;
    await api('POST', `/api/kitchen/seasons/${S}/activate`, k2, undefined, [204]);
    const M = await f.meal('مغلق', [[await f.product('مغلق'), 1]]);
    const p = (await api('POST', '/api/production-plans', k2, { kitchenId: K, planDate: today() })).id;
    await api('POST', `/api/production-plans/${p}/lines`, k2, { mealId: M, plannedServings: 10 });
    const o = (await api('POST', '/api/production-orders', k2, { kitchenId: K, mealId: M, servings: 10 })).id;
    await api('PUT', `/api/production-orders/${o}/cancel`, k2, undefined, [204]);
    await api('POST', `/api/kitchen/seasons/${S}/close`, k2, { notes: 'KPROOF' }, [204]);
    for (const [m, path, body] of [['PUT', `/api/production-plans/${p}`, { planDate: today() }], ['POST', `/api/production-plans/${p}/generate-orders`, undefined],
      ['PUT', `/api/production-orders/${o}/cancel`, undefined], ['PUT', `/api/production-orders/${o}/produce`, undefined]]) {
      eq((await api(m, path, k2, body, [409])).title, 'Kitchen.Inactive', `${m} ${path}`);
    }
    const S2 = (await api('POST', '/api/kitchen/seasons', k2, { kitchenId: K, nameAr: `KPROOF-موسم جديد ${f.tag}`, startDate: today(), endDate: dayOffset(10) }, [201])).id;
    await api('POST', `/api/kitchen/seasons/${S2}/activate`, k2, undefined, [204]);
    await api('PUT', `/api/production-plans/${p}`, k2, { planDate: today() }, [204]);
    if (!store) ok(false, 'no store');
  });

  return s.results;
}
