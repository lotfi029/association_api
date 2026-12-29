// association_docs#239 proofs - what corrects the stock after the fact: a count, a return, a cancelled document and its copy.
// The preview of what is only typed answers a count with the balance of every line, and plans a return against its original; a finished
// document says what is left to return of each line; a step is offered only while it can be taken. Run: node scripts/kproof/inv3/run.mjs corrections
import { api, eq, ok, suite, today, userToken } from '../proofs/lib.mjs';
import { conversion, expectError, group, plainItem, roleOnlyUser, supplier, tag, unit } from './inv3lib.mjs';

const R = { ob: 'opening-balances', pr: 'purchase-receipts', si: 'stock-issues', st: 'stock-transfers', sa: 'stock-adjustments' };
const url = (k, id = '') => `/api/inventory/${R[k]}${id ? `/${id}` : ''}`;
const line = (itemId, qty, extra = {}) => ({
  itemId, uomId: null, qty, rate: null, countedQty: null, returnAgainstLineId: null, purchaseOrderLineId: null,
  serialNumbers: null, autoNumber: false, unitIds: null, notes: null, ...extra,
});
const counted = (itemId, countedQty) => line(itemId, 0, { countedQty });
const header = (h) => ({
  postingDate: today(), sourceWarehouseId: null, targetWarehouseId: null, receiptKind: null, supplierId: null, issueTo: null,
  familyId: null, beneficiaryId: null, purchaseOrderId: null, reason: null, referenceNumber: null, notes: 'KPROOF 239', ...h,
});

