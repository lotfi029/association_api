// association_docs#238 proofs - what a document would do, before anything is saved: POST /{type}/preview with the header and the lines
// as they are typed. The same planner as the submit; each line that cannot be done says why beside itself (`lineProblems`), a shortage with
// what is available. Run: node scripts/kproof/inv3/run.mjs drafts
import { api, eq, ok, suite, today, userToken } from '../proofs/lib.mjs';
import { conversion, expectError, group, plainItem, roleOnlyUser, supplier, tag, unit } from './inv3lib.mjs';

const R = { ob: 'opening-balances', pr: 'purchase-receipts', si: 'stock-issues', st: 'stock-transfers', sa: 'stock-adjustments' };
const url = (k, id = '') => `/api/inventory/${R[k]}${id ? `/${id}` : ''}`;
const line = (itemId, qty, extra = {}) => ({
  itemId, uomId: null, qty, rate: null, countedQty: null, returnAgainstLineId: null, purchaseOrderLineId: null,
  serialNumbers: null, autoNumber: false, unitIds: null, notes: null, ...extra,
});
const header = (h) => ({
  postingDate: today(), sourceWarehouseId: null, targetWarehouseId: null, receiptKind: null, supplierId: null, issueTo: null,
  familyId: null, beneficiaryId: null, purchaseOrderId: null, reason: null, referenceNumber: null, notes: 'KPROOF 238', ...h,
});

