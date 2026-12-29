// association_docs#237: what a stock document waits for, on the lists. `?waiting=true` gives the drafts and the transfers on their
// way; a draft that cannot be finished carries the first reason in the words of its preview; `nextAction` is the one step this caller may
// take. The preview of a finished document says what it did. Run: node scripts/kproof/inv3/run.mjs waits
import { API_URL } from '../../lib/ams-client.mjs';
import { api, eq, ok, sql1, suite, today, userToken } from '../proofs/lib.mjs';
import { expectError, group, plainItem, roleOnlyUser, supplier, tag, unit } from './inv3lib.mjs';

const R = { ob: 'opening-balances', pr: 'purchase-receipts', si: 'stock-issues', st: 'stock-transfers', sa: 'stock-adjustments' };
const url = (k, id = '') => `/api/inventory/${R[k]}${id ? `/${id}` : ''}`;
const line = (itemId, qty, extra = {}) => ({
  itemId, uomId: null, qty, rate: null, countedQty: null, returnAgainstLineId: null, purchaseOrderLineId: null,
  serialNumbers: null, autoNumber: false, unitIds: null, notes: null, ...extra,
});
const header = (h) => ({
  postingDate: today(), sourceWarehouseId: null, targetWarehouseId: null, receiptKind: null, supplierId: null, issueTo: null,
  familyId: null, beneficiaryId: null, purchaseOrderId: null, reason: null, referenceNumber: null, notes: 'KPROOF 237', ...h,
});

