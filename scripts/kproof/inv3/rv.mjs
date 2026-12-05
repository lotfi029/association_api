// KV2-RV (Inventory): proofs for the second full review's Inventory fixes. Each was first run against the unfixed API.
//   node scripts/kproof/inv3/run.mjs rv
import { api, sql1, eq, ok, suite, log } from '../proofs/lib.mjs';
import { expectError, group, plainItem, supplier, tag, unit } from './inv3lib.mjs';

const R = { ob: 'opening-balances', pr: 'purchase-receipts', si: 'stock-issues', st: 'stock-transfers' };
const doc = (k, id = '') => `/api/inventory/${R[k]}${id ? `/${id}` : ''}`;
const line = (itemId, qty, extra = {}) => ({
  itemId, uomId: null, qty, rate: null, countedQty: null, returnAgainstLineId: null, purchaseOrderLineId: null,
  serialNumbers: null, autoNumber: false, unitIds: null, notes: null, ...extra,
});
const today = () => sql1(`select (now() at time zone 'Africa/Cairo')::date`);
const daysAgo = (n) => sql1(`select ((now() at time zone 'Africa/Cairo')::date - ${n})`);
const header = (h) => ({
  postingDate: today(), sourceWarehouseId: null, targetWarehouseId: null, receiptKind: null, supplierId: null, issueTo: null,
  familyId: null, beneficiaryId: null, purchaseOrderId: null, reason: null, referenceNumber: null, notes: 'KPROOF KV2-RV', ...h,
});
const balance = (item, wh) => sql1(`select coalesce((select "ActualQty"::numeric(18,3)::text || ' / ' || "StockValue"::numeric(18,2)::text from inv."StockBalances" where "ItemId"='${item}' and "WarehouseId"='${wh}'), 'none')`);

