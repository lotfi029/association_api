// LR-FIX-2 proofs (the second review). Each was first run against the LR-FIX-1 API (48265e5) and failed there, then against
// the fix - see docs/LENDING-RETIREMENT-RUN-STATE.md «LR-FIX-2». Tagged KPROOF-LR-<tag>; its own products and households.
//   G1  a confirmed distribution of a product that turned lendable since → cancel 400 Product.IsLendable; D7 holds
//   G2  a confirmed ToSupplier return of a product that turned lendable since → cancel 400 Product.IsLendable; D7 holds
//   G3  (regression) a receipt with two lines on one batch beside another on that batch → cancel 204, D7 holds
//   G4  «عُثر عليه» on a unit outside the caller's warehouses → 404 (the unit read is scoped)
//   G5  «عُثر عليه» on a lost unit whose product is no longer lendable → 409 LendableUnit.ProductNotLendable
//   G6  the signed pledge of a lending on a medical need line: hidden without Members.Health (household list and file,
//       inventory file, lending detail); Admin still sees it
//   G7  a purpose equal to the redaction text → 400 (create and update)
import { api, expectError, invariantD7, sql1, today, dayOffset } from './lrlib.mjs';
import { eq, familyHead, ok, suite, userToken } from '../../../scripts/kproof/proofs/lib.mjs';
import { download, uploadPledge } from './upload.mjs';

const MEDICAL_ROOT = '0f1c0205-0000-7000-8000-000001000000'; // «طبي» (sensitive)
const MEDICAL_CAT = '0f1c0205-0000-7000-8000-000001010100'; // «باطنة › علاج»
const HIDDEN = 'غرض محجوب (بيانات صحية)';

