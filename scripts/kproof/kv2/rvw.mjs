// REVIEW-2026-12 (H2): a kitchen purchase line that Inventory leaves out of the purchase order goes back to the kitchen
// (KitchenPurchaseLinesNotOrdered) - the request row records what was not ordered and why, a request with nothing on its way is
// rejected with that reason, and the line can be bought for again.
//   node scripts/kproof/kv2/run.mjs rvw
// The race (the kitchen appends to a draft PO that someone starts before Inventory adds the lines) is made deterministic with a
// psql session that holds the PO row (the inbox handler locks it first) and starts the PO before it lets go.
import { spawn } from 'node:child_process';
import { suite } from '../proofs/lib.mjs';
import { addDays, api, eq, ok, sql1 } from './kv2lib.mjs';
import { pnkWorld } from './pnk.mjs';

const newLine = (admin, mealId, servings, extra = {}) => api('POST', '/api/kitchen/production-lines', admin, {
  mealId, servings, plannedDate: addDays(1), recipeVersionId: null, sponsorSupplierId: null, fundId: null, warehouseId: null, nameAr: null, ...extra,
});
const lineId = (r) => r.id ?? r;
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
const waitPo = async (poId) => { for (let k = 0; k < 40 && sql1(`select count(*) from inv."PurchaseOrders" where "Id"='${poId}'`) === '0'; k++) await sleep(500); };
const DB = process.env.AMS_KPROOF_DB ?? 'ams_modular';

/** Holds the PO row, starts the PO after `ms`, then commits - in its own psql session. */
function holdAndStart(poId, ms) {
  const q = `begin; select "Id" from inv."PurchaseOrders" where "Id"='${poId}' for update; select pg_sleep(${ms / 1000});
    update inv."PurchaseOrders" set "Status"=2 where "Id"='${poId}'; commit;`;
  const p = spawn('psql', ['-h', 'localhost', '-p', '5544', '-U', 'postgres', '-d', DB, '-v', 'ON_ERROR_STOP=1', '-c', q], { env: process.env, stdio: 'ignore' });
  return new Promise((resolve, reject) => p.on('exit', (c) => (c === 0 ? resolve() : reject(new Error(`psql exit ${c}`)))));
}

export default async function rvw(admin) {
  const s = suite('kv2-rvw');
  const w = await pnkWorld(admin);
  const { meals: m } = w;

  await s.proof('RVW.1', 'lines appended to a PO that is started first are not ordered: the kitchen records why, rejects the request and can buy again', async () => {
    const a = lineId(await newLine(admin, m.lentilSoup.id, 10, { fundId: w.general, warehouseId: w.empty }));
    await api('POST', `/api/kitchen/production-lines/${a}/activate`, admin, {});
    const first = await api('POST', `/api/kitchen/production-lines/${a}/purchase-order`, admin, {});
    await waitPo(first.purchaseOrderId);
    const poId = first.purchaseOrderId;

    const b = lineId(await newLine(admin, m.riceChicken.id, 10, { fundId: w.general, warehouseId: w.empty }));
    await api('POST', `/api/kitchen/production-lines/${b}/activate`, admin, {});
    const held = holdAndStart(poId, 4000);
    await sleep(800);
    await api('POST', `/api/kitchen/production-lines/${b}/purchase-order`, admin, { purchaseOrderId: poId });
    await held;

    const req = `select "Id" from kit."MaterialRequests" where "LineId"='${b}' and "PurchaseOrderId"='${poId}'`;
    let rows = '0';
    for (let k = 0; k < 40 && (rows = sql1(`select count(*) from kit."MaterialRequestLines" where "RequestId"=(${req}) and "PurchaseNotOrderedQty" > 0`)) === '0'; k++) await sleep(500);
    ok(Number(rows) > 0, 'the request rows record the quantity not ordered');
    eq(sql1(`select count(*) from kit."MaterialRequestLines" where "RequestId"=(${req}) and "PurchaseNotOrderedQty" <> "PurchaseQty"`), '0', 'all of it was left out');
    eq(sql1(`select distinct "PurchaseNotOrderedReason" from kit."MaterialRequestLines" where "RequestId"=(${req})`), 'OrderNotDraft', 'the reason is stored');
    eq(sql1(`select "Status" from kit."MaterialRequests" where "Id"=(${req})`), '5', 'the request is rejected');
    eq(sql1(`select "RejectReason" from kit."MaterialRequests" where "Id"=(${req})`), 'تعذّر الشراء: أمر الشراء لم يعد مسودة', 'with the Arabic reason');
    eq(sql1(`select count(*) from inv."PurchaseOrderLines" pl join inv."PurchaseOrders" p on p."Id"=pl."PurchaseOrderId" where p."Id"='${poId}' and pl."ItemId"='${w.items.rice}'`), '0', 'nothing was added to the started PO');

    const read = await api('GET', `/api/kitchen/material-requests/${sql1(req)}`, admin);
    ok(read.lines.some((x) => Number(x.purchaseNotOrderedQty) > 0 && x.purchaseNotOrderedReason === 'OrderNotDraft'), 'the API shows the not-ordered quantity and reason');

    const again = await api('POST', `/api/kitchen/production-lines/${b}/purchase-order`, admin, {});
    ok(again.purchaseOrderId && again.purchaseOrderId !== poId, 'the line can be bought for again on a new PO');
    await waitPo(again.purchaseOrderId);
    ok(Number(sql1(`select count(*) from inv."PurchaseOrderLines" where "PurchaseOrderId"='${again.purchaseOrderId}'`)) > 0, 'the new PO has the lines');
  });

  return s.results;
}
