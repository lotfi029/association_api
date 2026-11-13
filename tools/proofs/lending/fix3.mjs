// LR-FIX-3 proofs (the final pre-release review). Each was first run against the LR-FIX-2 API (fc9dadf) and failed there,
// then against the fix - see docs/LENDING-RETIREMENT-RUN-STATE.md «LR-FIX-3». Tagged KPROOF-LR-<tag>.
//   H1  a Pending retirement request with a quantity line blocks turning the product lendable (409, the number named)
//   H2  approving such a request after the flag turned on (behind the guard) → 400 Product.IsLendable; stock unchanged
//   H3  a confirmed return from a household, product turned lendable since → cancel 400 Product.IsLendable; D7 holds
//   H4  a Draft lending on a medical need line: the line can't be deleted (RVF H5) and the purpose stays hidden without Health
import { api, expectError, invariantD7, sql1, today, dayOffset } from './lrlib.mjs';
import { eq, familyHead, ok, suite } from '../../../scripts/kproof/proofs/lib.mjs';

const MEDICAL_ROOT = '0f1c0205-0000-7000-8000-000001000000'; // «طبي» (sensitive)
const MEDICAL_CAT = '0f1c0205-0000-7000-8000-000001010100'; // «باطنة › علاج»
const HIDDEN = 'غرض محجوب (بيانات صحية)';