export default async function rv(admin) {
  const s = suite('inv3-rv');
  const t = tag();
  const piece = await unit(admin, 'قطعة', 'pc', false);
  const food = await group(admin, 'مواد غذائية');
  const wh = async (code, name) => (await api('POST', '/api/inventory/warehouses', admin, { code: `${code}-${t}`, nameAr: `${name} ${t}`, warehouseType: 'Main', categoryId: '0193a000-0000-7000-8000-00000000c001', address: null, notes: 'KPROOF KV2-RV' })).id;
  const main = await wh('KPRV-M', 'KPROOF مخزن مراجعة');
  const other = await wh('KPRV-O', 'KPROOF مخزن مراجعة آخر');
  const twoStep = await wh('KPRV-T', 'KPROOF مخزن استلام');
  await api('PUT', `/api/inventory/warehouses/${twoStep}/require-receiving`, admin, { requireReceiving: true });
  const donor = await supplier(admin, false);
  const vendor = await supplier(admin, true);
  const create = (k, h, lines) => api('POST', doc(k), admin, { header: header(h), lines });
  const submit = async (k, h, lines) => {
    const c = await create(k, h, lines);
    await api('POST', `${doc(k, c.id)}/submit`, admin, {});
    return c;
  };
  const newPo = async (item, quantity) => {
    const po = (await api('POST', '/api/inventory/purchase-orders', admin, { warehouseId: main, supplierId: vendor, notes: 'KPROOF KV2-RV' })).id;
    const poLine = (await api('POST', `/api/inventory/purchase-orders/${po}/lines`, admin, { purchaseOrderId: po, productId: item, quantity, notes: null })).id;
    await api('PUT', `/api/inventory/purchase-orders/${po}/send`, admin, {}, [200, 204]);
    return { po, poLine };
  };

  await s.proof('RV1.1', 'a receipt of a closed-short purchase order cannot be cancelled (PurchaseOrder.ClosedShortLocked)', async () => {
    const tea = await plainItem(admin, `KPROOF شاي مراجعة ${t}`, food, piece, `KPRV-TEA-${t}`);
    const { po, poLine } = await newPo(tea, 10);
    const pr = await submit('pr', { targetWarehouseId: main, receiptKind: 'Purchase', supplierId: vendor, purchaseOrderId: po },
      [line(tea, 4, { rate: 5, purchaseOrderLineId: poLine })]);
    await api('POST', `/api/inventory/purchase-orders/${po}/close-short`, admin, { reason: 'KPROOF' }, [200, 204]);
    await expectError('POST', `${doc('pr', pr.id)}/cancel`, admin, { reason: 'KPROOF' }, 409, 'PurchaseOrder.ClosedShortLocked');
    log(`  ${pr.number} still ${sql1(`select "Status" from inv."StockDocuments" where "Id"='${pr.id}'`)} (2 = Submitted); Main ${balance(tea, main)}`);
  });

  await s.proof('RV1.2', 'a return against an original cancelled after the return was drafted is refused', async () => {
    const rice = await plainItem(admin, `KPROOF أرز مراجعة ${t}`, food, piece, `KPRV-RICE-${t}`);
    await submit('ob', { targetWarehouseId: main }, [line(rice, 50, { rate: 3 })]);
    const pr = await submit('pr', { targetWarehouseId: main, receiptKind: 'Donation', supplierId: donor }, [line(rice, 10, { rate: 3 })]);
    const ret = await api('POST', `${doc('pr', pr.id)}/return`, admin, {});
    const rd = await api('GET', doc('pr', ret.id), admin);
    await api('PUT', `${doc('pr', ret.id)}/lines`, admin, { lines: [line(rice, 4, { returnAgainstLineId: rd.lines[0].returnAgainstLineId })] });
    await api('POST', `${doc('pr', pr.id)}/cancel`, admin, { reason: 'KPROOF' });
    await expectError('POST', `${doc('pr', ret.id)}/submit`, admin, {}, 409, 'Doc.ReturnOriginalNotSubmitted');
    eq(balance(rice, main).split(' / ')[0], '50.000', 'stock after the cancel only');
  });

  await s.proof('RV1.3', 'a return keeps the original\'s warehouse (Doc.ReturnWarehouseMismatch)', async () => {
    const sugar = await plainItem(admin, `KPROOF سكر مراجعة ${t}`, food, piece, `KPRV-SUGAR-${t}`);
    await submit('ob', { targetWarehouseId: other }, [line(sugar, 20, { rate: 4 })]);
    const pr = await submit('pr', { targetWarehouseId: main, receiptKind: 'Donation', supplierId: donor }, [line(sugar, 10, { rate: 4 })]);
    const ret = await api('POST', `${doc('pr', pr.id)}/return`, admin, {});
    const rd = await api('GET', doc('pr', ret.id), admin);
    await api('PUT', doc('pr', ret.id), admin, header({ sourceWarehouseId: other, supplierId: donor }), [200, 204]);
    await api('PUT', `${doc('pr', ret.id)}/lines`, admin, { lines: [line(sugar, 2, { returnAgainstLineId: rd.lines[0].returnAgainstLineId })] });
    await expectError('POST', `${doc('pr', ret.id)}/submit`, admin, {}, 409, 'Doc.ReturnWarehouseMismatch');
    eq(balance(sugar, other).split(' / ')[0], '20.000', 'other warehouse untouched');
  });

  await s.proof('RV1.4', 'a receipt line naming another order\'s line is refused (Receipt.LineNotOnOrder)', async () => {
    const salt = await plainItem(admin, `KPROOF ملح مراجعة ${t}`, food, piece, `KPRV-SALT-${t}`);
    const a = await newPo(salt, 5);
    const b = await newPo(salt, 5);
    const pr = await create('pr', { targetWarehouseId: main, receiptKind: 'Purchase', supplierId: vendor, purchaseOrderId: a.po },
      [line(salt, 3, { rate: 2, purchaseOrderLineId: b.poLine })]);
    await expectError('POST', `${doc('pr', pr.id)}/submit`, admin, {}, 400, 'Receipt.LineNotOnOrder');
    eq(sql1(`select "ReceivedQuantity"::numeric(18,3)::text from inv."PurchaseOrderLines" where "Id"='${b.poLine}'`), '0.000', 'other PO untouched');
  });

  await s.proof('RV1.5', 'the stock unit can\'t change while a draft names the item (Item.UomOpenWork)', async () => {
    const box = await unit(admin, 'علبة مراجعة', 'box', false);
    const flour = await plainItem(admin, `KPROOF دقيق مراجعة ${t}`, food, piece, `KPRV-FLOUR-${t}`);
    await create('ob', { targetWarehouseId: main }, [line(flour, 5, { rate: 2 })]);
    await expectError('PUT', `/api/inventory/items/${flour}`, admin, { nameAr: `KPROOF دقيق مراجعة ${t}`, itemGroupId: food, stockUomId: box, description: null }, 409, 'Item.UomOpenWork');
    eq(sql1(`select "StockUomId"::text from inv."Items" where "Id"='${flour}'`), piece, 'unit unchanged');
  });

  await s.proof('RV1.6', 'a two-step transfer\'s receive leg is dated the day it is received', async () => {
    const lentils = await plainItem(admin, `KPROOF عدس مراجعة ${t}`, food, piece, `KPRV-LENT-${t}`);
    await submit('ob', { targetWarehouseId: main }, [line(lentils, 10, { rate: 6 })]);
    const st = await create('st', { postingDate: daysAgo(3), sourceWarehouseId: main, targetWarehouseId: twoStep }, [line(lentils, 4)]);
    await api('POST', `${doc('st', st.id)}/dispatch`, admin, {});
    const d = await api('GET', doc('st', st.id), admin);
    await api('POST', `${doc('st', st.id)}/receive`, admin, { lines: [{ lineId: d.lines[0].id, receivedQty: 4 }], shortfallReason: null });
    const dates = sql1(`select string_agg("PostingDate"::text || ':' || sign("ActualQty")::int, ' ' order by "CreatedAtUtc") from inv."StockLedgerEntries" where "VoucherId"='${st.id}'`);
    log(`  ledger rows (date:sign): ${dates}; today ${today()}`);
    ok(dates.includes(`${today()}:1`), 'receive leg dated today');
    ok(dates.includes(`${daysAgo(3)}:-1`), 'dispatch leg keeps the document date');
  });

  await s.proof('RV1.7', 'a one-step transfer of the last unit carries exactly the value that left', async () => {
    const beans = await plainItem(admin, `KPROOF فول مراجعة ${t}`, food, piece, `KPRV-BEANS-${t}`);
    await submit('ob', { targetWarehouseId: main }, [line(beans, 3, { rate: 0.333333 })]);
    await submit('si', { sourceWarehouseId: main, issueTo: 'Internal', reason: 'KPROOF' }, [line(beans, 1)]);
    await submit('si', { sourceWarehouseId: main, issueTo: 'Internal', reason: 'KPROOF' }, [line(beans, 1)]);
    const left = balance(beans, main);
    await submit('st', { sourceWarehouseId: main, targetWarehouseId: other }, [line(beans, 1)]);
    log(`  before the transfer Main ${left}; after: Main ${balance(beans, main)}, Other ${balance(beans, other)}`);
    eq(balance(beans, other), `1.000 / ${left.split(' / ')[1]}`, 'target value = the value that left');
  });

  return s.results;
}
