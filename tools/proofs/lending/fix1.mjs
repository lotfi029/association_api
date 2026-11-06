// LR-FIX-1 proofs (the two implementation reviews). Each was first run against the unfixed API (587bda1) and failed there,
// then against the fix - see docs/LENDING-RETIREMENT-RUN-STATE.md «LR-FIX-1». Self-contained: its own products and lendings
// on the shared world (warehouses, donors, households, Storekeeper / InventoryManager). Tagged KPROOF-LR-<tag>.
//   F1  turning «قابل للإعارة» on with an open document → 409 Product.LendableOpenDocuments
//   F2  a Dispatch of a product turned lendable behind the guard → 400 Product.IsLendable (the confirm re-check)
//   F3  receipt cancel that would leave stock below counted units → 409 LendableUnit.ReceiptUnitsInUse; D7 holds
//   F4  a lost line: reject 409, cancel 409 (Retirement.LostLineFinal); approve; «عُثر عليه» → Available, stock +1; again 409
//   F5  two quantity lines of one batch summed → 409 Retirement.InsufficientStock
//   F6  registered units take acquiredOn; a past lending date only for a historical lending
//   F7  «قرض قائم»: units OnLoan, no stock row; return → stock +1; D7 0 rows
//   F8  head change with a deceased head holding lent units → 200 + warning + MemberDiedWithLending event
//   F9  purpose of a lending on a medical need line hidden without Members.Health
//   F10 pledge through the household route for a Beneficiaries-only user
//   F11 dashboard follow-up row calls the household phone
//   F12 page = -1 → 400 (unit history, product history, household events)
import { api, expectError, invariantD7, log, replayMismatches, request, sql1, today, dayOffset } from './lrlib.mjs';
import { eq, familyHead, freshNationalId, ok, suite, userToken } from '../../../scripts/kproof/proofs/lib.mjs';
import { download, uploadPledge } from './upload.mjs';

const MEDICAL_ROOT = '0f1c0205-0000-7000-8000-000001000000'; // «طبي» (sensitive)
const MEDICAL_CAT = '0f1c0205-0000-7000-8000-000001010100'; // «باطنة › علاج»
const WAIT = (ms) => new Promise((r) => setTimeout(r, ms));

