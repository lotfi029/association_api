// INV3 P3 proofs, part 2 - the plan's remaining P3 failures: rice 23 kg (4.6 bags), approval, stock changed, concurrency,
// scope, lending items in documents, and the C2/C3 events (VendorReceiptConfirmed → Finance draft, PurchaseOrderReceived).
import { api, sql1, eq, ok, suite, log, roleUser, userToken, waitFor } from '../proofs/lib.mjs';
import { grantPermission } from '../proofs/finlib.mjs';
import { conversion, expectError, families, group, plainItem, supplier, tag, unit } from './inv3lib.mjs';

const R = { ob: 'opening-balances', pr: 'purchase-receipts', si: 'stock-issues', st: 'stock-transfers', sa: 'stock-adjustments' };
const doc = (k, id = '') => `/api/inventory/${R[k]}${id ? `/${id}` : ''}`;
const line = (itemId, qty, extra = {}) => ({
  itemId, uomId: null, qty, rate: null, countedQty: null, returnAgainstLineId: null, purchaseOrderLineId: null,
  serialNumbers: null, autoNumber: false, unitIds: null, notes: null, ...extra,
});
const today = () => sql1(`select (now() at time zone 'Africa/Cairo')::date`);
const header = (h) => ({
  postingDate: today(), sourceWarehouseId: null, targetWarehouseId: null, receiptKind: null, supplierId: null, issueTo: null,
  familyId: null, beneficiaryId: null, purchaseOrderId: null, reason: null, referenceNumber: null, notes: 'KPROOF INV3', ...h,
});
const qty = (item, wh) => sql1(`select coalesce((select "ActualQty"::numeric(18,3)::text from inv."StockBalances" where "ItemId"='${item}' and "WarehouseId"='${wh}'), '0')`);

