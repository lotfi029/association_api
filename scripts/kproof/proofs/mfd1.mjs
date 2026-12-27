// MFD1 (spec association_docs#131, step 10): each module's money lands on the fund that serves it, never on a fund a warehouse, an
// order or a production line names. Each run makes its own KPROOF data; at the end every fund serves what it served before.
//
//   0  setup: funds S (the store's), K (the kitchen's) and N; a store, a kitchen warehouse, an item and a meal
//   1  a store order says S, and its receipt's Draft is on S; the figures of the fund check and of the order's money are S's too
//   2  N takes the store over: the Draft that waits stays on S, the next receipt is on N, and a return of the first goes back to S
//   3  the kitchen: its order and receipt, and a line's other cost, on K; a fund sent by an older page is ignored everywhere
//   4  no fund serves them: the same documents land on the general fund, and the order says so
//   5  an old event that still names a fund doesn't decide either
//   6  a return whose receipt has no document still gets its Draft, on the serving fund; one line's read names the kitchen's fund for older pages
//   7  the money checks
import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { api, dayOffset, eq, REPO, sql, sql1, suite, waitFor } from './lib.mjs';
import { assertBalanced, financeFixture, FUND, moduleFund, serveModule, sqlScript } from './finlib.mjs';

const POS = '/api/inventory/purchase-orders';
const RECEIPTS = '/api/inventory/purchase-receipts';
const LINES = '/api/kitchen/production-lines';

