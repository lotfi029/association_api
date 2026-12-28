// KRO (kitchen request once): the Idempotency-Key header on the nine kitchen steps that move stock or money as they are saved.
// The same request with the same key is done once and answered the same, one after the other or at the same moment; with no
// header a step is done each time.
//   node scripts/kproof/kv2/run.mjs kro
// Every record, quantity and amount is counted in the database (kit.*, inv.*, fin.*, shared.outbox_messages), not in the answer.
import { randomUUID } from 'node:crypto';
import { spawnSync } from 'node:child_process';
import { cpSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { freshNationalId, REPO, suite, userToken, waitFor } from '../proofs/lib.mjs';
import { employeeRefs, grantPermission } from '../proofs/finlib.mjs';
import { roleOnlyUser } from '../inv3/inv3lib.mjs';
import { addDays, api, eq, fail, ok, sql1 } from './kv2lib.mjs';
import { pnkWorld } from './pnk.mjs';

const BASE = process.env.AMS_API_URL ?? 'http://localhost:5280';
const SAVED = 'Kitchen.RequestAlreadySaved';
const INVALID = 'Kitchen.RequestKeyInvalid';
const PNG = (last) => new Uint8Array([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a, 0, 0, 0, 13, 0x49, 0x48, 0x44, 0x52, 1, 2, 3, last]);

/** One POST. `key` undefined = no header. `body` is an object, a raw JSON string or a FormData. */
async function post(token, path, body, key) {
  const headers = { Authorization: `Bearer ${token}` };
  if (key !== undefined) headers['Idempotency-Key'] = key;
  const form = body instanceof FormData;
  if (!form) headers['Content-Type'] = 'application/json; charset=utf-8';
  const r = await fetch(`${BASE}${path}`, { method: 'POST', headers, body: form || typeof body === 'string' ? body : JSON.stringify(body) });
  const text = await r.text();
  let data = null;
  try { data = JSON.parse(text); } catch { /* no JSON body */ }
  return { status: r.status, text, data, location: r.headers.get('location') };
}
const numbers = (...queries) => sql1(`select concat_ws('|', ${queries.map((q) => `(${q})`).join(', ')})`).split('|').map(Number);
const stored = (key) => Number(sql1(`select count(*) from kit."HandledRequests" where "Key"='${key}'`));
const balance = (item, wh) => `select coalesce(sum("ActualQty"), 0) from inv."StockBalances" where "ItemId"=${item} and "WarehouseId"='${wh}'`;
const events = (type, id) => `select count(*) from shared.outbox_messages where type like '%${type}%' and content::text like '%${id}%'`;
/** Waits until the outbox has handled every message that names one of `ids`, so nothing more can arrive for them. */
const settle = (ids) => waitFor(
  () => sql1(`select count(*) from shared.outbox_messages where processed_utc is null and (${ids.map((i) => `content::text like '%${i}%'`).join(' or ')})`) === '0',
  'the outbox', 60000);
const same = (r, first, what) => {
  eq(r.status, first.status, `${what}: status`);
  eq(r.text, first.text, `${what}: body`);
  eq(r.location, first.location, `${what}: location`);
};
const refused = (r, status, title, what) => {
  eq(r.status, status, `${what}: status (${r.data?.title ?? ''})`);
  if (title) eq(r.data?.title, title, `${what}: code`);
};

export default async function kro(admin) {
  const s = suite('kv2-kro');
  const w = await pnkWorld(admin);
  const { items: i, meals: m } = w;
  const line = async (mealId, servings, warehouseId) => {
    const id = (await api('POST', '/api/kitchen/production-lines', admin, {
      mealId, servings, plannedDate: addDays(1), recipeVersionId: null, sponsorSupplierId: null, fundId: w.general, warehouseId, nameAr: null,
    })).id;
    await api('POST', `/api/kitchen/production-lines/${id}/activate`, admin, {});
    return id;
  };
  /** A started purchase order of `quantity` rice (or another item, at its own price), raised by a production line. */
  const startedOrder = async (lineId, quantity, itemId = i.rice, unitPrice = 30) => {
    const { purchaseOrderId: id } = await api('POST', `/api/kitchen/production-lines/${lineId}/purchase-order`, admin, {
      items: [{ itemId, quantity, uomId: null, unitPrice, lineId: null }], notes: 'KPROOF KRO',
    });
    await waitFor(() => sql1(`select count(*) from inv."PurchaseOrders" where "Id"='${id}'`) === '1', 'the order', 60000);
    await api('PUT', `/api/inventory/purchase-orders/${id}/send`, admin, {}, [200, 204]);
    return { id, lineId: sql1(`select "Id" from inv."PurchaseOrderLines" where "PurchaseOrderId"='${id}'`) };
  };
  const receipt = (po, qty, rate = 30) => ({ lines: [{ purchaseOrderLineId: po.lineId, qty, rate, updatePrice: false }], notes: 'KPROOF KRO' });

  // One line per step, so a count sees only its own step.
  const buying = await line(m.riceChicken.id, 100, w.empty);
  const receiving = await line(m.riceChicken.id, 100, w.empty);
  const returning = await line(m.riceChicken.id, 100, w.empty);
  const adding = await line(m.lentilSoup.id, 10, w.main);
  const costing = await line(m.lentilSoup.id, 10, w.main);
  const producing = await line(m.lentilSoup.id, 100, w.main);
  await api('POST', `/api/kitchen/production-lines/${producing}/start`, admin, {});
  await api('POST', `/api/kitchen/production-lines/${producing}/finish`, admin, { servings: 100, ingredients: null, notes: 'KPROOF KRO' });
  const batch = sql1(`select "Id" from kit."MealBatches" where "ProductionLineId"='${producing}'`);
  const po = await startedOrder(receiving, 100);
  // The line of the returns holds 30 rice: it bought and received them.
  const held = await startedOrder(returning, 30);
  await api('POST', `/api/kitchen/purchase-orders/${held.id}/receive`, admin, receipt(held, 30));
  await waitFor(() => Number(sql1(`select coalesce(sum("Qty"), 0) from kit."LineMaterialMovements" where "LineId"='${returning}' and "Kind"=1`)) === 30, 'the rice of the line', 60000);

  // This line bought its 3.2 kg of lentils and was finished with half its servings, so it still holds 1.6.
  const leaving = await line(m.lentilSoup.id, 40, w.main);
  const lentils = await startedOrder(leaving, 3.2, i.lentils, 45);
  await api('POST', `/api/kitchen/purchase-orders/${lentils.id}/receive`, admin, receipt(lentils, 3.2, 45));
  await waitFor(() => Number(sql1(`select coalesce(sum("Qty"), 0) from kit."LineMaterialMovements" where "LineId"='${leaving}' and "Kind"=1`)) === 3.2, 'the lentils of the line', 60000);
  await api('POST', `/api/kitchen/production-lines/${leaving}/start`, admin, {});
  await api('POST', `/api/kitchen/production-lines/${leaving}/finish`, admin, { servings: 20, ingredients: null, notes: 'KPROOF KRO' });

  const orders = `select "PurchaseOrderId" from kit."MaterialRequests" where "LineId"='${buying}'`;
  const meal = `(select "StockItemId" from kit."Meals" where "Id"='${m.lentilSoup.id}')`;
  const lineBatches = (column) => `select coalesce(sum("${column}"), 0) from kit."MealBatches" where "ProductionLineId"='${producing}'`;
  const mealLedger = `select count(*) from kit."MealTransactions" where "ProductionLineId"='${producing}'`;
  const receipts = `select "Id" from inv."StockDocuments" where "PurchaseOrderId"='${po.id}'`;
  const costs = `select "ExpenseId" from kit."LineOtherCosts" where "LineId"='${costing}'`;
  const wasteCount = () => numbers(
    `select count(*) from kit."MealWaste" where "ProductionLineId"='${producing}'`, lineBatches('RemainingQty'), mealLedger);
  const riceItem = `'${i.rice}'`;
  const badItem = randomUUID();
  const move = (quantity, notes = 'KPROOF KRO') => ({ quantity, warehouseId: w.main, notes });
  // `count` reads the figures, `one` is what one record changes in them, `ids` are what the step's outbox messages name;
  // `sameAnswer`: the answer names the line and not the new record, so two records answer alike and only the figures tell them apart.
  const steps = {
    order: {
      path: `/api/kitchen/production-lines/${buying}/purchase-order`, status: 200, ids: [buying],
      body: { items: [{ itemId: i.rice, quantity: 2, unitPrice: 30 }], notes: 'KPROOF KRO' },
      changed: { items: [{ itemId: i.rice, quantity: 3, unitPrice: 30 }], notes: 'KPROOF KRO' },
      bad: { items: [{ itemId: i.rice, quantity: 0, unitPrice: 30 }], notes: 'KPROOF KRO' }, badStatus: 400,
      count: () => numbers(
        `select count(*) from kit."MaterialRequests" where "LineId"='${buying}'`, `select count(*) from inv."PurchaseOrders" where "Id" in (${orders})`,
        `select coalesce(sum("Quantity"), 0) from inv."PurchaseOrderLines" where "PurchaseOrderId" in (${orders})`, events('KitchenPurchaseRequested', buying)),
      one: [1, 1, 2, 1],
    },
    receive: {
      path: `/api/kitchen/purchase-orders/${po.id}/receive`, status: 200, ids: [po.id],
      body: receipt(po, 1), changed: receipt(po, 1, 31), bad: receipt(po, 100000), badStatus: 409,
      count: () => numbers(
        `select count(*) from (${receipts}) d`, `select count(*) from inv."StockLedgerEntries" where "VoucherId" in (${receipts})`,
        balance(riceItem, w.empty), `select "ReceivedQuantity" from inv."PurchaseOrderLines" where "Id"='${po.lineId}'`, events('PurchaseOrderReceived', po.id)),
      one: [1, 1, 1, 1, 1],
    },
    return: {
      path: '/api/kitchen/returns', status: 201, ids: [returning],
      body: { lineId: returning, targetWarehouseId: w.main, reason: 'KPROOF KRO', lines: [{ itemId: i.rice, qty: 1 }] },
      changed: { lineId: returning, targetWarehouseId: w.main, reason: 'KPROOF KRO', lines: [{ itemId: i.rice, qty: 2 }] },
      bad: { lineId: returning, targetWarehouseId: w.main, reason: 'KPROOF KRO', lines: [{ itemId: i.rice, qty: 100000 }] }, badStatus: 409,
      count: () => numbers(
        `select count(*) from kit."KitchenReturns" where "LineId"='${returning}'`,
        `select coalesce(sum("Qty"), 0) from kit."LineMaterialMovements" where "LineId"='${returning}' and "Kind"=3`,
        balance(riceItem, w.empty), balance(riceItem, w.main)),
      one: [1, 1, -1, 1],
    },
    // The goods stay in the line's warehouse: they stop being held for the line, at 45 a kilogram.
    leftover: {
      path: `/api/kitchen/production-lines/${leaving}/return-leftover`, status: 200, ids: [leaving], sameAnswer: true,
      body: { items: [{ itemId: i.lentils, qty: 0.1 }] },
      changed: { items: [{ itemId: i.lentils, qty: 0.2 }] },
      bad: { items: [{ itemId: i.lentils, qty: 100000 }] }, badStatus: 409,
      count: () => numbers(
        ...['count(*)', 'coalesce(sum("Qty"), 0)', 'coalesce(sum("Value"), 0)']
          .map((f) => `select ${f} from kit."LineMaterialMovements" where "LineId"='${leaving}' and "Kind"=6`),
        balance(`'${i.lentils}'`, w.main)),
      one: [1, 0.1, 4.5, 0],
    },
    wasteOfLine: {
      path: '/api/kitchen/meal-waste', status: 201, ids: [producing],
      body: { mealBatchId: null, lineId: producing, quantity: 1, reason: 'Spoiled', notes: 'KPROOF KRO' },
      changed: { mealBatchId: null, lineId: producing, quantity: 1, reason: 'Leftover', notes: 'KPROOF KRO' },
      bad: { mealBatchId: null, lineId: producing, quantity: 100000, reason: 'Spoiled', notes: 'KPROOF KRO' }, badStatus: 409,
      count: wasteCount, one: [1, -1, 1],
    },
    wasteOfBatch: {
      path: '/api/kitchen/meal-waste', status: 201, ids: [producing],
      body: { mealBatchId: batch, quantity: 1, reason: 'Spoiled', notes: 'KPROOF KRO' },
      changed: { mealBatchId: batch, quantity: 2, reason: 'Spoiled', notes: 'KPROOF KRO' },
      bad: { mealBatchId: batch, quantity: 100000, reason: 'Spoiled', notes: 'KPROOF KRO' }, badStatus: 409,
      count: wasteCount, one: [1, -1, 1],
    },
    extra: {
      path: '/api/kitchen/extras', status: 201, ids: [adding],
      body: { lineId: adding, itemId: i.rice, quantity: 0.5, reasonText: 'KPROOF KRO' },
      changed: { lineId: adding, itemId: i.rice, quantity: 0.6, reasonText: 'KPROOF KRO' },
      bad: { lineId: adding, itemId: badItem, quantity: 0.5, reasonText: 'KPROOF KRO' }, badStatus: 409,
      count: () => numbers(
        `select count(*) from kit."ProductionExtras" where "ProductionLineId"='${adding}'`,
        `select coalesce(sum("Quantity"), 0) from kit."ProductionExtras" where "ProductionLineId"='${adding}'`,
        `select count(*) from kit."ProductionLineIngredients" where "LineId"='${adding}' and "IsExtra"`),
      one: [1, 0.5, 1],
    },
    cost: {
      path: `/api/kitchen/production-lines/${costing}/other-costs`, status: 201, ids: [costing],
      body: { nameAr: 'عمالة', unitAmount: 12, quantity: 1, note: 'KPROOF KRO' },
      changed: { nameAr: 'عمالة', unitAmount: 13, quantity: 1, note: 'KPROOF KRO' },
      bad: { nameAr: 'عمالة', unitAmount: 0.01, quantity: 0.001, note: 'KPROOF KRO' }, badStatus: 400, // a total of 0: refused by the step itself
      count: () => numbers(
        `select count(*) from (${costs}) c`, `select coalesce(sum("Total"), 0) from kit."LineOtherCosts" where "LineId"='${costing}'`,
        `select count(*) from fin."FinancialTransactions" where "Id" in (${costs})`,
        `select coalesce(sum("Amount"), 0) from fin."FinancialTransactions" where "Id" in (${costs})`, events('KitchenOtherCostRecorded', costing)),
      one: [1, 12, 1, 12, 1],
    },
    toWarehouse: {
      path: `/api/kitchen/production-lines/${producing}/meals/to-warehouse`, status: 200, ids: [producing],
      body: move(2), changed: move(3), bad: move(100000), badStatus: 409,
      count: () => numbers(lineBatches('RemainingQty'), lineBatches('InWarehouseQty'), balance(meal, w.main), mealLedger), one: [-2, 2, 2, 1],
    },
    // Runs after toWarehouse, which leaves ten servings in the warehouse.
    fromWarehouse: {
      path: `/api/kitchen/production-lines/${producing}/meals/from-warehouse`, status: 200, ids: [producing],
      body: move(2), changed: move(1), bad: move(100000), badStatus: 409,
      count: () => numbers(lineBatches('RemainingQty'), lineBatches('InWarehouseQty'), balance(meal, w.main), mealLedger), one: [2, -2, -2, 1],
    },
  };
  /** The step's figures now; `is(n, what)` fails unless exactly n records were made since. */
  const watch = async (x) => {
    await settle(x.ids);
    const base = x.count();
    return async (n, what) => {
      await settle(x.ids);
      const now = x.count();
      x.one.forEach((d, k) => eq(Number(now[k].toFixed(3)), Number((base[k] + d * n).toFixed(3)), `${what}: figure ${k + 1} after ${n} record(s)`));
    };
  };

  let n = 0;
  for (const [name, x] of Object.entries(steps)) {
    n += 1;
    await s.proof(`KRO.${n}`, `${name}: the same key is done once (in turn, at the same moment, after a refusal); no key is done each time; changed content is 409`, async () => {
      const is = await watch(x);
      const key = randomUUID();
      const first = await post(admin, x.path, x.body, key);
      eq(first.status, x.status, `first (${first.data?.title ?? ''})`);
      same(await post(admin, x.path, x.body, key), first, 'the repeat');
      await is(1, 'in turn');

      const together = randomUUID(); // a new key with the same content is a second record made on purpose
      const answers = await Promise.all(Array.from({ length: 5 }, () => post(admin, x.path, x.body, together)));
      eq(answers[0].status, x.status, 'at the same moment');
      answers.forEach((a, k) => same(a, answers[0], `at the same moment, answer ${k + 1}`));
      ok(x.sameAnswer || answers[0].text !== first.text, 'a new key makes its own record');
      await is(2, 'at the same moment');

      const plain = [await post(admin, x.path, x.body), await post(admin, x.path, x.body, '')];
      plain.forEach((a) => eq(a.status, x.status, 'without a key'));
      ok(x.sameAnswer || plain[0].text !== plain[1].text, 'two answers without a key');
      await is(4, 'without a key');

      const again = randomUUID();
      refused(await post(admin, x.path, x.bad, again), x.badStatus, null, 'refused');
      eq(stored(again), 0, 'a refusal is not stored');
      await is(4, 'refused');
      const corrected = await post(admin, x.path, x.body, again);
      eq(corrected.status, x.status, 'corrected');
      same(await post(admin, x.path, x.body, again), corrected, 'corrected, repeated');
      await is(5, 'corrected');

      refused(await post(admin, x.path, x.changed, again), 409, SAVED, 'changed content');
      await is(5, 'changed content');
      eq(stored(again), 1, 'one row for the key');
    });
  }

  await s.proof('KRO.11', 'a key that is not a UUID, or the empty UUID, is 400 on every step and nothing is done', async () => {
    const all = Object.values(steps);
    const checks = [];
    for (const x of all) checks.push([x, await watch(x)]);
    const several = { path: '/api/kitchen/production-lines/purchase-order', body: { ...steps.order.body, lineIds: [buying] } };
    for (const x of [...all, several]) {
      for (const key of ['abc', '00000000-0000-0000-0000-000000000000', `${randomUUID()}0`]) {
        const r = await post(admin, x.path, x.body, key);
        refused(r, 400, INVALID, `${x.path} «${key}»`);
        ok(/[\u0600-\u06ff]/.test(r.data.detail), 'an Arabic message');
      }
    }
    for (const [, is] of checks) await is(0, 'an invalid key');
  });

  await s.proof('KRO.12', 'a requestKey in the JSON body is ignored: without the header the step is done each time, with it the header counts', async () => {
    for (const x of [steps.wasteOfLine, steps.extra, steps.return, steps.cost, steps.leftover]) {
      const is = await watch(x);
      const inBody = randomUUID();
      const body = { ...x.body, requestKey: inBody };
      for (const requestKey of [inBody, 'not a UUID']) eq((await post(admin, x.path, { ...x.body, requestKey })).status, x.status, 'no header');
      await is(2, 'no header');
      const header = randomUUID();
      const first = await post(admin, x.path, body, header);
      same(await post(admin, x.path, { ...x.body, requestKey: randomUUID() }, header), first, 'another key in the body');
      await is(3, 'the header');
      eq(stored(inBody), 0, 'the key of the body is not stored');
      eq(stored(header), 1, 'the key of the header is');
    }
  });

  await s.proof('KRO.13', 'the same request written another way (property order, 1 and 1.000) is the same request', async () => {
    const is = await watch(steps.return);
    const key = randomUUID();
    const first = await post(admin, steps.return.path, steps.return.body, key);
    eq(first.status, 201, 'first');
    const other = `{"lines":[{"qty":1.000,"itemId":"${i.rice.toUpperCase()}"}],"reason":"KPROOF KRO","targetWarehouseId":"${w.main}","lineId":"${returning}"}`;
    same(await post(admin, steps.return.path, other, key), first, 'written another way');
    await is(1, 'written another way');
  });

  const cookUser = await roleOnlyUser(admin, 'Cook', 'krocook');
  const cook = await userToken(admin, cookUser);

  await s.proof('KRO.14', 'the key of another step, or of another employee, is 409 and says nothing about the first request', async () => {
    const waste = await watch(steps.wasteOfLine);
    const extra = await watch(steps.extra);
    const key = randomUUID();
    const first = await post(admin, steps.wasteOfLine.path, steps.wasteOfLine.body, key);
    eq(first.status, 201, 'first');
    const step = await post(admin, steps.extra.path, steps.extra.body, key);
    refused(step, 409, SAVED, 'another step');
    const employee = await post(cook, steps.wasteOfLine.path, steps.wasteOfLine.body, key);
    refused(employee, 409, SAVED, 'another employee');
    ok(/[\u0600-\u06ff]/.test(employee.data.detail), 'an Arabic message');
    const adminId = sql1(`select "EmployeeId" from kit."HandledRequests" where "Key"='${key}'`);
    for (const r of [step, employee]) {
      ok(!r.text.includes(first.data.id) && !r.text.includes(adminId) && !r.text.includes('meal-waste'), 'nothing of the first request');
    }
    await waste(1, 'one waste');
    await extra(0, 'no extra');
  });

  await s.proof('KRO.15', 'a receipt with an invoice, repeated: one receipt and one attachment; another file or another file name is 409', async () => {
    const is = await watch(steps.receive);
    const files = () => Number(sql1(`select count(*) from inv."Attachments" where "OwnerId" in (${receipts})`));
    const before = files();
    const form = (bytes, name) => {
      const f = new FormData();
      f.append('payload', JSON.stringify(receipt(po, 1)));
      f.append('file', new Blob([bytes], { type: 'image/png' }), name);
      return f;
    };
    const key = randomUUID();
    const first = await post(admin, steps.receive.path, form(PNG(4), 'فاتورة.png'), key);
    eq(first.status, 200, `first (${first.data?.title ?? ''})`);
    const rest = await Promise.all(Array.from({ length: 4 }, () => post(admin, steps.receive.path, form(PNG(4), 'فاتورة.png'), key)));
    rest.forEach((r) => same(r, first, 'the repeat'));
    refused(await post(admin, steps.receive.path, form(PNG(5), 'فاتورة.png'), key), 409, SAVED, 'another file');
    refused(await post(admin, steps.receive.path, form(PNG(4), 'أخرى.png'), key), 409, SAVED, 'another name');
    refused(await post(admin, steps.receive.path, receipt(po, 1), key), 409, SAVED, 'no file');
    await is(1, 'one receipt');
    eq(files() - before, 1, 'one attachment');
  });

  await s.proof('KRO.16', 'an order for several lines, and adding to that draft, repeated: the quantities are on the order once', async () => {
    const warehouse = await w.warehouse(`KPROOF KRO أمر ${w.t}`);
    await api('POST', '/api/kitchen/warehouses', admin, { warehouseId: warehouse, makeDefault: false });
    const a = await line(m.riceChicken.id, 20, warehouse);
    const b = await line(m.lentilSoup.id, 10, warehouse);
    const path = '/api/kitchen/production-lines/purchase-order';
    const mine = `select distinct "PurchaseOrderId" from kit."MaterialRequests" where "LineId" in ('${a}', '${b}')`;
    const lines = (id) => sql1(`select string_agg(q, ' ' order by q) from (select case "ItemId" when '${i.rice}' then 'rice' when '${i.chicken}' then 'chicken' when '${i.oil}' then 'oil'
      when '${i.onion}' then 'onion' when '${i.lentils}' then 'lentils' end || '=' || trim_scale(sum("Quantity")) as q
      from inv."PurchaseOrderLines" where "PurchaseOrderId"='${id}' group by "ItemId") x`);
    const twice = async (body, key) => {
      const first = await post(admin, path, body, key);
      eq(first.status, 200, `first (${first.data?.title ?? ''})`);
      const rest = await Promise.all(Array.from({ length: 4 }, () => post(admin, path, body, key)));
      rest.forEach((r) => same(r, first, 'the repeat'));
      return first.data;
    };
    const { purchaseOrderId: id, appended } = await twice({ lineIds: [a, b] }, randomUUID());
    eq(appended, false, 'a new order');
    await settle([id]);
    eq(sql1(`select count(*) from inv."PurchaseOrders" where "Id" in (${mine})`), '1', 'one order');
    eq(lines(id), 'chicken=5 lentils=0.8 oil=0.5 onion=0.8 rice=3', 'the quantities once');
    const more = { lineIds: [a, b], purchaseOrderId: id, items: [{ itemId: i.rice, quantity: 2, lineId: a }, { itemId: i.lentils, quantity: 1, lineId: b }] };
    const key = randomUUID();
    eq((await twice(more, key)).appended, true, 'added to the draft');
    await settle([id]);
    eq(lines(id), 'chicken=5 lentils=1.8 oil=0.5 onion=0.8 rice=5', 'the added quantities once');
    same(await post(admin, path, more, key), await post(admin, path, more, key), 'a late repeat');
    await settle([id]);
    eq(lines(id), 'chicken=5 lentils=1.8 oil=0.5 onion=0.8 rice=5', 'nothing more arrives');
    eq(numbers(events('KitchenPurchaseRequested', id))[0], 2, 'two messages: the order and the addition');
    eq(sql1(`select count(*) from kit."MaterialRequests" where "LineId" in ('${a}', '${b}')`), '4', 'one material request per line and press');
  });

  await s.proof('KRO.17', 'money: hidden from a caller without Kitchen.Costing.View on the first answer and on a repeat, and stored in full', async () => {
    const full = (key, path) => sql1(`select ("Answer" #>> '${path}') is not null from kit."HandledRequests" where "Key"='${key}'`);
    // A return is not a Cook's step: a dedicated user with that one permission and no role.
    const email = 'kproof.kroreturns@local';
    const find = () => sql1(`select "Id", "UserName" from hr."AspNetUsers" where lower("Email") = '${email}' limit 1`);
    if (!find()) {
      const { department } = await employeeRefs(admin);
      await api('POST', '/api/employees', admin, {
        firstNameAr: 'KPROOF-KRO', lastNameAr: 'مرتجعات المطبخ', nationalId: freshNationalId(), departmentId: department.id,
        hireDate: '2026-01-01', notes: 'KPROOF kro: Kitchen.MaterialReturns.Confirm only, no role', email,
      }, [201]);
    }
    const [id, userName] = (find() || fail('the user was not created')).split(' | ');
    await userToken(admin, { id, userName }); // the first login grants the access
    await grantPermission(admin, { id, userName }, 'Kitchen.MaterialReturns.Confirm');
    const returner = await userToken(admin, { id, userName });

    const cases = [
      { x: steps.receive, token: cook, employee: cookUser.id, read: (d) => d.lines[0].rate, path: '{lines,0,rate}' },
      { x: steps.toWarehouse, token: cook, employee: cookUser.id, read: (d) => d.unitCost, path: '{unitCost}' },
      { x: steps.return, token: returner, employee: id, read: (d) => d.lines[0].value, path: '{lines,0,value}' },
      { x: steps.leftover, token: cook, employee: cookUser.id, read: (d) => d.estCost, path: '{estCost}' },
    ];
    for (const { x, token, employee, read, path } of cases) {
      const is = await watch(x);
      const key = randomUUID();
      const first = await post(token, x.path, x.body, key);
      eq(first.status, x.status, `${x.path} (${first.data?.title ?? ''})`);
      eq(read(first.data), null, 'no money the first time');
      same(await post(token, x.path, x.body, key), first, 'the repeat');
      eq(full(key, path), 't', 'the stored answer keeps the money');
      // The caller saw the money the first time and lost the permission since: the admin's record is handed to the other user.
      const before = randomUUID();
      const seen = await post(admin, x.path, x.body, before);
      ok(read(seen.data) > 0, 'the admin sees the money');
      same(await post(admin, x.path, x.body, before), seen, 'and sees it on the repeat');
      sql1(`update kit."HandledRequests" set "EmployeeId"='${employee}' where "Key"='${before}' returning 1`);
      const later = await post(token, x.path, x.body, before);
      eq(later.status, x.status, 'a repeat without the permission');
      eq(read(later.data), null, 'no money on that repeat');
      await is(2, 'two records');
    }
    eq(sql1(`select count(*) from shared.audit_logs where entity_name like '%HandledRequest%'`), '0', 'nothing in the audit log');
  });

  await s.proof('KRO.18', 'check-readiness-lock.mjs fails when a step loses its lock or its key guard (on a copy of the source)', async () => {
    const root = mkdtempSync(join(tmpdir(), 'kro-lock-'));
    const check = () => spawnSync(process.execPath, [join(REPO, 'scripts', 'kproof', 'check-readiness-lock.mjs'), `--kitchen-root=${root}`], { encoding: 'utf8' });
    try {
      cpSync(join(REPO, 'src', 'Modules', 'Kitchen'), root, { recursive: true, filter: (p) => !/[\\/](bin|obj|Migrations)$/.test(p) });
      const clean = check();
      eq(clean.status, 0, `the unchanged copy passes: ${clean.stderr}`);
      const features = join(root, 'Kitchen.Application', 'Features');
      const handlers = [
        ['Production/LinePurchaseOrder.cs', 'CreateLinePurchaseOrderHandler', true], ['Production/ReceiveKitchenPurchase.cs', 'ReceiveKitchenPurchaseHandler', true],
        ['Materials/ConfirmKitchenReturn.cs', 'CreateKitchenReturnHandler', true], ['MealsOut/MealsOut.cs', 'CreateMealWasteHandler', false],
        ['Extras/CreateProductionExtra.cs', 'CreateProductionExtraHandler', true], ['Production/LineOtherCostHandlers.cs', 'AddLineOtherCostHandler', false],
        ['MealsOut/MealsToWarehouse.cs', 'MoveMealsToWarehouseHandler', true], ['MealsOut/MealsToWarehouse.cs', 'ReturnMealsToKitchenHandler', true],
        ['Lines/StartProductionLine.cs', 'ReturnLineLeftoverHandler', true],
      ];
      for (const [file, handler, locks] of handlers) {
        const path = join(features, ...file.split('/'));
        const source = readFileSync(path, 'utf8');
        const at = source.indexOf(`class ${handler}`);
        for (const call of ['KitchenRequestOnce.RunAsync(', ...(locks ? ['KitchenReadinessLock.AcquireAsync('] : [])]) {
          const from = source.indexOf(call, at);
          ok(at > 0 && from > at, `${handler} calls ${call}`);
          writeFileSync(path, `${source.slice(0, from)}Removed.Call(${source.slice(from + call.length)}`);
          const r = check();
          eq(r.status, 1, `${handler} without ${call}`);
          ok(r.stderr.includes(handler), `the failure names ${handler}: ${r.stderr}`);
        }
        writeFileSync(path, source);
      }
    } finally {
      rmSync(root, { recursive: true, force: true });
    }
  });

  return s.results;
}