export default async function waits(admin) {
  const s = suite('inv3-waits');
  const t = tag();
  const piece = await unit(admin, 'قطعة', 'pc', false);
  const g = await group(admin, `KPROOF انتظار ${t}`);
  const warehouse = async (code, name) => (await api('POST', '/api/inventory/warehouses', admin, {
    code: `${code}-${t}`, nameAr: `${name} ${t}`, warehouseType: 'Main', categoryId: '0193a000-0000-7000-8000-00000000c001', address: null, notes: 'KPROOF 237',
  })).id;
  const main = await warehouse('KW-M', 'KPROOF مخزن الانتظار');
  const store = await warehouse('KW-S', 'KPROOF مخزن مستلم');
  await api('PUT', `/api/inventory/warehouses/${store}/require-receiving`, admin, { requireReceiving: true });
  const donor = await supplier(admin, false);
  const rice = await plainItem(admin, `KPROOF أرز ${t}`, g, piece, `KW-RICE-${t}`);
  const oil = await plainItem(admin, `KPROOF زيت ${t}`, g, piece, `KW-OIL-${t}`);

  const draft = (k, h, lines) => api('POST', url(k), admin, { header: header(h), lines });
  const opening = await draft('ob', { targetWarehouseId: main }, [line(rice, 50, { rate: 10 }), line(oil, 20, { rate: 5 })]);
  await api('POST', `${url('ob', opening.id)}/submit`, admin, {});

  const issue = (lines) => draft('si', { sourceWarehouseId: main, issueTo: 'Internal', reason: 'KPROOF' }, lines);
  const ready = await issue([line(rice, 10)]);
  const short = await issue([line(rice, 1), line(oil, 25)]);
  const empty = await issue([]);
  const unpriced = await draft('pr', { targetWarehouseId: main, receiptKind: 'Donation', supplierId: donor }, [line(rice, 2)]);
  const count = await draft('sa', { targetWarehouseId: main, reason: 'جرد دوري' }, [line(rice, 0, { countedQty: 48 })]);
  const oneStep = await draft('st', { sourceWarehouseId: store, targetWarehouseId: main }, [line(rice, 1)]);
  const twoStep = await draft('st', { sourceWarehouseId: main, targetWarehouseId: store }, [line(rice, 5)]);
  const onWay = await draft('st', { sourceWarehouseId: main, targetWarehouseId: store }, [line(oil, 3)]);
  await api('POST', `${url('st', onWay.id)}/dispatch`, admin, {});
  const gone = await issue([line(rice, 1)]);
  await api('POST', `${url('si', gone.id)}/submit`, admin, {});
  await api('POST', `${url('si', gone.id)}/cancel`, admin, { reason: 'KPROOF' });
  // Every balance the reasons below lean on is what it was: rice 50, oil 17 (3 are on their way).

  const all = (query = '', token = admin) => api('GET', `/api/inventory/documents?warehouseId=${main}${query}`, token);
  const waiting = [ready, short, empty, unpriced, count, oneStep, twoStep, onWay];
  const ids = (rows) => rows.map((r) => r.id).sort().join();
  const preview = async (k, id) => api('GET', `${url(k, id)}/preview`, admin);

  await s.proof('237.1', '?waiting=true: every draft and every transfer on its way, nothing finished or cancelled; each type route too', async () => {
    eq(ids(await all('&waiting=true')), ids(waiting), 'the waiting documents of the warehouse');
    eq(ids(await api('GET', `${url('st')}?warehouseId=${main}&waiting=true`, admin)), ids([oneStep, twoStep, onWay]), 'the transfers');
    eq(ids(await api('GET', `${url('ob')}?warehouseId=${main}&waiting=true`, admin)), '', 'the opening balance is finished');
    eq((await all()).length, waiting.length + 2, 'without the filter: the finished and the cancelled one too');
    eq(ids(await all('&waiting=true&status=InTransit')), onWay.id, 'it narrows together with a status');
  });

  await s.proof('237.2', 'X-Total-Count counts what waits, whatever the page', async () => {
    const r = await fetch(`${API_URL}/api/inventory/documents?warehouseId=${main}&waiting=true&page=0&pageSize=2`, { headers: { Authorization: `Bearer ${admin}` } });
    eq((await r.json()).length, 2, 'two rows on the page');
    eq(r.headers.get('x-total-count'), String(waiting.length), 'X-Total-Count');
  });

  await s.proof('237.3', 'a draft that cannot be finished says why, word for word what its preview says first; a ready one says nothing', async () => {
    const rows = new Map((await all('&waiting=true')).map((r) => [r.id, r]));
    for (const [k, d] of [['si', ready], ['si', short], ['si', empty], ['pr', unpriced], ['sa', count], ['st', oneStep], ['st', twoStep]]) {
      const first = (await preview(k, d.id)).problems[0] ?? null;
      eq(rows.get(d.id).blockedReason ?? null, first, `${d.number}`);
    }
    eq(rows.get(ready.id).blockedReason ?? null, null, 'the ready issue');
    eq(rows.get(count.id).blockedReason ?? null, null, 'the ready count');
    eq(rows.get(empty.id).blockedReason, 'المستند بلا بنود.', 'no lines');
    eq(rows.get(unpriced.id).blockedReason, 'أدخل سعر الوحدة لكل بند مستلم (أكبر من صفر).', 'no price');
    eq(rows.get(onWay.id).blockedReason ?? null, null, 'a transfer on its way is not a draft');
  });

  await s.proof('237.4', 'a shortage names the item, the warehouse, what is there and what is asked, the same as the refusal of the submit', async () => {
    const said = (await all('&waiting=true')).find((r) => r.id === short.id).blockedReason;
    ok(!said.includes('{'), `no empty place is left in the sentence: ${said}`);
    ok(said.includes(`KPROOF زيت ${t}`) && said.includes(`KPROOF مخزن الانتظار ${t}`), 'the item and the warehouse');
    ok(said.includes('17') && said.includes('25'), 'available 17, asked 25');
    const refused = await expectError('POST', `${url('si', short.id)}/submit`, admin, {}, 409, 'Stock.Insufficient');
    eq(refused.detail, said, 'the refusal');
  });

  await s.proof('237.5', 'nextAction: the one step the caller may take', async () => {
    const step = new Map((await all('&waiting=true')).map((r) => [r.id, r.nextAction ?? null]));
    eq([ready, count, twoStep, onWay, short, empty].map((d) => step.get(d.id)).join(), 'submit,submit,dispatch,receive,edit,edit', 'the admin');
    const finished = (await all()).filter((r) => r.status === 'Submitted' || r.status === 'Cancelled');
    ok(finished.length === 2 && finished.every((r) => (r.nextAction ?? null) === null && (r.blockedReason ?? null) === null), 'a finished document waits for nothing');
    for (const [k, d] of [['si', ready], ['sa', count], ['st', twoStep], ['st', onWay]]) {
      ok((await api('GET', url(k, d.id), admin)).allowedActions.includes(step.get(d.id)), `${d.number}: the document allows it too`);
    }
  });

  await s.proof('237.6', 'Storekeeper: the same filter and reasons, only the types the role may see', async () => {
    const sk = await userToken(admin, await roleOnlyUser(admin, 'Storekeeper', 'storekeeper'));
    const rows = await all('&waiting=true', sk);
    eq(ids(rows), ids(waiting.filter((d) => d !== count)), 'no count');
    eq(rows.find((r) => r.id === ready.id).nextAction, 'submit', 'the issue');
    eq(rows.find((r) => r.id === onWay.id).nextAction, 'receive', 'the transfer on its way');
    ok(rows.find((r) => r.id === short.id).blockedReason.includes('17'), 'the reason');
    await expectError('GET', `${url('sa')}?waiting=true`, sk, undefined, 403);
  });

  await s.proof('237.7', 'the preview of a finished document is what it did, whatever moved after it; a cancelled one has no effect', async () => {
    await api('POST', `${url('si', ready.id)}/submit`, admin, {});
    const [did, ...more] = (await preview('si', ready.id)).rows;
    eq(more.length, 0, 'one balance');
    eq([did.warehouseId, did.qtyBefore, did.qtyChange, did.qtyAfter].join(), [main, 50, -10, 40].join(), 'the issue of 10 out of 50');
    const later = await issue([line(rice, 4)]);
    await api('POST', `${url('si', later.id)}/submit`, admin, {});
    eq((await preview('si', ready.id)).rows[0].qtyAfter, 40, 'a later issue does not change it');
    eq((await preview('si', gone.id)).rows.length, 0, 'the cancelled issue');
    const start = (await preview('ob', opening.id)).rows;
    eq(start.map((r) => `${r.qtyBefore}>${r.qtyAfter}`).join(), '0>50,0>20', 'the opening balance, in the order of its lines');
  });

  await s.proof('237.8', 'a transfer on its way: the preview says what its receipt will do, then what both ends did', async () => {
    const before = (await preview('st', onWay.id)).rows;
    eq(before.map((r) => `${r.warehouseId}:${r.qtyBefore}>${r.qtyAfter}`).join(), `${store}:0>3`, 'the receipt');
    const d = await api('GET', url('st', onWay.id), admin);
    await api('POST', `${url('st', onWay.id)}/receive`, admin, { lines: [{ lineId: d.lines[0].id, receivedQty: 2 }], shortfallReason: 'KPROOF' });
    const did = (await preview('st', onWay.id)).rows;
    eq(did.map((r) => `${r.warehouseId}:${r.qtyBefore}>${r.qtyAfter}`).join(), `${main}:20>17,${store}:0>2`, 'both ends, the shortage nowhere');
    eq(sql1(`select "ActualQty"::numeric(18,0)::text from inv."StockBalances" where "ItemId"='${oil}' and "WarehouseId"='${store}'`), '2', 'the balance');
  });

  return s.results;
}