export default async function mfd1(f) {
  const s = suite('mfd1');
  const { admin } = f.tokens;
  const { tag } = f;
  const fm = (await financeFixture(f)).tokens.financemanager;
  const GEN = FUND.general();
  const note = `KPROOF-MFD1 ${tag}`;
  const ctx = { back: [] };

  const fundOfDoc = (id) => sql1(`select "FundId" from fin."FinancialTransactions" where "Id" = '${id}'`);
  const docOf = (receipt, what) => waitFor(() => sql1(`select "Id" from fin."FinancialTransactions" where "SourceReceiptId" = '${receipt}'`), what);
  /** An order sent, received in full; what the order says of its fund, and the fund of its Draft. */
  const buy = async (warehouseId) => {
    const { id } = await api('POST', POS, admin, { warehouseId, supplierId: f.ids.vendor, notes: note }, [201]);
    await api('POST', `${POS}/${id}/lines`, admin, { productId: ctx.item, quantity: 2, notes: null, uomId: null }, [201]);
    const said = [(await api('GET', `${POS}/${id}`, admin)).fundId, (await api('GET', `${POS}/${id}/fund-check`, admin)).fundId, (await api('GET', `${POS}/${id}/money`, admin)).fundId];
    await api('PUT', `${POS}/${id}/send`, admin, undefined, [204]);
    const receipt = await f.receipt(warehouseId, [[ctx.item, 2, 10]], { purchaseOrderId: id });
    return { said: [...new Set(said)].join(), receipt, doc: await docOf(receipt, 'the receipt\'s Draft') };
  };
  const giveBack = async (receipt) => {
    const { id } = await api('POST', `${RECEIPTS}/${receipt}/return`, admin, {});
    await api('POST', `${RECEIPTS}/${id}/submit`, admin, {});
    return docOf(id, 'the return\'s Draft');
  };
  const cost = async (line) => {
    const { id } = await api('POST', `${LINES}/${line}/other-costs`, admin, { nameAr: 'عمالة', unitAmount: 12, quantity: 1, note }, [201]);
    return waitFor(() => sql1(`select "Id" from fin."FinancialTransactions" where "SourceKitchenCostId" = '${id}'`), 'the cost\'s Draft');
  };

  await s.proof(0, 'setup: three funds, a store, a kitchen warehouse, an item with a price and a meal', async () => {
    for (const x of ['S', 'K', 'N']) {
      ctx[x] = (await api('POST', '/api/finance/funds', fm, { code: `MF${x}${tag}`.slice(0, 20), nameAr: `KPROOF-صندوق MFD ${x} ${tag}`, notes: null }, [201])).id;
    }
    ctx.item = await f.product('MFD1');
    await f.receipt(f.ids.main, [[ctx.item, 1, 10]]);
    const warehouse = async (name) => (await api('POST', '/api/inventory/warehouses', admin, { // the fund is an older page's
      code: null, nameAr: `KPROOF-MFD ${name} ${tag}`, warehouseType: 'Main', categoryId: '0193a000-0000-7000-8000-00000000c001', address: null, notes: note, fundId: ctx.N })).id;
    ctx.store = await warehouse('مخزن');
    ctx.kitchen = await warehouse('مخزن مطبخ');
    eq(sql1(`select count("FundId") from inv."Warehouses" where "Id" in ('${ctx.store}', '${ctx.kitchen}')`), '0', 'no fund is kept on a warehouse');
    await api('POST', '/api/kitchen/warehouses', admin, { warehouseId: ctx.kitchen, makeDefault: false });
    ctx.meal = (await api('POST', '/api/kitchen/meals', admin, {
      nameAr: `KPROOF-MFD وجبة ${tag}`, categoryId: null, unitLabel: 'وجبة', shelfLife: 6, shelfLifeUnit: 'Hours', description: note })).id;
    const version = (await api('POST', `/api/kitchen/meals/${ctx.meal}/recipe-versions`, admin, {
      nameAr: 'وصفة MFD', mode: 'PerMeal', yieldServings: 1, copyFromVersionId: null })).id;
    await api('POST', `/api/kitchen/recipe-versions/${version}/ingredients`, admin, { itemId: ctx.item, uomId: null, qty: 1, notes: null });
    await api('POST', `/api/kitchen/recipe-versions/${version}/activate`, admin, {});
    ctx.back.push(await serveModule(admin, ctx.S, 'Inventory'), await serveModule(admin, ctx.K, 'Kitchen'));
  });

  await s.proof(1, 'The store: the order, its check, its money and the Draft of its receipt all say the fund that serves the store', async () => {
    ctx.first = await buy(ctx.store);
    eq(ctx.first.said, ctx.S, 'what the order says');
    eq(fundOfDoc(ctx.first.doc), ctx.S, 'the Draft');
  });

  await s.proof(2, 'Another fund takes the store over: the waiting Draft stays, the next is on the new fund, a return goes back to the fund that paid', async () => {
    const back = await serveModule(admin, ctx.N, 'Inventory');
    try {
      eq(fundOfDoc(ctx.first.doc), ctx.S, 'the Draft that waits');
      const next = await buy(ctx.store);
      eq(`${next.said} ${fundOfDoc(next.doc)}`, `${ctx.N} ${ctx.N}`, 'the next order and its Draft');
      eq(fundOfDoc(await giveBack(ctx.first.receipt)), ctx.S, 'the return of the first receipt');
    } finally {
      await back();
    }
  });

  await s.proof(3, 'The kitchen: an order, a line started without a fund, its purchase and its other cost are on the kitchen\'s fund', async () => {
    const order = await buy(ctx.kitchen);
    eq(`${order.said} ${fundOfDoc(order.doc)}`, `${ctx.K} ${ctx.K}`, 'the order and its Draft');
    const { id } = await api('POST', LINES, admin, { mealId: ctx.meal, servings: 50, plannedDate: dayOffset(1), recipeVersionId: null, sponsorSupplierId: null,
      fundId: ctx.N, warehouseId: ctx.kitchen, nameAr: null, notes: note }, [201]);
    ctx.line = id;
    eq(sql1(`select "FundId" from kit."ProductionLines" where "Id" = '${id}'`), '', 'the line keeps no fund');
    await api('POST', `${LINES}/${id}/activate`, admin, {});
    const { purchaseOrderId } = await api('POST', `${LINES}/${id}/purchase-order`, admin, { fundId: ctx.N, notes: note }, [200, 201]);
    await waitFor(() => sql1(`select "Id" from inv."PurchaseOrders" where "Id" = '${purchaseOrderId}'`), 'the line\'s purchase order');
    eq((await api('GET', `${POS}/${purchaseOrderId}`, admin)).fundId, ctx.K, 'the line\'s purchase order');
    eq(fundOfDoc(await cost(id)), ctx.K, 'the other cost');
  });

  await s.proof(4, 'No fund serves the store or the kitchen: the general fund pays, and the order says so', async () => {
    for (const x of [ctx.S, ctx.K]) ctx.back.push(await serveModule(admin, x, null));
    try {
      for (const warehouse of [ctx.store, ctx.kitchen]) {
        const order = await buy(warehouse);
        eq(`${order.said} ${fundOfDoc(order.doc)}`, `${GEN} ${GEN}`, 'the order and its Draft');
      }
      eq(fundOfDoc(await cost(ctx.line)), GEN, 'the other cost');
    } finally {
      for (const back of ctx.back.reverse()) await back();
    }
  });

  await s.proof(5, 'An event written before the change still names a fund: it is read, and the serving fund pays', async () => {
    const receipt = await f.receipt(f.ids.main, [[ctx.item, 3, 10]]);
    const doc = await docOf(receipt, 'the receipt\'s Draft');
    const event = sql1(`select id from shared.outbox_messages where type like 'Finance.Contracts.Events.VendorReceiptConfirmed,%' and content->>'receiptId' = '${receipt}'`);
    // The first Draft lets go of the receipt (and becomes a manual one), so the replay writes another.
    sql(`update fin."FinancialTransactions" set "SourceReceiptId" = null, "Source" = 6 where "Id" = '${doc}'`);
    sql(`delete from shared.inbox_messages where event_id = '${event}'`);
    sql(`update shared.outbox_messages set content = jsonb_set(content::jsonb, '{fundId}', '"${ctx.N}"'), processed_utc = null where id = '${event}'`);
    const again = await docOf(receipt, 'the Draft of the old event');
    eq(fundOfDoc(again), fundOfDoc(doc), 'the fund that serves the store');
  });

  await s.proof(6, 'A return whose receipt has no document in Finance lands on the fund that serves the store; an older page still reads a fund on a line', async () => {
    const receipt = await f.receipt(ctx.store, [[ctx.item, 2, 10]]);
    sql(`update fin."FinancialTransactions" set "SourceReceiptId" = null, "Source" = 6 where "Id" = '${await docOf(receipt, 'the receipt\'s Draft')}'`);
    eq(fundOfDoc(await giveBack(receipt)), moduleFund('Inventory'), 'the return');
    eq((await api('GET', `${LINES}/${ctx.line}`, admin)).line.fundId, moduleFund('Kitchen'), 'the line');
  });

  await s.proof(7, 'Money checks', async () => {
    assertBalanced('end of mfd1');
    eq(sqlScript(readFileSync(join(REPO, 'scripts', 'kproof', 'sql', 'fin_party_check.sql'), 'utf8')), '', 'fin_party_check.sql');
  });

  return s.results;
}