export default async function corrections(admin) {
  const s = suite('inv3-corrections');
  const t = tag();
  const piece = await unit(admin, 'قطعة', 'pc', false);
  const carton = await unit(admin, `KPROOF كرتونة ${t}`, `cc${t}`, false);
  await conversion(admin, carton, piece, 12);
  const food = await group(admin, `KPROOF غذاء ${t}`);
  const cleaning = await group(admin, `KPROOF نظافة ${t}`);
  const main = (await api('POST', '/api/inventory/warehouses', admin, {
    code: `KC-M-${t}`, nameAr: `KPROOF مخزن التصحيح ${t}`, warehouseType: 'Main', categoryId: '0193a000-0000-7000-8000-00000000c001', address: null, notes: 'KPROOF 239',
  })).id;
  const vendor = await supplier(admin, true);
  const rice = await plainItem(admin, `KPROOF أرز ${t}`, food, piece, `KC-RICE-${t}`);
  const oil = await plainItem(admin, `KPROOF زيت ${t}`, food, piece, `KC-OIL-${t}`);
  const soap = await plainItem(admin, `KPROOF صابون ${t}`, cleaning, piece, `KC-SOAP-${t}`);
  const chair = await plainItem(admin, `KPROOF كرسي ${t}`, food, piece, `KC-CHAIR-${t}`);
  await api('PUT', `/api/inventory/items/${chair}/lendable`, admin, { isLendable: true, defaultLoanDays: 90 });
  const keeper = await userToken(admin, await roleOnlyUser(admin, 'Storekeeper', 'storekeeper'));
  const manager = await userToken(admin, await roleOnlyUser(admin, 'InventoryManager', 'manager'));

  const draft = (k, h, lines, token = admin) => api('POST', url(k), token, { header: header(h), lines });
  const submit = (k, id, token = admin) => api('POST', `${url(k, id)}/submit`, token, {});
  const finished = async (k, h, lines) => {
    const d = await draft(k, h, lines);
    await submit(k, d.id);
    return d;
  };
  const read = (k, id, token = admin) => api('GET', url(k, id), token);
  const preview = (k, h, lines, more = {}, token = admin) => api('POST', `${url(k)}/preview`, token, { header: header(h), lines, ...more }, [200]);
  const moves = (p) => p.rows.map((r) => `${r.qtyBefore}>${r.qtyAfter}`).join();
  const balances = (p) => (p.lineBalances ?? []).map((b) => `${b.lineNo}:${b.qty}`).join();
  /** What the warehouse has, asked as a count asks it. */
  const has = async (itemId) => (await preview('sa', { targetWarehouseId: main }, [line(itemId, 0)])).lineBalances[0].qty;

  await finished('ob', { targetWarehouseId: main }, [line(rice, 50, { rate: 10 }), line(oil, 20, { rate: 5 }), line(soap, 8, { rate: 2 })]);
  const count = { targetWarehouseId: main, reason: 'جرد دوري' };
  const issue = { sourceWarehouseId: main, issueTo: 'Internal', reason: 'KPROOF' };

  await s.proof('239.1', 'a count that is only typed: the balance of every line, counted or not, and the effect of those that differ', async () => {
    const p = await preview('sa', count, [counted(rice, 48), counted(oil, 20), line(soap, 0)]);
    eq(balances(p), '1:50,2:20,3:8', 'the balance of each line');
    eq(moves(p), '50>48', 'only the one that differs moves');
    eq(p.canSubmit, true, 'one that is not counted is no fault');
    const none = await preview('sa', count, [line(rice, 0)]);
    eq([balances(none), none.canSubmit].join(), '1:50,false', 'nothing counted yet: the balance is there, and it cannot be finished');
    eq((await preview('si', issue, [line(rice, 1)])).lineBalances.length, 0, 'an issue has none');
    eq((await api('GET', `${url('sa')}?warehouseId=${main}`, admin)).length, 0, 'nothing was written');
  });

  await s.proof('239.2', 'InventoryManager loads the rows of one group, counts some of them and finishes; what was not counted keeps its balance', async () => {
    const d = await draft('sa', count, [], manager);
    eq((await api('POST', `${url('sa', d.id)}/load-lines`, manager, { groupId: food, itemIds: null })).lines, 2, 'rice and oil, and not the soap');
    const rows = (await read('sa', d.id, manager)).lines;
    eq(rows.map((l) => `${l.systemQty}/${l.countedQty ?? '-'}`).sort().join(), '20/-,50/-', 'each with its balance, not counted');
    await api('PUT', `${url('sa', d.id)}/lines`, manager, { lines: [counted(rice, 47), line(oil, 0)] });
    await submit('sa', d.id, manager);
    eq([await has(rice), await has(oil)].join(), '47,20', 'the balances');
    const back = await finished('sa', count, [counted(rice, 50)]);
    eq((await read('sa', back.id)).lines[0].difference, 3, 'the difference');
  });

  await s.proof('239.3', 'the balance moved after a count was saved: its preview has the balance now, finishing is refused, and saving it again corrects it', async () => {
    const d = await draft('sa', count, [counted(rice, 45)]);
    const between = await finished('si', issue, [line(rice, 1)]);
    const p = await api('GET', `${url('sa', d.id)}/preview`, admin);
    eq(balances(p), '1:49', 'the balance now, not the saved one');
    const said = await expectError('POST', `${url('sa', d.id)}/submit`, admin, {}, 409, 'Adjustment.StockChanged');
    eq(p.problems[0], said.detail, 'the preview says the same');
    await api('PUT', `${url('sa', d.id)}/lines`, admin, { lines: [counted(rice, 45)] });
    await submit('sa', d.id);
    eq(await has(rice), 45, 'counted');
    await api('POST', `${url('sa', d.id)}/cancel`, admin, { reason: 'KPROOF' });
    await api('POST', `${url('si', between.id)}/cancel`, admin, { reason: 'KPROOF' });
    eq(await has(rice), 50, 'and given back');
  });

  await s.proof('239.4', 'a count takes as many rows as can be loaded (2,000); every other document 500', async () => {
    const many = (n) => Array.from({ length: n }, () => line(rice, 0));
    eq((await preview('sa', count, many(501))).lineBalances.length, 501, 'a count of 501');
    await api('POST', `${url('sa')}/preview`, admin, { header: header(count), lines: many(2001) }, [400]);
    await api('POST', `${url('si')}/preview`, admin, { header: header(issue), lines: many(501) }, [400]);
  });

  const sold = await finished('si', issue, [line(rice, 2, { uomId: carton }), line(oil, 6)]); // 24 rice, 6 oil
  const [soldRice, soldOil] = (await read('si', sold.id)).lines;
  const giveBack = (l, qty) => line(l.itemId, qty, { returnAgainstLineId: l.id });
  const back = { targetWarehouseId: main };

  await s.proof('239.5', 'a return that is only typed is planned against its original: it comes in, and more than is left is refused beside its line', async () => {
    const against = { returnAgainstId: sold.id };
    const p = await preview('si', back, [giveBack(soldRice, 10)], against, keeper);
    eq([moves(p), p.canSubmit].join(), '26>36,true', 'the balance it comes back to');
    const over = await preview('si', back, [giveBack(soldRice, 25), giveBack(soldOil, 1)], against);
    eq(over.lineProblems.map((x) => x.lineNo).join(), '1', 'the first line');
    eq(over.lineProblems[0].message, 'الكمية المرتجعة أكبر من المتبقي في المستند الأصلي.', 'in words');
    eq(moves(over), '14>15', 'the other line still shows its effect');
    await expectError('POST', `${url('si')}/preview`, admin, { header: header(back), lines: [], returnAgainstId: '0193a000-0000-7000-8000-0000000fffff' }, 404);
    eq((await api('GET', `${url('si')}?warehouseId=${main}&isReturn=true`, admin)).length, 0, 'nothing was written');
  });

  await s.proof('239.6', 'Storekeeper returns a part: the original says what is left of each line, and the next return has the rest', async () => {
    const d = await api('POST', `${url('si', sold.id)}/return`, keeper, {});
    await api('PUT', `${url('si', d.id)}/lines`, keeper, { lines: [giveBack(soldRice, 10)] });
    eq((await read('si', sold.id)).lines.map((l) => l.leftToReturn).join(), '24,6', 'a draft takes nothing back');
    await submit('si', d.id, keeper);
    eq(await has(rice), 36, 'in the warehouse again');
    const now = await read('si', sold.id, keeper);
    eq(now.lines.map((l) => l.leftToReturn).join(), '14,6', 'what is left, in the stock unit');
    ok(now.allowedActions.includes('return'), 'the rest can come back');

    const second = await api('POST', `${url('si', sold.id)}/return`, admin, {});
    await api('PUT', `${url('si', second.id)}/lines`, admin, { lines: [giveBack(soldRice, 15)] });
    await expectError('POST', `${url('si', second.id)}/submit`, admin, {}, 409, 'Return.ExceedsOriginal');
    await api('PUT', `${url('si', second.id)}/lines`, admin, { lines: [giveBack(soldRice, 14), giveBack(soldOil, 6)] });
    await submit('si', second.id);
    const done = await read('si', sold.id);
    eq(done.lines.map((l) => l.leftToReturn).join(), '0,0', 'all of it came back');
    ok(!done.allowedActions.includes('return'), 'nothing is left to return');
    eq((await read('si', second.id)).lines.map((l) => l.leftToReturn ?? null).join(), ',', 'a return has none itself');
  });

  await s.proof('239.7', 'a return to the supplier takes out of the warehouse: a shortage has what is there; the devices of a «صنف عهدة» are not returned so', async () => {
    const h = { targetWarehouseId: main, receiptKind: 'Purchase', supplierId: vendor };
    const bought = await finished('pr', h, [line(soap, 5, { rate: 2 })]);
    const [l] = (await read('pr', bought.id)).lines;
    const from = { sourceWarehouseId: main };
    eq(moves(await preview('pr', from, [giveBack(l, 2)], { returnAgainstId: bought.id })), '13>11', 'it goes out');
    await finished('si', issue, [line(soap, 12)]);
    const short = await preview('pr', from, [giveBack(l, 2)], { returnAgainstId: bought.id });
    eq(short.lineProblems.map((x) => `${x.lineNo}:${x.available}`).join(), '1:1', 'one is there');
    const chairs = await finished('pr', h, [line(chair, 1, { rate: 900, autoNumber: true })]);
    const devices = await read('pr', chairs.id);
    eq(devices.lines[0].leftToReturn, 0, 'no device goes back by a return');
    ok(!devices.allowedActions.includes('return'), 'and none is offered');
  });

  await s.proof('239.8', 'cancelling needs its reason and gives the stock back; not while a finished return points at the document', async () => {
    const d = await finished('si', issue, [line(oil, 3)]);
    const before = await has(oil);
    await api('POST', `${url('si', d.id)}/cancel`, keeper, { reason: '' }, [400]);
    await api('POST', `${url('si', d.id)}/cancel`, keeper, { reason: 'KPROOF صُرف مرتين' });
    const gone = await read('si', d.id);
    eq([gone.header.status, gone.cancelReason].join(), 'Cancelled,KPROOF صُرف مرتين', 'cancelled, with its reason');
    eq((await has(oil)) - before, 3, 'given back');
    await expectError('POST', `${url('si', sold.id)}/cancel`, admin, { reason: 'KPROOF' }, 409, 'Doc.HasReturns');
  });

  await s.proof('239.9', 'a cancelled document is corrected in one new copy, which it then names; deleting the copy offers it again', async () => {
    const d = await finished('si', issue, [line(oil, 2)]);
    ok(!(await read('si', d.id)).allowedActions.includes('amend'), 'not while it stands');
    await api('POST', `${url('si', d.id)}/cancel`, admin, { reason: 'KPROOF' });
    const cancelled = await read('si', d.id, keeper);
    eq([cancelled.allowedActions.join(), cancelled.amendedById ?? null].join('|'), 'amend|', 'offered, and no copy yet');
    const copy = await api('POST', `${url('si', d.id)}/amend`, keeper, {});
    eq(copy.number, `${d.number}-1`, 'its number');
    const typed = await read('si', copy.id, keeper);
    eq([typed.header.status, typed.header.amendedFromId, typed.reason, typed.lines.map((l) => l.qty).join()].join('|'), ['Draft', d.id, 'KPROOF', '2'].join('|'), 'what was typed is there');
    const after = await read('si', d.id, keeper);
    eq([after.allowedActions.join(), after.amendedById].join('|'), `|${copy.id}`, 'not offered twice; the copy is named');
    await expectError('POST', `${url('si', d.id)}/amend`, keeper, {}, 409, 'Doc.AlreadyAmended');
    await api('DELETE', url('si', copy.id), keeper, undefined, [204]);
    const again = await read('si', d.id, keeper);
    eq([again.allowedActions.join(), again.amendedById ?? null].join('|'), 'amend|', 'offered again');
  });

  await s.proof('239.10', 'Storekeeper has no count: not its preview, its rows or its steps; and no price of a return', async () => {
    const d = await draft('sa', count, [counted(rice, 1)]);
    await expectError('POST', `${url('sa')}/preview`, keeper, { header: header(count), lines: [] }, 403);
    await expectError('POST', url('sa'), keeper, { header: header(count), lines: [] }, 403);
    await expectError('POST', `${url('sa', d.id)}/load-lines`, keeper, { groupId: null, itemIds: null }, 403);
    await expectError('POST', `${url('sa', d.id)}/submit`, keeper, {}, 403);
    await expectError('GET', url('sa', d.id), keeper, undefined, 403);
    await api('DELETE', url('sa', d.id), admin, undefined, [204]);
    const other = await finished('si', issue, [line(rice, 1)]);
    const [l] = (await read('si', other.id)).lines;
    const ask = (token) => preview('si', back, [giveBack(l, 1)], { returnAgainstId: other.id }, token);
    const [row] = (await ask(keeper)).rows;
    ok([row.rateBefore, row.rateAfter, row.valueBefore, row.valueChange, row.valueAfter].every((v) => (v ?? null) === null), 'no cost and no value');
    eq((await ask(manager)).rows[0].rateAfter, 10, 'InventoryManager sees them');
  });

  return s.results;
}