export default async function fix1(w) {
  const s = suite('fix1');
  const { ids, tokens: t } = w;
  const product = async (name) => (await api('POST', '/api/inventory/products', t.admin, {
    sku: null, nameAr: `KPROOF-LR ${name} ${w.tag}`, categoryId: sql1(`select "CategoryId" from inv."Products" where "Id"='${ids.blanket}'`),
    unitOfMeasureId: ids.piece, isBatchTracked: false, shelfLifeDays: null, description: null,
  })).id;
  // its own households - the earlier runners deactivate C and restructure A
  const caseType = sql1(`select "Id" from ben."CaseTypes" where "IsActive" order by "CreatedAtUtc" limit 1`);
  const household = async (name, members = []) => (await api('POST', '/api/families', t.admin, {
    family: {
      nameAr: `KPROOF-LR ${name} ${w.tag}`, phone: '01000000000', declaredHouseholdSize: null, address: null, notes: null, caseTypeIds: [caseType],
      priorityId: null, incomeStatusId: null, monthlyIncome: null, incomeSources: null, governorateId: sql1(`select "Id" from ben."Governorates" where "Code"='01'`) || null,
    },
    head: familyHead(`KPROOF-LR ${name} ${w.tag}`),
    beneficiaries: members,
  }, [201])).id;
  const famX = await household('أسرة س', [{ fullNameAr: `KPROOF-LR ابن س ${w.tag}`, relation: 'Son', gender: 'Male', nationalId: freshNationalId('Male') }]);
  const famY = await household('أسرة ص');
  const headX = sql1(`select "Id" from ben."Beneficiaries" where "FamilyId"='${famX}' and "IsHead"`);
  const sonX = sql1(`select "Id" from ben."Beneficiaries" where "FamilyId"='${famX}' and not "IsHead"`);
  const draft = (body, token = t.sk, expected = [201]) => api('POST', '/api/inventory/lendings', token, {
    familyId: famY, beneficiaryId: null, needLineId: null, warehouseId: ids.w1, purpose: 'KPROOF LR-FIX إعارة', periodType: 'Fixed',
    lentOn: null, expectedReturnDate: dayOffset(30), receiverName: 'KPROOF مستلم', receiverNationalId: null, receiverPhone: '01000000001',
    isHistorical: false, notes: null, unitIds: [], ...body,
  }, expected);
  const lend = async (body, unitIds, token = t.sk) => {
    const d = await draft({ ...body, unitIds }, token);
    await uploadPledge(token, d.id);
    await api('PUT', `/api/inventory/lendings/${d.id}/handover`, token, {}, [204]);
    return { ...d, items: (await api('GET', `/api/inventory/lendings/${d.id}`, token)).items };
  };
  const available = async (productId, warehouseId = ids.w1) => (await w.units(productId, warehouseId)).filter((u) => u.status === 'Available');
  const processed = async (type, needle) => {
    for (let i = 0; i < 60; i++) {
      if (sql1(`select 1 from shared.outbox_messages where type like 'Inventory.Contracts.Events.${type}%' and content::text like '%${needle}%' and processed_utc is not null`)) return;
      await WAIT(1000);
    }
    throw new Error(`${type} not processed`);
  };

  // a lendable product with N units in w1 (received after the flag is on - each line a unit)
  const lendableWith = async (name, n) => {
    const p = await product(name);
    await w.lendable(p, true);
    await w.receipt(ids.w1, ids.d1, [[p, n, 500]]);
    return p;
  };

  await s.proof('F1', 'turning «قابل للإعارة» on while a Draft receipt holds the product → 409 Product.LendableOpenDocuments', async () => {
    const p = await product('جهاز تنفس');
    const r = await w.receipt(ids.w1, ids.d1, [[p, 2, 900]], { confirm: false });
    const number = sql1(`select "ReceiptNumber" from inv."StockReceipts" where "Id"='${r}'`);
    const e = await expectError('PUT', `/api/inventory/products/${p}/lendable`, t.admin, { isLendable: true, defaultLoanDays: null, registerExisting: false }, 409, 'Product.LendableOpenDocuments');
    ok((e.detail ?? '').includes(number), `the document number ${number} is named`);
    await api('PUT', `/api/inventory/receipts/${r}/cancel`, t.admin, { reason: 'KPROOF LR-FIX' }, [204]);
    await w.lendable(p, true);
    eq(sql1(`select "IsLendable" from inv."Products" where "Id"='${p}'`), 't', 'flag on once the draft is gone');
  });

  await s.proof('F2', 'a transfer line added before the flag (flag flipped behind the guard) → Dispatch 400 Product.IsLendable', async () => {
    const p = await product('مشاية');
    await w.receipt(ids.w1, ids.d1, [[p, 2, 400]]);
    const tr = (await api('POST', '/api/inventory/transfers', t.admin, { sourceWarehouseId: ids.w1, destinationWarehouseId: ids.w2, notes: 'KPROOF LR-FIX' })).id;
    await api('POST', `/api/inventory/transfers/${tr}/items`, t.admin, { productId: p, quantity: 1 });
    // the toggle refuses while this Draft exists (F1); simulate the race the product lock closes - the flag set directly.
    sql1(`update inv."Products" set "IsLendable" = true where "Id"='${p}' returning 1`);
    try {
      await expectError('PUT', `/api/inventory/transfers/${tr}/dispatch`, t.admin, undefined, 400, 'Product.IsLendable');
    } finally {
      sql1(`update inv."Products" set "IsLendable" = false where "Id"='${p}' returning 1`);
    }
    await api('PUT', `/api/inventory/transfers/${tr}/cancel`, t.admin, { reason: 'KPROOF LR-FIX' }, [204]);
  });

  await s.proof('F3', 'receipt confirmed before the flag, units registered on turning it on → cancelling it → 409; stock and units unchanged', async () => {
    const p = await product('عكاز إبطي');
    const r = await w.receipt(ids.w1, ids.d1, [[p, 3, 300]]);
    const on = await w.lendable(p, true, true);
    eq(on.registeredUnits, 3, '3 units registered from stock');
    await expectError('PUT', `/api/inventory/receipts/${r}/cancel`, t.admin, { reason: 'KPROOF LR-FIX' }, 409, 'LendableUnit.ReceiptUnitsInUse');
    eq(w.stock(p, ids.w1), 3, 'stock still 3');
    eq((await available(p)).length, 3, '3 units still Available');
    eq(invariantD7(), '', 'D7: 0 rows');
  });

  await s.proof('F4', 'lost line: reject 409, cancel 409; approve; «عُثر عليه» → Available in w1, stock +1, Found event; again 409', async () => {
    const p = await lendableWith('عكاز مرفقي', 1);
    const [u] = await available(p);
    const l = await lend({ familyId: ids.famB }, [u.id]);
    const ret = await api('POST', `/api/inventory/lendings/${l.id}/returns`, t.sk, {
      returnedOn: today(), returnedByName: 'KPROOF', warehouseId: ids.w1, notes: null,
      lines: [{ lendingItemId: l.items[0].id, conditionIn: 'Damaged', outcome: 'Lost', note: 'KPROOF فُقد' }],
    }, [201]);
    const rtr = ret.retirementRequestId;
    const detail = await api('GET', `/api/inventory/retirement-requests/${rtr}`, t.im);
    eq(`${detail.request.hasLostLines}/${detail.lines[0].isLost}`, 'true/true', 'the request and its line say lost');
    await expectError('PUT', `/api/inventory/retirement-requests/${rtr}/reject`, t.im, { note: 'KPROOF' }, 409, 'Retirement.LostLineFinal');
    await expectError('PUT', `/api/inventory/retirement-requests/${rtr}/cancel`, t.sk, undefined, 409, 'Retirement.LostLineFinal');
    await api('PUT', `/api/inventory/retirement-requests/${rtr}/approve`, t.im, { note: 'KPROOF', disposalMethod: null }, [204]);
    const s0 = w.stock(p, ids.w1);
    await api('POST', `/api/inventory/lendable-units/${u.id}/found`, t.im, { warehouseId: ids.w1, condition: 'Good', note: 'KPROOF وُجد لدى الجيران' }, [204]);
    const after = await api('GET', `/api/inventory/lendable-units/${u.id}`, t.sk);
    eq(`${after.unit.status}/${after.unit.warehouseId}`, `Available/${ids.w1}`, 'Available in w1');
    eq(w.stock(p, ids.w1), s0 + 1, 'stock +1');
    eq(sql1(`select count(*) from inv."LendableUnitEvents" where "UnitId"='${u.id}' and "EventType"=18`), '1', 'one Found event');
    await expectError('POST', `/api/inventory/lendable-units/${u.id}/found`, t.im, { warehouseId: ids.w1, condition: 'Good', note: 'x' }, 409, 'LendableUnit.NotLost');
    await processed('LentUnitFound', u.id);
    eq(sql1(`select count(*) from ben."FamilyEvents" where "FamilyId"='${ids.famB}' and "Kind"=14 and "Payload"::text like '%${u.id}%'`), '1', 'household timeline «عُثر على»');
    eq(invariantD7(), '', 'D7: 0 rows');
    eq(replayMismatches(), '', 'history replay: 0 rows');
  });

  await s.proof('F5', 'retirement: two quantity lines of one batch (3 + 3 of 5) → 409 Retirement.InsufficientStock', async () => {
    const p = await product('بطانية صوف');
    await w.receipt(ids.w1, ids.d1, [[p, 5, 50]]);
    const batch = sql1(`select "BatchId" from inv."Stock" where "ProductId"='${p}' and "WarehouseId"='${ids.w1}'`);
    await expectError('POST', '/api/inventory/retirement-requests', t.sk, {
      warehouseId: ids.w1, reason: 'Damaged', details: 'KPROOF', disposalMethod: null, unitIds: [],
      lines: [{ productId: p, batchId: batch, quantity: 3 }, { productId: p, batchId: batch, quantity: 3 }],
    }, 409, 'Retirement.InsufficientStock');
  });

  await s.proof('F6', 'register with acquiredOn 20 days ago; non-historical past lentOn → 400; historical at that date → handed over', async () => {
    const p = await product('كرسي حمام');
    await w.receipt(ids.w1, ids.d1, [[p, 2, 700]]);
    const batch = sql1(`select "BatchId" from inv."Stock" where "ProductId"='${p}' and "WarehouseId"='${ids.w1}'`);
    const acquired = dayOffset(-20);
    const reg = await api('POST', '/api/inventory/lendable-units/register', t.sk, {
      productId: p, warehouseId: ids.w1, batchId: batch, count: 2, condition: 'Good', serialNumbers: null, notes: 'KPROOF', acquiredOn: acquired,
    });
    eq(sql1(`select "AcquiredOn"::text from inv."LendableUnits" where "Id"='${reg.ids[0]}'`), acquired, 'AcquiredOn = the given date');
    await w.lendable(p, true);
    const plain = await draft({ lentOn: dayOffset(-5), expectedReturnDate: dayOffset(25), unitIds: [reg.ids[0]] });
    await uploadPledge(t.sk, plain.id);
    await expectError('PUT', `/api/inventory/lendings/${plain.id}/handover`, t.sk, { lentOn: dayOffset(-5) }, 400, 'Lending.InvalidLentOn');
    const hist = await draft({ isHistorical: true, lentOn: acquired, periodType: 'Open', expectedReturnDate: null, unitIds: [reg.ids[1]] }, t.im);
    await api('PUT', `/api/inventory/lendings/${hist.id}/handover`, t.im, {}, [204]);
    eq(sql1(`select "LentOn"::text from inv."Lendings" where "Id"='${hist.id}'`), acquired, 'historical lending dated back');
  });

  await s.proof('F7', '«قرض قائم»: 2 units OnLoan, no stock row, no ledger row; return 1 → stock +1; D7 0 rows', async () => {
    const p = await product('سرير هوائي');
    await w.lendable(p, true);
    const lentOn = dayOffset(-200);
    const res = await api('POST', '/api/inventory/lendings/opening', t.im, {
      familyId: famY, beneficiaryId: null, needLineId: null, warehouseId: ids.w1, productId: p, supplierId: ids.d2, count: 2, serialNumbers: null,
      condition: 'Fair', unitValue: 1200, purpose: 'KPROOF قرض قائم', periodType: 'Open', lentOn, expectedReturnDate: null,
      receiverName: 'KPROOF مستلم قديم', receiverNationalId: null, receiverPhone: null, notes: null,
    }, [201]);
    const det = await api('GET', `/api/inventory/lendings/${res.id}`, t.sk);
    eq(`${det.lending.status}/${det.lending.isOpening}/${det.lending.lentOn}`, `Active/true/${lentOn}`, 'Active opening loan at the past date');
    eq(sql1(`select count(*) from inv."LendableUnits" where "ProductId"='${p}' and "Status"=2 and "WarehouseId" is null`), '2', '2 units OnLoan');
    eq(sql1(`select count(*) from inv."Stock" where "ProductId"='${p}'`), '0', 'no stock row');
    eq(sql1(`select count(*) from inv."StockTransactions" where "ProductId"='${p}'`), '0', 'no ledger row');
    await expectError('POST', '/api/inventory/lendings/opening', t.sk, { familyId: famY, warehouseId: ids.w1, productId: p, count: 1, condition: 'Good', purpose: 'x', periodType: 'Open', lentOn: today(), receiverName: 'x' }, 403);
    await api('POST', `/api/inventory/lendings/${res.id}/returns`, t.sk, {
      returnedOn: today(), returnedByName: 'KPROOF', warehouseId: ids.w1, notes: null,
      lines: [{ lendingItemId: det.items[0].id, conditionIn: 'Fair', outcome: 'ToStock', note: null }],
    }, [201]);
    eq(w.stock(p, ids.w1), 1, 'stock +1 on return');
    eq(invariantD7(), '', 'D7: 0 rows');
    eq(replayMismatches(), '', 'history replay: 0 rows');
    w.openingLending = res.id;
  });

  await s.proof('F8', 'head change, old head Deceased while holding a lent unit → 200 + warning + MemberDiedWithLending', async () => {
    const p = await lendableWith('عكاز رباعي', 1);
    const [u] = await available(p);
    await lend({ familyId: famX, beneficiaryId: headX }, [u.id]);
    const before = Number(sql1(`select count(*) from ben."FamilyEvents" where "FamilyId"='${famX}' and "Kind"=12`));
    const r = await request('POST', `/api/families/${famX}/head`, {
      token: t.admin,
      body: { newHeadMemberId: sonX, oldHeadStatus: 'Deceased', reasonKind: 'Death', reasonText: 'KPROOF وفاة العائل', relations: [{ beneficiaryId: headX, relation: 'Father', relationOther: null }], updateFamilyName: false, statusDate: today() },
    });
    eq(r.status, 200, `head change -> ${r.status} ${r.data?.title ?? ''} ${r.data?.detail ?? ''}`);
    ok((r.data?.warnings ?? []).some((x) => x.includes('عهدة')), 'a lending warning');
    eq(Number(sql1(`select count(*) from ben."FamilyEvents" where "FamilyId"='${famX}' and "Kind"=12`)), before + 1, 'one MemberDiedWithLending row');
  });

  await s.proof('F9', 'a lending on a medical need line: purpose hidden without Members.Health (list, detail, household items)', async () => {
    const headB = sql1(`select "Id" from ben."Beneficiaries" where "FamilyId"='${ids.famB}' order by "CreatedAtUtc" limit 1`);
    const line = await api('POST', `/api/families/${ids.famB}/need-lines`, t.admin, {
      rootId: MEDICAL_ROOT, beneficiaryId: headB, categoryId: MEDICAL_CAT, description: 'KPROOF كسر', quantity: 1, unit: null, unitCost: 100,
      frequency: 'OneTime', startDate: today(), neededBy: null, providerOrPlace: null, priority: 'Normal', status: 'Open', notes: null,
    }, [200, 201]);
    const p = await lendableWith('جبيرة', 1);
    const [u] = await available(p);
    const purpose = 'KPROOF كسر في الساق اليسرى';
    const l = await lend({ familyId: ids.famB, beneficiaryId: headB, needLineId: line.lineId, purpose }, [u.id], t.admin);
    eq((await api('GET', `/api/inventory/lendings/${l.id}`, t.admin)).lending.purpose, purpose, 'Admin (Health) reads it');
    const hidden = 'غرض محجوب (بيانات صحية)';
    eq((await api('GET', `/api/inventory/lendings/${l.id}`, t.sk)).lending.purpose, hidden, 'Storekeeper detail hidden');
    eq((await api('GET', `/api/inventory/lendings?familyId=${ids.famB}&page=0&pageSize=50`, t.sk)).find((x) => x.id === l.id).purpose, hidden, 'list hidden');
    const items = await api('GET', `/api/families/${ids.famB}/lendings?state=open&page=0&pageSize=200`, t.sk);
    eq(items.find((x) => x.lendingId === l.id).purpose, hidden, 'household items hidden');
  });

  await s.proof('F10', 'a Beneficiaries-only user downloads a signed pledge through the household route (200 %PDF); the inventory route 403', async () => {
    const viewer = { id: sql1(`select "Id" from hr."AspNetUsers" where "UserName"='kproof.benviewer'`), userName: 'kproof.benviewer' };
    ok(viewer.id, 'kproof.benviewer exists (tools/proofs/lending/benviewer.mjs)');
    const vt = await userToken(t.admin, viewer);
    const pledges = await api('GET', `/api/families/${ids.famB}/lendings/attachments`, vt);
    ok(pledges.length > 0, 'household has a pledge');
    const f = await download(vt, `/api/families/${ids.famB}/lendings/attachments/${pledges[0].attachmentId}`);
    eq(`${f.status}/${f.body.subarray(0, 4)}`, '200/%PDF', 'household route');
    eq((await download(vt, `/api/inventory/lending-attachments/${pledges[0].attachmentId}`)).status, 403, 'inventory route still 403');
    eq((await download(vt, `/api/families/${ids.famC}/lendings/attachments/${pledges[0].attachmentId}`)).status, 404, 'another household → 404');
  });

  await s.proof('F11', 'dashboard follow-up row (Open loan > 180 days) calls the household phone', async () => {
    const dash = await api('GET', `/api/inventory/lendings/dashboard?warehouseId=${ids.w1}`, t.sk);
    const row = dash.openFollowUpList.find((r) => r.lendingId === w.openingLending);
    ok(row, 'the opening loan is listed for follow-up');
    eq(`${row.familyPhone}/${row.contactPhone}`, '01000000000/01000000000', 'household phone first');
  });

  await s.proof('F12', 'page = -1 → 400 on unit history, product history and household events', async () => {
    const unit = sql1(`select "Id" from inv."LendableUnits" where "ProductId" in (select "Id" from inv."Products" where "NameAr" like '%${w.tag}%') limit 1`);
    await expectError('GET', `/api/inventory/lendable-units/${unit}/history?page=-1`, t.sk, undefined, 400);
    await expectError('GET', `/api/inventory/lendings/products/${ids.wheelchair}/history?page=-1`, t.sk, undefined, 400);
    await expectError('GET', `/api/families/${famY}/lendings/events?page=-1`, t.sk, undefined, 400);
    log('  every negative page is a 400 now (was 500)');
  });

  return s.results;
}