export default async function docs(admin) {
  const s = suite('inv3-docs');
  const t = tag();
  const piece = await unit(admin, 'قطعة', 'pc', false);
  const bag = await unit(admin, 'شيكارة', 'bag', false);
  const kg = await unit(admin, 'كيلو', 'kg', true);
  const food = await group(admin, 'مواد غذائية');
  const wh = async (code, name) => (await api('POST', '/api/inventory/warehouses', admin, { code: `${code}-${t}`, nameAr: `${name} ${t}`, warehouseType: 'Main', categoryId: '0193a000-0000-7000-8000-00000000c001', address: null, notes: 'KPROOF INV3' })).id;
  const main = await wh('KP3D-M', 'KPROOF مخزن رئيسي');
  const storeA = await wh('KP3D-A', 'KPROOF مخزن أ');
  await api('PUT', `/api/inventory/warehouses/${storeA}/require-receiving`, admin, { requireReceiving: true });
  const donor = await supplier(admin, false);
  const vendor = await supplier(admin, true);
  const [family] = await families(admin, 1);
  const submit = async (k, h, lines, token = admin) => {
    const c = await api('POST', doc(k), token, { header: header(h), lines });
    await api('POST', `${doc(k, c.id)}/submit`, token, {});
    return c;
  };
  const oil = await plainItem(admin, `KPROOF زيت ${t}`, food, piece, `KP3D-OIL-${t}`);
  await submit('ob', { targetWarehouseId: main }, [line(oil, 50, { rate: 10 })]);

  await s.proof('P3.10', 'Uom.FractionNotAllowed: SI of 23 kg of a 5 kg bag item (= 4.6 bags)', async () => {
    const rice = await plainItem(admin, `KPROOF أرز 5 كجم ${t}`, food, bag, `KP3D-RICE-${t}`);
    await api('POST', `/api/inventory/items/${rice}/uoms`, admin, { uomId: kg, factor: 0.2 });
    await submit('ob', { targetWarehouseId: main }, [line(rice, 10, { rate: 100 })]);
    const si = await api('POST', doc('si'), admin, { header: header({ sourceWarehouseId: main, issueTo: 'Internal', reason: 'KPROOF' }), lines: [line(rice, 23, { uomId: kg })] });
    const d = await api('GET', doc('si', si.id), admin);
    log(`  line: 23 kg × factor ${d.lines[0].conversionFactor} = ${d.lines[0].stockQty} bags`);
    eq(String(d.lines[0].stockQty), '4.6', 'stock qty');
    await expectError('POST', `${doc('si', si.id)}/submit`, admin, {}, 400, 'Uom.FractionNotAllowed');
    // 25 kg = 5 bags is whole and goes through.
    await api('PUT', `${doc('si', si.id)}/lines`, admin, { lines: [line(rice, 25, { uomId: kg })] });
    await api('POST', `${doc('si', si.id)}/submit`, admin, {});
    log(`  25 kg submitted; psql rice in Main: ${qty(rice, main)} bags`);
    eq(qty(rice, main), '5.000', 'rice left');
  });

  const sk = roleUser('Storekeeper');
  for (const p of ['Inventory.StockCounts.View', 'Inventory.StockCounts.Create', 'Inventory.StockCounts.Submit']) await grantPermission(admin, sk, p);
  const skToken = await userToken(admin, sk);

  // association_docs#250: the approval limit left with the approvals (NOAPP), and its setting answers 404 (P5.8). What stays: whoever
  // may finish a count finishes it, whatever its value, and a balance that moved since the draft stops it.
  await s.proof('P3.11', 'a count: Adjustment.StockChanged after a move; loaded again, its creator finishes it, with no limit on its value', async () => {
    const sa = await api('POST', doc('sa'), skToken, { header: header({ targetWarehouseId: main, reason: 'KPROOF' }), lines: [] });
    await api('POST', `${doc('sa', sa.id)}/load-lines`, skToken, { groupId: null, itemIds: [oil] });
    await api('PUT', `${doc('sa', sa.id)}/lines`, skToken, { lines: [line(oil, 0, { countedQty: 40 })] }); // −10 × 10 = 100
    await submit('si', { sourceWarehouseId: main, issueTo: 'Internal', reason: 'KPROOF' }, [line(oil, 1)]);
    await expectError('POST', `${doc('sa', sa.id)}/submit`, skToken, {}, 409, 'Adjustment.StockChanged');
    await api('POST', `${doc('sa', sa.id)}/load-lines`, skToken, { groupId: null, itemIds: [oil] });
    await api('PUT', `${doc('sa', sa.id)}/lines`, skToken, { lines: [line(oil, 0, { countedQty: 40 })] });
    await api('POST', `${doc('sa', sa.id)}/submit`, skToken, {});
    log(`  its creator submitted after reload; psql oil in Main: ${qty(oil, main)}`);
    eq(qty(oil, main), '40.000', 'oil after the adjustment');
  });

  await s.proof('P3.12', 'concurrency: two parallel SIs for the last unit - exactly one succeeds, balance never < 0', async () => {
    const one = await plainItem(admin, `KPROOF قطعة أخيرة ${t}`, food, piece, `KP3D-LAST-${t}`);
    await submit('ob', { targetWarehouseId: main }, [line(one, 1, { rate: 5 })]);
    const a = await api('POST', doc('si'), admin, { header: header({ sourceWarehouseId: main, issueTo: 'Internal', reason: 'KPROOF' }), lines: [line(one, 1)] });
    const b = await api('POST', doc('si'), admin, { header: header({ sourceWarehouseId: main, issueTo: 'Internal', reason: 'KPROOF' }), lines: [line(one, 1)] });
    const res = await Promise.all([a, b].map((d) => fetch(`${process.env.AMS_API_URL ?? 'http://localhost:5280'}${doc('si', d.id)}/submit`, {
      method: 'POST', headers: { Authorization: `Bearer ${admin}`, 'Content-Type': 'application/json' }, body: '{}',
    }).then(async (r) => `${r.status} ${r.status === 200 ? '' : (await r.json()).title}`)));
    log(`  parallel submits: ${res.join(' | ')}; psql: ${qty(one, main)}`);
    eq(res.filter((r) => r.startsWith('200')).length, 1, 'exactly one succeeds');
    ok(res.some((r) => r.includes('Stock.Insufficient')), 'the other is Stock.Insufficient');
    eq(qty(one, main), '0.000', 'balance');
  });

  await s.proof('P3.13', 'scope: a keeper of Main gets 404 on a store-A document and 404 receiving into store A', async () => {
    const own = await plainItem(admin, `KPROOF نطاق ${t}`, food, piece, `KP3D-SCOPE-${t}`);
    await submit('ob', { targetWarehouseId: main }, [line(own, 5, { rate: 1 })]);
    // a PR in store A (the keeper holds StockEntries.View, so the route lets them in and the scope answers)
    const prA = await api('POST', doc('pr'), admin, { header: header({ targetWarehouseId: storeA, receiptKind: 'Donation', supplierId: donor }), lines: [line(own, 1, { rate: 1 })] });
    await expectError('GET', doc('pr', prA.id), skToken, undefined, 404, 'Doc.NotFound');
    const st = await api('POST', doc('st'), skToken, { header: header({ sourceWarehouseId: main, targetWarehouseId: storeA }), lines: [line(own, 2)] });
    await api('POST', `${doc('st', st.id)}/dispatch`, skToken, {});
    const d = await api('GET', doc('st', st.id), admin);
    await expectError('POST', `${doc('st', st.id)}/receive`, skToken, { lines: [{ lineId: d.lines[0].id, receivedQty: 2 }], shortfallReason: null }, 404, 'Doc.NotFound');
    await api('POST', `${doc('st', st.id)}/receive`, admin, { lines: [{ lineId: d.lines[0].id, receivedQty: 2 }], shortfallReason: null });
    log(`  admin received; psql Main ${qty(own, main)}, store A ${qty(own, storeA)}`);
    eq(qty(own, storeA), '2.000', 'store A');
  });

  await s.proof('P3.14', 'lending items in documents: PR with 3 serials, SI refused, ST with a picked unit, PR cancel after a loan', async () => {
    const chair = await plainItem(admin, `KPROOF كرسي متحرك ${t}`, food, piece, `KP3D-WC-${t}`);
    await api('PUT', `/api/inventory/items/${chair}/lendable`, admin, { isLendable: true, defaultLoanDays: 90 });
    const pr = await submit('pr', { targetWarehouseId: main, receiptKind: 'Donation', supplierId: donor }, [line(chair, 3, { rate: 1500, serialNumbers: [`SN-${t}-1`, `SN-${t}-2`, `SN-${t}-3`] })]);
    const units = sql1(`select count(*) || ' ' || string_agg(distinct "Status"::text, ',') from inv."LendableUnits" where "ItemId"='${chair}'`);
    log(`  ${pr.number}: psql units ${units} (1 = Available), balance ${qty(chair, main)}`);
    eq(units, '3 1', '3 Available units');
    eq(qty(chair, main), '3.000', 'balance +3');
    await expectError('POST', doc('si'), admin, { header: header({ sourceWarehouseId: main, issueTo: 'Internal', reason: 'KPROOF' }), lines: [line(chair, 1)] }, 400, 'Issue.ItemIsLendable')
      .catch(async () => {
        const si = await api('POST', doc('si'), admin, { header: header({ sourceWarehouseId: main, issueTo: 'Internal', reason: 'KPROOF' }), lines: [line(chair, 1)] });
        await expectError('POST', `${doc('si', si.id)}/submit`, admin, {}, 400, 'Issue.ItemIsLendable');
      });
    const pick = sql1(`select "Id" from inv."LendableUnits" where "ItemId"='${chair}' order by "UnitNumber" limit 1`);
    const store = await wh('KP3D-B', 'KPROOF مخزن ب');
    const st = await submit('st', { sourceWarehouseId: main, targetWarehouseId: store }, [line(chair, 1, { unitIds: [pick] })]);
    // association_docs#240: the printed sheet of a transfer names the serial numbers of the devices it moved.
    const serial = sql1(`select "SerialNumber" from inv."LendableUnits" where "Id"='${pick}'`);
    eq(JSON.stringify((await api('GET', doc('st', st.id), admin)).lines[0].unitSerials), JSON.stringify([serial]), 'the serial numbers of the moved devices');
    eq((await api('GET', doc('pr', pr.id), admin)).lines[0].unitSerials ?? null, null, 'a receipt has its own in serialNumbers');
    const moved = sql1(`select "WarehouseId" = '${store}' from inv."LendableUnits" where "Id"='${pick}'`);
    log(`  ST moved unit ${pick}: in store B = ${moved}; balances Main ${qty(chair, main)}, B ${qty(chair, store)}`);
    eq(moved, 't', 'unit moved');
    eq(`${qty(chair, main)}/${qty(chair, store)}`, '2.000/1.000', 'balances follow the unit');
    // Lend one of the remaining units (the P4 rules are proved there): a unit no longer Available locks the PR.
    const other = sql1(`select "Id" from inv."LendableUnits" where "ItemId"='${chair}' and "WarehouseId"='${main}' order by "UnitNumber" limit 1`);
    const lending = await api('POST', '/api/inventory/lendings', admin, {
      familyId: family, beneficiaryId: null, warehouseId: main, purpose: 'KPROOF', periodType: 'Open', lentOn: null,
      expectedReturnDate: null, receiverName: 'KPROOF', receiverNationalId: null, receiverPhone: null, isHistorical: false, notes: null, unitIds: [other],
    });
    // The pledge setting is put back as it was: left on, it turns every later hand-over of this database into a draft
    // (the needs proofs then fail at their lending steps).
    const pledgeWas = (await api('GET', '/api/inventory/settings', admin)).find((x) => x.key === 'Lending.PledgeRequired').value;
    await api('PUT', '/api/inventory/settings/Lending.PledgeRequired', admin, { value: 'false' }, [200, 204]);
    try { await api('PUT', `/api/inventory/lendings/${lending.id}/handover`, admin, { lentOn: null }); }
    finally { await api('PUT', '/api/inventory/settings/Lending.PledgeRequired', admin, { value: pledgeWas }, [200, 204]); }
    log(`  lending ${lending.number} handed over; unit status ${sql1(`select "Status" from inv."LendableUnits" where "Id"='${other}'`)} (2 = OnLoan); Main ${qty(chair, main)}`);
    eq(qty(chair, main), '1.000', 'hand-over −1');
    await expectError('POST', `${doc('pr', pr.id)}/cancel`, admin, { reason: 'KPROOF' }, 409, 'Receipt.UnitsInUse');
  });

  await s.proof('P3.15', 'C2/C3: a Purchase PR against a PO publishes VendorReceiptConfirmed (Finance draft) and PurchaseOrderReceived', async () => {
    const tea = await plainItem(admin, `KPROOF شاي ${t}`, food, piece, `KP3D-TEA-${t}`);
    const po = (await api('POST', '/api/inventory/purchase-orders', admin, { warehouseId: main, supplierId: vendor, notes: 'KPROOF' })).id;
    const poLine = (await api('POST', `/api/inventory/purchase-orders/${po}/lines`, admin, { purchaseOrderId: po, productId: tea, quantity: 10, notes: null })).id;
    await api('PUT', `/api/inventory/purchase-orders/${po}/send`, admin, {}, [200, 204]);
    const pr = await submit('pr', { targetWarehouseId: main, receiptKind: 'Purchase', supplierId: vendor, purchaseOrderId: po },
      [line(tea, 10, { rate: 7.5, purchaseOrderLineId: poLine })]);
    const outbox = sql1(`select string_agg(split_part(type, ',', 1), ' | ' order by occurred_utc) from shared.outbox_messages where content::text like '%${pr.id}%' or content::text like '%${po}%'`);
    log(`  outbox for ${pr.number}: ${outbox}`);
    ok(outbox.includes('VendorReceiptConfirmed'), 'VendorReceiptConfirmed');
    ok(outbox.includes('PurchaseOrderReceived'), 'PurchaseOrderReceived');
    const draft = await waitFor(() => sql1(`select "Number" || ' ' || "Status" || ' ' || coalesce("Amount"::numeric(18,2)::text, '-') from fin."FinancialTransactions" where "SourceReceiptId"='${pr.id}'`), 'Finance draft');
    log(`  Finance draft: ${draft}`);
    ok(draft.includes('75.00'), 'amount 10 × 7.50');
    eq(sql1(`select "ReceivedQuantity"::numeric(18,3) || ' ' || (select "Status" from inv."PurchaseOrders" where "Id"='${po}') from inv."PurchaseOrderLines" where "Id"='${poLine}'`), '10.000 4', 'PO line received, PO Received (4)');
  });

  return s.results;
}