export default async function fix2(w) {
  const s = suite('fix2');
  const { ids, tokens: t } = w;
  const product = async (name) => (await api('POST', '/api/inventory/products', t.admin, {
    sku: null, nameAr: `KPROOF-LR ${name} ${w.tag}`, categoryId: sql1(`select "CategoryId" from inv."Products" where "Id"='${ids.blanket}'`),
    unitOfMeasureId: ids.piece, isBatchTracked: false, shelfLifeDays: null, description: null,
  })).id;
  const caseType = sql1(`select "Id" from ben."CaseTypes" where "IsActive" order by "CreatedAtUtc" limit 1`);
  const household = async (name) => (await api('POST', '/api/families', t.admin, {
    family: {
      nameAr: `KPROOF-LR ${name} ${w.tag}`, phone: '01000000000', declaredHouseholdSize: null, address: null, notes: null, caseTypeIds: [caseType],
      priorityId: null, incomeStatusId: null, monthlyIncome: null, incomeSources: null, governorateId: sql1(`select "Id" from ben."Governorates" where "Code"='01'`) || null,
    },
    head: familyHead(`KPROOF-LR ${name} ${w.tag}`),
    beneficiaries: [],
  }, [201])).id;
  const famZ = await household('أسرة ع');
  const headZ = sql1(`select "Id" from ben."Beneficiaries" where "FamilyId"='${famZ}' and "IsHead"`);
  const lendingBody = (body) => ({
    familyId: famZ, beneficiaryId: null, needLineId: null, warehouseId: ids.w1, purpose: 'KPROOF LR-FIX-2 إعارة', periodType: 'Fixed',
    lentOn: null, expectedReturnDate: dayOffset(30), receiverName: 'KPROOF مستلم', receiverNationalId: null, receiverPhone: '01000000001',
    isHistorical: false, notes: null, unitIds: [], ...body,
  });
  const lend = async (body, token = t.sk) => {
    const d = await api('POST', '/api/inventory/lendings', token, lendingBody(body), [201]);
    await uploadPledge(token, d.id);
    await api('PUT', `/api/inventory/lendings/${d.id}/handover`, token, {}, [204]);
    return { ...d, items: (await api('GET', `/api/inventory/lendings/${d.id}`, token)).items };
  };
  const available = async (productId, warehouseId = ids.w1) => (await w.units(productId, warehouseId)).filter((u) => u.status === 'Available');
  // A lost lending unit, retired by approval: the state «عُثر عليه» acts on.
  const lostUnit = async (name) => {
    const p = await product(name);
    await w.lendable(p, true);
    await w.receipt(ids.w1, ids.d1, [[p, 1, 400]]);
    const [u] = await available(p);
    const l = await lend({ unitIds: [u.id] });
    const ret = await api('POST', `/api/inventory/lendings/${l.id}/returns`, t.sk, {
      returnedOn: today(), returnedByName: 'KPROOF', warehouseId: ids.w1, notes: null,
      lines: [{ lendingItemId: l.items[0].id, conditionIn: 'Damaged', outcome: 'Lost', note: 'KPROOF فُقد' }],
    }, [201]);
    await api('PUT', `/api/inventory/retirement-requests/${ret.retirementRequestId}/approve`, t.im, { note: 'KPROOF', disposalMethod: null }, [204]);
    return { p, u };
  };

  await s.proof('G1', 'distribution confirmed, product turned lendable since → cancel 400 Product.IsLendable; stock and D7 unchanged', async () => {
    const p = await product('كرسي حمام');
    await w.receipt(ids.w1, ids.d1, [[p, 3, 200]]);
    const d = (await api('POST', '/api/inventory/distributions', t.admin, { familyId: famZ, warehouseId: ids.w1, distributionDate: today(), notes: 'KPROOF LR-FIX-2', source: 'Any', supplierId: null })).id;
    await api('POST', `/api/inventory/distributions/${d}/items`, t.admin, { productId: p, quantity: 2, overrideBatchId: null });
    await api('PUT', `/api/inventory/distributions/${d}/confirm`, t.admin, undefined, [204]);
    await w.lendable(p, true, true);
    eq(w.stock(p, ids.w1), 1, 'stock 1, one unit registered');
    await expectError('PUT', `/api/inventory/distributions/${d}/cancel`, t.admin, { reason: 'KPROOF LR-FIX-2' }, 400, 'Product.IsLendable');
    eq(w.stock(p, ids.w1), 1, 'stock still 1');
    eq(invariantD7(), '', 'D7: 0 rows');
  });

  await s.proof('G2', 'ToSupplier return confirmed, product turned lendable since → cancel 400 Product.IsLendable; D7 holds', async () => {
    const p = await product('مرتبة هوائية');
    await w.receipt(ids.w1, ids.d1, [[p, 3, 200]]);
    const returnId = (await api('POST', '/api/inventory/returns', t.admin, {
      direction: 'ToSupplier', familyId: null, supplierId: ids.d1, warehouseId: ids.w1, returnDate: today(), reason: 'KPROOF LR-FIX-2', sourceDistributionId: null, notes: null,
    })).id;
    await api('POST', `/api/inventory/returns/${returnId}/items`, t.admin, { productId: p, quantity: 2, batchId: null });
    await api('PUT', `/api/inventory/returns/${returnId}/confirm`, t.admin, undefined, [204]);
    await w.lendable(p, true, true);
    eq(w.stock(p, ids.w1), 1, 'stock 1, one unit registered');
    await expectError('PUT', `/api/inventory/returns/${returnId}/cancel`, t.admin, { reason: 'KPROOF LR-FIX-2' }, 400, 'Product.IsLendable');
    eq(w.stock(p, ids.w1), 1, 'stock still 1');
    eq(invariantD7(), '', 'D7: 0 rows');
  });

  await s.proof('G3', 'receipt of 2 + 2 on one batch (lendable) beside another receipt on that batch → cancel 204; stock and units = the other receipt\'s; D7 holds', async () => {
    // Regression, not fail-first: while D7 holds, the per-line and summed checks agree (stock = counted units); the summed,
    // locked check matters only against a concurrent registration - see the run state «LR-FIX-2».
    const p = await product('عكاز ثلاثي');
    await w.lendable(p, true);
    const r = await w.receipt(ids.w1, ids.d1, [[p, 2, 300], [p, 2, 300]]);
    await w.receipt(ids.w1, ids.d1, [[p, 1, 300]]);
    eq(sql1(`select count(*) from inv."Stock" where "ProductId"='${p}' and "WarehouseId"='${ids.w1}'`), '1', 'one batch');
    eq(w.stock(p, ids.w1), 5, 'stock 5');
    await api('PUT', `/api/inventory/receipts/${r}/cancel`, t.admin, { reason: 'KPROOF LR-FIX-2' }, [204]);
    eq(w.stock(p, ids.w1), 1, 'stock 1');
    eq((await available(p)).length, 1, '1 unit Available');
    eq(invariantD7(), '', 'D7: 0 rows');
  });

  await s.proof('G4', '«عُثر عليه» on a unit outside the caller\'s warehouses → 404', async () => {
    const { u } = await lostUnit('مشاية ثنائية');
    const w3 = (await api('POST', '/api/inventory/warehouses', t.admin, {
      code: `KPR-LR3-${w.tag}`, nameAr: `KPROOF-LR مخزن 3 ${w.tag}`, warehouseType: 'Main', address: null, notes: 'KPROOF LR',
    })).id;
    await api('POST', `/api/inventory/warehouses/${w3}/keepers`, t.admin, { employeeId: w.users.sk.id });
    // a Storekeeper keeper of w3 with Retirement.Approve, NOT a keeper of w1 (where the unit was lost)
    const perm = 'Inventory.Retirement.Approve';
    await api('DELETE', `/api/inventory/warehouses/${ids.w1}/keepers/${w.users.sk.id}`, t.admin, undefined, [204]);
    await api('POST', `/api/employees/${w.users.sk.id}/permissions/grant`, t.admin, { permission: perm, reason: 'KPROOF LR-FIX-2', expiresAt: null }, [200, 201, 204]);
    try {
      const sk = await userToken(t.admin, w.users.sk);
      await expectError('POST', `/api/inventory/lendable-units/${u.id}/found`, sk, { warehouseId: w3, condition: 'Good', note: 'KPROOF' }, 404, null);
      eq(sql1(`select "Status" from inv."LendableUnits" where "Id"='${u.id}'`), '5', 'still Retired');
    } finally {
      await api('DELETE', `/api/employees/${w.users.sk.id}/permissions/${perm}`, t.admin, undefined, [200, 204]);
      await api('POST', `/api/inventory/warehouses/${ids.w1}/keepers`, t.admin, { employeeId: w.users.sk.id });
      w.tokens.sk = await userToken(t.admin, w.users.sk);
    }
  });

  await s.proof('G5', '«عُثر عليه» on a lost unit whose product is no longer lendable → 409 LendableUnit.ProductNotLendable; stock unchanged', async () => {
    const { p, u } = await lostUnit('عكاز طبي');
    await w.lendable(p, false);
    eq(sql1(`select "IsLendable" from inv."Products" where "Id"='${p}'`), 'f', 'flag off (no live units)');
    const s0 = w.stock(p, ids.w1);
    await expectError('POST', `/api/inventory/lendable-units/${u.id}/found`, t.im, { warehouseId: ids.w1, condition: 'Good', note: 'KPROOF' }, 409, 'LendableUnit.ProductNotLendable');
    eq(w.stock(p, ids.w1), s0, 'stock unchanged');
  });

  await s.proof('G6', 'a medical lending\'s signed pledge is hidden without Members.Health (household list/file, inventory file, detail)', async () => {
    const line = await api('POST', `/api/families/${famZ}/need-lines`, t.admin, {
      rootId: MEDICAL_ROOT, beneficiaryId: headZ, categoryId: MEDICAL_CAT, description: 'KPROOF كسر', quantity: 1, unit: null, unitCost: 100,
      frequency: 'OneTime', startDate: today(), neededBy: null, providerOrPlace: null, priority: 'Normal', status: 'Open', notes: null,
    }, [200, 201]);
    const p = await product('جبيرة رقبة');
    await w.lendable(p, true);
    await w.receipt(ids.w1, ids.d1, [[p, 1, 400]]);
    const [u] = await available(p);
    const l = await lend({ beneficiaryId: headZ, needLineId: line.lineId, purpose: 'KPROOF كسر في الرقبة', unitIds: [u.id] }, t.admin);
    const att = sql1(`select "Id" from inv."LendingAttachments" where "OwnerId"='${l.id}' and "Kind"=1 and "IsActive"`);
    ok(att, 'the pledge exists');
    // Admin (Health) sees it everywhere
    ok((await api('GET', `/api/families/${famZ}/lendings/attachments`, t.admin)).some((a) => a.attachmentId === att), 'Admin: household list');
    eq((await download(t.admin, `/api/inventory/lending-attachments/${att}`)).status, 200, 'Admin: inventory file');
    // the Beneficiaries-only viewer (no Health)
    const viewer = { id: sql1(`select "Id" from hr."AspNetUsers" where "UserName"='kproof.benviewer'`), userName: 'kproof.benviewer' };
    const vt = await userToken(t.admin, viewer);
    ok(!(await api('GET', `/api/families/${famZ}/lendings/attachments`, vt)).some((a) => a.attachmentId === att), 'viewer: not in the household list');
    eq((await download(vt, `/api/families/${famZ}/lendings/attachments/${att}`)).status, 404, 'viewer: household file 404');
    // the Storekeeper (no Health)
    eq((await download(t.sk, `/api/inventory/lending-attachments/${att}`)).status, 404, 'Storekeeper: inventory file 404');
    const detail = await api('GET', `/api/inventory/lendings/${l.id}`, t.sk);
    ok(!detail.attachments.some((a) => a.id === att), 'Storekeeper: not in the lending detail');
  });

  await s.proof('G7', 'a purpose equal to «غرض محجوب (بيانات صحية)» → 400 on create and update', async () => {
    const e = await expectError('POST', '/api/inventory/lendings', t.sk, lendingBody({ purpose: HIDDEN }), 400, null);
    ok(JSON.stringify(e.errors ?? {}).includes('Purpose'), 'the Purpose field is named');
    const d = await api('POST', '/api/inventory/lendings', t.sk, lendingBody({}), [201]);
    const full = await api('GET', `/api/inventory/lendings/${d.id}`, t.sk);
    const s0 = full.lending;
    await expectError('PUT', `/api/inventory/lendings/${d.id}`, t.sk, {
      familyId: s0.familyId, beneficiaryId: null, needLineId: null, warehouseId: ids.w1, purpose: ` ${HIDDEN} `, periodType: 'Fixed',
      lentOn: null, expectedReturnDate: dayOffset(30), receiverName: 'KPROOF مستلم', receiverNationalId: null, receiverPhone: '01000000001',
      isHistorical: false, notes: null,
    }, 400, null);
    await api('PUT', `/api/inventory/lendings/${d.id}/cancel`, t.sk, { reason: 'KPROOF LR-FIX-2' }, [204]);
  });

  return s.results;
}