export default async function fix3(w) {
  const s = suite('fix3');
  const { ids, tokens: t } = w;
  const product = async (name) => (await api('POST', '/api/inventory/products', t.admin, {
    sku: null, nameAr: `KPROOF-LR ${name} ${w.tag}`, categoryId: sql1(`select "CategoryId" from inv."Products" where "Id"='${ids.blanket}'`),
    unitOfMeasureId: ids.piece, isBatchTracked: false, shelfLifeDays: null, description: null,
  })).id;
  const caseType = sql1(`select "Id" from ben."CaseTypes" where "IsActive" order by "CreatedAtUtc" limit 1`);
  const famZ = (await api('POST', '/api/families', t.admin, {
    family: {
      nameAr: `KPROOF-LR أسرة ف ${w.tag}`, phone: '01000000000', declaredHouseholdSize: null, address: null, notes: null, caseTypeIds: [caseType],
      priorityId: null, incomeStatusId: null, monthlyIncome: null, incomeSources: null, governorateId: sql1(`select "Id" from ben."Governorates" where "Code"='01'`) || null,
    },
    head: familyHead(`KPROOF-LR أسرة ف ${w.tag}`),
    beneficiaries: [],
  }, [201])).id;
  const headZ = sql1(`select "Id" from ben."Beneficiaries" where "FamilyId"='${famZ}' and "IsHead"`);
  const batchOf = (p) => sql1(`select "BatchId" from inv."Stock" where "ProductId"='${p}' and "WarehouseId"='${ids.w1}'`);
  const quantityRequest = (p, quantity) => api('POST', '/api/inventory/retirement-requests', t.sk, {
    warehouseId: ids.w1, reason: 'Damaged', details: 'KPROOF LR-FIX-3', disposalMethod: null, unitIds: [],
    lines: [{ productId: p, batchId: batchOf(p), quantity }],
  });

  await s.proof('H1', 'a Pending quantity retirement request blocks turning the product lendable → 409 naming the request', async () => {
    const p = await product('كرسي حمام قديم');
    await w.receipt(ids.w1, ids.d1, [[p, 3, 200]]);
    const r = await quantityRequest(p, 2);
    const number = sql1(`select "Number" from inv."RetirementRequests" where "Id"='${r.id ?? r}'`);
    const e = await expectError('PUT', `/api/inventory/products/${p}/lendable`, t.admin, { isLendable: true, defaultLoanDays: null, registerExisting: true }, 409, 'Product.LendableOpenDocuments');
    ok((e.detail ?? '').includes(number), `the request number ${number} is named`);
    await api('PUT', `/api/inventory/retirement-requests/${r.id ?? r}/cancel`, t.sk, undefined, [204]);
  });

  await s.proof('H2', 'a quantity request approved after the flag turned on (behind the guard) → 400 Product.IsLendable; stock unchanged', async () => {
    const p = await product('مشاية قديمة');
    await w.receipt(ids.w1, ids.d1, [[p, 3, 200]]);
    const r = await quantityRequest(p, 2);
    // the toggle refuses while the request is pending (H1); simulate the race the product lock closes.
    sql1(`update inv."Products" set "IsLendable" = true where "Id"='${p}' returning 1`);
    try {
      await expectError('PUT', `/api/inventory/retirement-requests/${r.id ?? r}/approve`, t.im, { note: 'KPROOF', disposalMethod: null }, 400, 'Product.IsLendable');
      eq(w.stock(p, ids.w1), 3, 'stock still 3');
    } finally {
      sql1(`update inv."Products" set "IsLendable" = false where "Id"='${p}' returning 1`);
    }
    await api('PUT', `/api/inventory/retirement-requests/${r.id ?? r}/cancel`, t.sk, undefined, [204]);
  });

  await s.proof('H3', 'a household return confirmed, product turned lendable since → cancel 400 Product.IsLendable; D7 holds', async () => {
    const p = await product('سرير أطفال');
    await w.receipt(ids.w1, ids.d1, [[p, 3, 200]]);
    const d = await w.entry({ entryType: 'Issue', purpose: 'Family', sourceWarehouseId: ids.w1, familyId: famZ, stockSource: 'Any' }, [{ productId: p, quantity: 2 }]);
    const returnId = await w.entry({ entryType: 'Receipt', purpose: 'FamilyReturn', targetWarehouseId: ids.w1, familyId: famZ, sourceEntryId: d, reason: 'KPROOF LR-FIX-3' }, [{ productId: p, quantity: 2 }]);
    await w.lendable(p, true, true);
    eq(w.stock(p, ids.w1), 3, 'stock 3, three units registered');
    await expectError('POST', `/api/inventory/stock-entries/${returnId}/cancel`, t.admin, { reason: 'KPROOF LR-FIX-3' }, 400, 'Product.IsLendable');
    eq(w.stock(p, ids.w1), 3, 'stock still 3');
    eq(invariantD7(), '', 'D7: 0 rows');
  });

  await s.proof('H4', 'a Draft lending on a medical need line: the line can\'t be deleted (RVF H5), the purpose stays hidden without Health', async () => {
    const line = await api('POST', `/api/families/${famZ}/need-lines`, t.admin, {
      rootId: MEDICAL_ROOT, beneficiaryId: headZ, categoryId: MEDICAL_CAT, description: 'KPROOF ربو', quantity: 1, unit: null, unitCost: 100,
      frequency: 'OneTime', startDate: today(), neededBy: null, providerOrPlace: null, priority: 'Normal', status: 'Open', notes: null,
    }, [200, 201]);
    const purpose = 'KPROOF جهاز استنشاق للربو';
    const d = await api('POST', '/api/inventory/lendings', t.admin, {
      familyId: famZ, beneficiaryId: headZ, needLineId: line.lineId, warehouseId: ids.w1, purpose, periodType: 'Fixed',
      lentOn: null, expectedReturnDate: dayOffset(30), receiverName: 'KPROOF مستلم', receiverNationalId: null, receiverPhone: '01000000001',
      isHistorical: false, notes: null, unitIds: [],
    }, [201]);
    eq((await api('GET', `/api/inventory/lendings/${d.id}`, t.sk)).lending.purpose, HIDDEN, 'hidden while the line exists');
    // RVF (H5): a line a lending names can no longer be deleted; the fail-closed reading below still guards a line deleted
    // before RVF (dev holds three such lendings - tools/proofs/need-line-orphans.sql).
    await expectError('DELETE', `/api/need-lines/${line.lineId}`, t.admin, undefined, 409, 'NeedLine.Linked');
    eq(sql1(`select count(*) from ben."NeedLines" where "Id"='${line.lineId}'`), '1', 'the line is kept');
    eq((await api('GET', `/api/inventory/lendings/${d.id}`, t.sk)).lending.purpose, HIDDEN, 'still hidden');
    eq((await api('GET', `/api/inventory/lendings/${d.id}`, t.admin)).lending.purpose, purpose, 'Admin (Health) still reads it');
    await api('PUT', `/api/inventory/lendings/${d.id}/cancel`, t.admin, { reason: 'KPROOF LR-FIX-3' }, [204]);
  });

  return s.results;
}