export default async function drafts(admin) {
  const s = suite('inv3-drafts');
  const t = tag();
  const piece = await unit(admin, 'قطعة', 'pc', false);
  const carton = await unit(admin, `KPROOF كرتونة ${t}`, `ct${t}`, false);
  await conversion(admin, carton, piece, 12);
  const g = await group(admin, `KPROOF مسودات ${t}`);
  const warehouse = async (code, name) => (await api('POST', '/api/inventory/warehouses', admin, {
    code: `KD-${code}-${t}`, nameAr: `${name} ${t}`, warehouseType: 'Main', categoryId: '0193a000-0000-7000-8000-00000000c001', address: null, notes: 'KPROOF 238',
  })).id;
  const main = await warehouse('M', 'KPROOF مخزن المسودات');
  const near = await warehouse('N', 'KPROOF مخزن قريب');
  const store = await warehouse('S', 'KPROOF مخزن مستلم');
  await api('PUT', `/api/inventory/warehouses/${store}/require-receiving`, admin, { requireReceiving: true });
  const vendor = await supplier(admin, true);
  const rice = await plainItem(admin, `KPROOF أرز ${t}`, g, piece, `KD-RICE-${t}`);
  const oil = await plainItem(admin, `KPROOF زيت ${t}`, g, piece, `KD-OIL-${t}`);
  const chair = await plainItem(admin, `KPROOF كرسي ${t}`, g, piece, `KD-CHAIR-${t}`);
  await api('PUT', `/api/inventory/items/${chair}/lendable`, admin, { isLendable: true, defaultLoanDays: 90 });

  const draft = (k, h, lines) => api('POST', url(k), admin, { header: header(h), lines });
  const opening = await draft('ob', { targetWarehouseId: main }, [line(rice, 50, { rate: 10 }), line(oil, 20, { rate: 5 })]);
  await api('POST', `${url('ob', opening.id)}/submit`, admin, {});

  const preview = (k, h, lines, token = admin) => api('POST', `${url(k)}/preview`, token, { header: header(h), lines }, [200]);
  const moves = (p) => p.rows.map((r) => `${r.qtyBefore}>${r.qtyAfter}`).join();
  const refused = (p) => p.lineProblems.map((x) => x.lineNo).join();
  const issue = { sourceWarehouseId: main, issueTo: 'Internal', reason: 'KPROOF' };

  await s.proof('238.1', 'an issue that is only typed says what each balance becomes, and nothing is written', async () => {
    const p = await preview('si', issue, [line(rice, 10), line(oil, 5)]);
    eq(moves(p), '50>40,20>15', 'both balances');
    eq([p.canSubmit, p.problems.length, p.lineProblems.length].join(), 'true,0,0', 'nothing stands in its way');
    eq((await api('GET', `/api/inventory/documents?warehouseId=${main}`, admin)).length, 1, 'only the opening balance is there');
    eq(moves(await preview('si', issue, [line(rice, 10)])), '50>40', 'the balance did not move');
  });

  await s.proof('238.2', 'a quantity in another unit of the item moves the stock unit', async () => {
    eq(moves(await preview('si', issue, [line(rice, 2, { uomId: carton })])), '50>26', '2 cartons of 12');
  });

  await s.proof('238.3', 'a shortage stands on its own line with what is available, in the words of the refusal; the other lines still show their effect', async () => {
    const lines = [line(rice, 10), line(oil, 25)];
    const p = await preview('si', issue, lines);
    eq(p.canSubmit, false, 'it cannot be finished');
    eq(refused(p), '2', 'the second line');
    eq(p.lineProblems[0].available, 20, 'available');
    eq(p.rows.find((r) => r.itemId === rice).qtyAfter, 40, 'the first line');
    const saved = await draft('si', issue, lines);
    const said = await expectError('POST', `${url('si', saved.id)}/submit`, admin, {}, 409, 'Stock.Insufficient');
    eq(p.lineProblems[0].message, said.detail, 'the refusal of the submit');
    eq(p.problems[0], said.detail, 'and the problem of the document');
    const again = await api('GET', `${url('si', saved.id)}/preview`, admin);
    eq(JSON.stringify(again.lineProblems), JSON.stringify(p.lineProblems), 'the saved draft says the same');
    await api('DELETE', url('si', saved.id), admin, undefined, [204]);
  });

  await s.proof('238.4', 'two lines of one item: the second one has what the first one leaves', async () => {
    const p = await preview('si', issue, [line(rice, 40), line(rice, 20)]);
    eq(refused(p), '2', 'the second line');
    eq(p.lineProblems[0].available, 10, 'what is left');
  });

  await s.proof('238.5', 'every line that breaks a rule says so, not only the first; no figure of what is available on it', async () => {
    const h = { targetWarehouseId: main, receiptKind: 'Purchase', supplierId: vendor };
    const p = await preview('pr', h, [line(rice, 2), line(oil, 3, { rate: 6 }), line(rice, 1.5, { rate: 4 })]);
    eq(refused(p), '1,3', 'no price, and a fraction of a piece');
    ok(p.lineProblems.every((x) => (x.available ?? null) === null), 'no shortage');
    ok(p.lineProblems[0].message.includes('سعر الوحدة'), 'the first one asks for its price');
    ok(p.lineProblems.some((x) => x.message === p.problems[0]), 'the problem of the document is one of them');
    eq(moves(p), '20>23', 'the one good line');
    ok(!JSON.stringify(p).includes('Receipt.RateRequired'), 'words, never a code');
  });

  await s.proof('238.6', 'a transfer in one step moves both warehouses, in two steps only the one it leaves', async () => {
    const at = (p) => p.rows.map((r) => `${r.warehouseId}:${r.qtyBefore}>${r.qtyAfter}`).join();
    eq(at(await preview('st', { sourceWarehouseId: main, targetWarehouseId: near }, [line(rice, 5)])), `${main}:50>45,${near}:0>5`, 'one step');
    eq(at(await preview('st', { sourceWarehouseId: main, targetWarehouseId: store }, [line(rice, 5)])), `${main}:50>45`, 'two steps');
  });

  await s.proof('238.7', 'the effect needs the warehouse, and not yet the supplier, the family or the reason', async () => {
    eq(moves(await preview('pr', { targetWarehouseId: main, receiptKind: 'Purchase' }, [line(rice, 5, { rate: 9 })])), '50>55', 'a receipt with no supplier yet');
    eq(moves(await preview('si', { sourceWarehouseId: main, issueTo: 'Family' }, [line(rice, 5)])), '50>45', 'an issue with no family yet');
    await expectError('POST', `${url('si')}/preview`, admin, { header: header({ issueTo: 'Family' }), lines: [line(rice, 5)] }, 400, 'Doc.WarehouseRequired');
    await expectError('POST', `${url('si')}/preview`, admin, { header: header({ ...issue, sourceWarehouseId: '0193a000-0000-7000-8000-0000000fffff' }), lines: [line(rice, 5)] }, 404);
  });

  await s.proof('238.8', 'an opening balance of an item that already moved is refused on its line', async () => {
    const p = await preview('ob', { targetWarehouseId: main }, [line(rice, 5, { rate: 1 })]);
    eq(refused(p), '1', 'the line');
    eq(moves(await preview('ob', { targetWarehouseId: near }, [line(rice, 5, { rate: 1 })])), '0>5', 'in a warehouse it never entered');
  });

  await s.proof('238.9', 'Storekeeper: the same answer for what the role may create, 403 for the opening balance and the count', async () => {
    const sk = await userToken(admin, await roleOnlyUser(admin, 'Storekeeper', 'storekeeper'));
    const p = await preview('si', issue, [line(oil, 25)], sk);
    eq(p.lineProblems[0].available, 20, 'the shortage');
    // association_docs#249: the effect carries the value of the whole balance, so the role is sent the quantities only.
    const costs = (x) => x.rows.flatMap((r) => [r.rateBefore, r.rateAfter, r.valueBefore, r.valueChange, r.valueAfter]).map((v) => v ?? null);
    const hidden = await preview('pr', { targetWarehouseId: main, receiptKind: 'Purchase' }, [line(rice, 5, { rate: 9 })], sk);
    eq([hidden.rows.length, moves(hidden)].join(), '1,50>55', 'the quantities of a receipt');
    ok(costs(hidden).every((v) => v === null), 'no cost and no value');
    for (const k of ['ob', 'sa']) await expectError('POST', `${url(k)}/preview`, sk, { header: header({ targetWarehouseId: main, reason: 'KPROOF' }), lines: [] }, 403);
    const im = await userToken(admin, await roleOnlyUser(admin, 'InventoryManager', 'manager'));
    const opened = await preview('ob', { targetWarehouseId: near }, [line(oil, 5, { rate: 1 })], im);
    eq(moves(opened), '0>5', 'InventoryManager opens a balance');
    eq([opened.rows[0].rateAfter, opened.rows[0].valueAfter].join(), '1,5', 'and sees what it costs');
  });

  await s.proof('238.10', 'a receipt of a «صنف عهدة»: typed numbers as many as the devices, or numbered by themselves; «تحديث سعر الصنف؟» stays on the draft', async () => {
    const h = { targetWarehouseId: main, receiptKind: 'Purchase', supplierId: vendor };
    eq(refused(await preview('pr', h, [line(chair, 2, { rate: 900, serialNumbers: [`KD-${t}-1`] })])), '1', 'one number for two devices');
    eq(moves(await preview('pr', h, [line(chair, 2, { rate: 900, autoNumber: true })])), '0>2', 'numbered by themselves');
    const d = await draft('pr', h, [line(chair, 2, { rate: 900, serialNumbers: [`KD-${t}-1`, `KD-${t}-2`], updatePrice: true })]);
    const read = (await api('GET', url('pr', d.id), admin)).lines[0];
    eq([read.updatePrice, read.serialNumbers.length].join(), 'true,2', 'the draft keeps both');
    await api('POST', `${url('pr', d.id)}/submit`, admin, {});
    const units = await api('GET', `/api/inventory/lendable-units?productId=${chair}`, admin);
    eq((units.items ?? units).map((u) => u.serialNumber).sort().join(), `KD-${t}-1,KD-${t}-2`, 'each device has its record');
  });

  return s.results;
}
