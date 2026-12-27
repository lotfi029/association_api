// SRC1 («المصدر», ticket 136): every finance document says which module it came from, and the lists filter by it.
// Each run makes its own KPROOF data: one document of every source, through the module that really makes it.
//
//   0  setup: a General and a Kitchen cash account; a store warehouse and a warehouse of «مخازن المطبخ»
//   1  Manual: an income, an expense, a transfer and a count difference
//   2  Inventory: a vendor receipt into the store and its purchase return
//   3  Kitchen: a «تكلفة أخرى», a vendor receipt into the kitchen warehouse and its return, and a receipt into the store against
//      an order the kitchen raised
//   4  Needs: an expense made by «تنفيذ» of a money need
//   5  Sponsorships: a sponsor payment; the cross-fund party move of that money is Manual
//   6  Loans: a payout and a collection
//   7  «الحركات المالية»: each source filter returns exactly its rows (= psql) and the total; the detail has it; lockedBy stays
//   8  «سجل المستندات»: the same filter, and its CSV shows «المصدر» in Arabic
//   9  an unknown source is 400 with an Arabic message, on both
//  10  a reversal keeps its original's source, for every source
//  11  a kitchen-fund-only accountant sees only that fund's documents under every source
//  12  the stored source agrees with the links of every document in the database (receipts by proofs 2 and 3 only: a
//      warehouse can join or leave «مخازن المطبخ» later)
//  13  what the previous API version leaves at 6 is filled by the function the migration and every start run; a manual one stays
//  14  the migration's WARNING counts the store receipts it can't be sure of: no Inventory row, or a warehouse once on the list
// Every money proof ends with the balance and party checks (0 rows each).
// Not proved here: the first migration's fill of old documents (it runs once, before the API starts; 12 checks its result), and
// that the API calls the function at its start.
import { readdirSync, readFileSync } from 'node:fs';
import { join } from 'node:path';
import { API_URL } from '../../lib/ams-client.mjs';
import { api, eq, fail, familyBody, familyHead, log, ok, REPO, request, sql, sql1, suite, today, dayOffset, waitFor } from './lib.mjs';
import { categoryId, createAccount, expense, financeFixture, FUND, income, reverse, sqlScript, submit, txn, fundOf, feedModule, feedNeeds, moduleFund } from './finlib.mjs';
import { parseCsv } from './csv1.mjs';
import { borrower, collect, loanAccount, payout, product, registerLoan, setup } from './loanlib.mjs';
import { assertParty } from './pty.mjs';

const T = '/api/finance/transactions';
const REGISTER = '/api/finance/reports/register';
const RECEIPTS = '/api/inventory/purchase-receipts';
/** The API's names: the stored number and the Arabic label (FinanceEnumLabels). */
const SOURCES = {
  Inventory: { value: 1, ar: 'المخزن' },
  Kitchen: { value: 2, ar: 'المطبخ' },
  Needs: { value: 3, ar: 'احتياجات الأسر' },
  Sponsorships: { value: 4, ar: 'الكفالات' },
  Loans: { value: 5, ar: 'القرض الحسن' },
  Manual: { value: 6, ar: 'إدخال يدوي' },
};
const MIGRATIONS = join(REPO, 'src/Modules/Finance/Finance.Infrastructure/Persistence/Migrations');
const APPLIANCES = '0f1c0205-0000-7000-8000-000003000000'; // a need category root that is not health data (nwf)
const sorted = (ids) => [...ids].sort().join(' ');

export default async function src1(f) {
  const s = suite('src1');
  const { admin } = f.tokens;
  const { tag } = f;
  const note = `KPROOF-SRC1 ${tag}`;
  const fin = await financeFixture(f, { scoped: true });
  const fm = fin.tokens.financemanager;
  const ka = fin.tokens.kitchenaccountant;
  const GEN = FUND.general();
  const KIT = FUND.kitchen();
  const ctx = {};
  /** What this run made: source → { what: document id }. */
  const made = Object.fromEntries(Object.keys(SOURCES).map((k) => [k, {}]));
  const all = () => Object.entries(made).flatMap(([source, docs]) => Object.entries(docs).map(([what, id]) => ({ source, what, id })));

  const stored = (id) => Number(sql1(`select "Source" from fin."FinancialTransactions" where "Id" = '${id}'`));
  /** Records a document under its source and checks what the database stored. */
  const is = (source, what, id) => {
    ok(id, `${what}: a document`);
    made[source][what] = id;
    eq(stored(id), SOURCES[source].value, `${what}: source ${source}`);
  };
  const receiptDoc = (receiptId, what) => waitFor(
    () => sql1(`select "Id" from fin."FinancialTransactions" where "SourceReceiptId" = '${receiptId}'`), `the finance draft of ${what}`);
  /** A submitted purchase return of a whole receipt; returns the return document's id. */
  const giveBack = async (receiptId) => {
    const ret = (await api('POST', `${RECEIPTS}/${receiptId}/return`, admin, {})).id;
    await api('POST', `${RECEIPTS}/${ret}/submit`, admin, {});
    return ret;
  };
  /** Puts a system draft on `accountId` (an account of its own fund) and posts it. */
  const post = async (id, accountId) => {
    const d = await txn(admin, id);
    await api('PUT', `${T}/${id}`, admin, {
      date: d.date, amount: d.amount, accountId, categoryId: d.categoryId, paymentMethod: null, sourceSupplierId: d.sourceSupplierId,
      sourceText: d.sourceText, payeeSupplierId: d.payeeSupplierId, payeeFamilyId: d.payeeFamilyId, payeeText: d.payeeText,
      reference: d.reference, notes: d.notes, fromAccountId: null, toAccountId: null }, [204]);
    await submit(admin, id);
  };
  /** Every page of a list from `from` to today, as { rows, total }. */
  const readAll = async (path, key, query, token = admin) => {
    const rows = [];
    for (let page = 1; ; page += 1) {
      const body = await api('GET', `${path}?${new URLSearchParams({ to: today(), size: 200, page, ...query })}`, token);
      rows.push(...body[key]);
      if (body[key].length === 0 || rows.length >= body.totalCount) return { rows, total: body.totalCount };
    }
  };
  const idsOf = (source, from, where = 'true') => sql(`select "Id" from fin."FinancialTransactions"
    where "Source" = ${SOURCES[source].value} and "Date" between '${from}' and '${today()}' and (${where})`).split('\n').filter(Boolean);

  await s.proof(0, 'setup: two cash accounts, a store and a kitchen warehouse, money for the funds that pay their purchases', async () => {
    ctx.cash = await createAccount(fm, { nameAr: `KPROOF-SRC1 خزينة ${tag}`, fundId: GEN, opening: 5000 });
    ctx.kitchenCash = await createAccount(fm, { nameAr: `KPROOF-SRC1 خزينة المطبخ ${tag}`, fundId: KIT, opening: 5000 });
    const warehouse = async (nameAr) => {
      const r = await api('POST', '/api/inventory/warehouses', admin, {
        code: null, nameAr: `${nameAr} ${tag}`, warehouseType: 'Main', categoryId: '0193a000-0000-7000-8000-00000000c001', address: null, notes: note });
      return r.id ?? r;
    };
    ctx.store = await warehouse('KPROOF-SRC1 مخزن');
    ctx.kitchen = await warehouse('KPROOF-SRC1 مخزن مطبخ');
    await api('POST', '/api/kitchen/warehouses', admin, { warehouseId: ctx.kitchen, makeDefault: false });
    ctx.item = await f.product('SRC1');
    for (const module of ['Inventory', 'Kitchen']) await feedModule(admin, module);
  });

  await s.proof(1, 'Manual: income, expense, transfer and a count difference', async () => {
    is('Manual', 'income', await income(admin, { accountId: ctx.cash, amount: 40, notes: note }));
    is('Manual', 'expense', await expense(admin, { accountId: ctx.cash, amount: 15, notes: note }));
    is('Manual', 'transfer', (await api('POST', '/api/finance/transfers', admin, {
      date: today(), amount: 25, fundId: fundOf(ctx.cash), fromAccountId: ctx.cash, toAccountId: ctx.kitchenCash, paymentMethod: null, reference: null, notes: note }, [201])).id);
    await submit(admin, made.Manual.income);
    // A count that finds 100 of 120: the reconciliation posts its own difference. The account is used for nothing else.
    const counted = await createAccount(fm, { nameAr: `KPROOF-SRC1 جرد ${tag}`, fundId: GEN, opening: 120, date: dayOffset(-2) });
    const R = '/api/finance/reconciliations';
    const r = (await api('POST', R, fm, { accountId: counted, kind: 'CashCount', asOfDate: dayOffset(-1), notes: note })).id;
    await api('PUT', `${R}/${r}/cash-count`, fm, { lines: [{ denomination: 100, count: 1 }] }, [204]);
    await api('POST', `${R}/${r}/submit`, fm, { reason: note }, [200, 204]);
    is('Manual', 'count difference', sql1(`select "Id" from fin."FinancialTransactions" where "ReconciliationId" = '${r}'`));
    assertParty('src1 1');
  });

  await s.proof(2, 'Inventory: a store receipt and its return', async () => {
    const receipt = await f.receipt(ctx.store, [[ctx.item, 4, 10]]);
    is('Inventory', 'receipt', await receiptDoc(receipt, 'the store receipt'));
    is('Inventory', 'return', await receiptDoc(await giveBack(receipt), 'the store return'));
    for (const id of Object.values(made.Inventory)) {
      eq(sql1(`select "FundId" from fin."FinancialTransactions" where "Id" = '${id}'`), moduleFund('Inventory'), 'on the fund that serves the store');
    }
    await post(made.Inventory.receipt, ctx.kitchenCash);
    assertParty('src1 2');
  });

  await s.proof(3, 'Kitchen: another cost, a kitchen-warehouse receipt and its return, and a store receipt of an order the kitchen raised', async () => {
    const receipt = await f.receipt(ctx.kitchen, [[ctx.item, 3, 10]]);
    is('Kitchen', 'receipt', await receiptDoc(receipt, 'the kitchen receipt'));
    is('Kitchen', 'return', await receiptDoc(await giveBack(receipt), 'the kitchen return'));
    eq(sql1(`select "FundId" from fin."FinancialTransactions" where "Id" = '${made.Kitchen.receipt}'`), moduleFund('Kitchen'), 'on the fund that serves the kitchen');

    // The kitchen orders only into its own warehouses, where the warehouse alone would answer. So the order's own part is
    // proved on a store order given the reference a kitchen order carries (an order for several lines names no line).
    const PO = '/api/inventory/purchase-orders';
    const po = (await api('POST', PO, admin, { warehouseId: ctx.store, supplierId: f.ids.vendor, notes: note })).id;
    await api('POST', `${PO}/${po}/lines`, admin, { productId: ctx.item, quantity: 2, notes: null });
    await api('PUT', `${PO}/${po}/send`, admin, undefined, [200, 204]);
    sql(`update inv."PurchaseOrders" set "ExternalRefType" = 'KitchenLine' where "Id" = '${po}'`);
    is('Kitchen', 'receipt of a kitchen order', await receiptDoc(
      await f.receipt(ctx.store, [[ctx.item, 2, 10]], { purchaseOrderId: po }), 'the kitchen order receipt'));

    const meal = (await api('POST', '/api/kitchen/meals', admin, {
      nameAr: `KPROOF-SRC1 وجبة ${tag}`, categoryId: null, unitLabel: 'وجبة', shelfLife: 6, shelfLifeUnit: 'Hours', description: note })).id;
    const version = (await api('POST', `/api/kitchen/meals/${meal}/recipe-versions`, admin, {
      nameAr: 'وصفة SRC1', mode: 'PerMeal', yieldServings: 1, copyFromVersionId: null })).id;
    await api('POST', `/api/kitchen/recipe-versions/${version}/ingredients`, admin, { itemId: ctx.item, uomId: null, qty: 0.1, notes: null });
    await api('POST', `/api/kitchen/recipe-versions/${version}/activate`, admin, {});
    const line = await api('POST', '/api/kitchen/production-lines', admin, {
      mealId: meal, servings: 5, plannedDate: dayOffset(1), recipeVersionId: null, sponsorSupplierId: null, warehouseId: ctx.kitchen,
      nameAr: null, notes: note }, [201]);
    const cost = (await api('POST', `/api/kitchen/production-lines/${line.id}/other-costs`, admin, {
      nameAr: 'عمالة', unitAmount: 12, quantity: 1, note }, [201])).id;
    is('Kitchen', 'other cost', await waitFor(
      () => sql1(`select "Id" from fin."FinancialTransactions" where "SourceKitchenCostId" = '${cost}'`), 'the finance draft of the kitchen cost'));
    await post(made.Kitchen.receipt, ctx.cash);
    assertParty('src1 3');
  });

  await s.proof(4, 'Needs: the expense «تنفيذ» makes from a money need', async () => {
    const category = sql1(`select c."Id" from ben."NeedCategories" c join ben."NeedCategories" p on p."Id" = c."ParentId"
      where c."IsSelectable" and c."IsActive" and (p."Id" = '${APPLIANCES}' or p."ParentId" = '${APPLIANCES}') order by c."Id" limit 1`);
    const caseType = sql1(`select "Id" from ben."CaseTypes" where "IsActive" order by "Id" limit 1`);
    const name = `KPROOF-SRC1 أسرة ${tag}`;
    const family = (await api('POST', '/api/families', admin, familyBody({ fullNameAr: name, caseTypeIds: [caseType], head: familyHead(name) }), [201])).id;
    const need = (await api('POST', `/api/families/${family}/needs`, admin, {
      beneficiaryId: null, categoryId: category, kind: 'Finance', itemId: null, quantity: null, warehouseId: null, receiverName: null,
      receiverNationalId: null, receiverPhone: null, periodType: null, amount: 30, accountId: ctx.cash, expenseCategoryId: categoryId('NEED-AID'),
      description: null, priority: null, neededBy: null, notes: null }, [201])).id;
    await feedNeeds(admin);
    const r = await api('POST', '/api/finance/expenses/from-needs', admin, { needIds: [need] }, [200]);
    eq(r.made.length, 1, `one expense (refused: ${JSON.stringify(r.refused)})`);
    is('Needs', 'need expense', r.made[0].id);
    assertParty('src1 4');
  });

  await s.proof(5, 'Sponsorships: a sponsor payment; a sponsor\'s free money moved to another fund is Manual', async () => {
    const supplierId = (await api('POST', '/api/suppliers', admin, {
      nameAr: `KPROOF-كافل SRC1 ${tag}`, supplierType: 'DonorIndividual', phone: '0105' + String(Math.floor(Math.random() * 9e6) + 1e6),
      email: null, address: null, contactPerson: null, taxNumber: null, notes: note }, [201])).id;
    const sponsorship = (await api('POST', '/api/spn/sponsorships', admin, {
      type: 'Direct',
      sponsorship: { nameAr: `KPROOF-كفالة SRC1 ${tag}`, targetFamilies: null, startDate: today(), endDate: null, notes: null },
      sponsor: { supplierId, share: 'Full', paysIn: 'Cash', durationTypeId: null, amount: null, startDate: today(), endDate: null, notes: null },
    }, [201])).id;
    await api('POST', `/api/spn/sponsorships/${sponsorship}/activate`, admin, undefined, [204]);
    const memberId = (await api('GET', `/api/spn/sponsorships/${sponsorship}`, admin)).members[0].id;
    // Confirmed with an account: posted at once (ADR-PTY-1). Proof 10 reverses the second one; the first stays.
    for (const [what, amount] of [['payment', 100], ['second payment', 50]]) {
      const pay = (await api('POST', `/api/spn/sponsorships/${sponsorship}/payments`, admin,
        { memberId, amount, paidOn: today(), reference: note, notes: null }, [201])).id;
      await api('POST', `/api/spn/payments/${pay}/confirm`, admin, { accountId: ctx.cash }, [204]);
      is('Sponsorships', what, await waitFor(
        () => sql1(`select "Id" from fin."FinancialTransactions" where "SourceSponsorshipDocumentId" = '${pay}'`), `the finance document of the ${what}`));
    }
    const party = sql1(`select "Id" from fin."PartyAccounts" where "PartyType" = 1 and "PartyId" = '${supplierId}'`) || fail('no party account after the posted payment');
    // A move takes only their free money: a program's money leaves its pocket by a transfer with a reason (association_docs#158).
    const gift = (await api('POST', '/api/finance/incomes', admin, { date: today(), amount: 60, accountId: ctx.cash, fundId: GEN, categoryId: categoryId('DONATIONS'),
      paymentMethod: null, sourceSupplierId: supplierId, sourceText: null, reference: null, notes: note, kitchenId: null, seasonId: null }, [201])).id;
    await submit(admin, gift);
    is('Manual', 'donation', gift);
    const move = await api('POST', `/api/finance/party-accounts/${party}/moves`, admin, {
      fromFundId: GEN, fromSponsorshipId: null, toFundId: KIT, toSponsorshipId: null, amount: 60, date: null,
      fromAccountId: ctx.cash, toAccountId: ctx.kitchenCash }, [200]);
    is('Manual', 'party move', move.transferId);
    assertParty('src1 5');
  });

  await s.proof(6, 'Loans: a payout and a collection', async () => {
    const account = await loanAccount(f, admin, { label: 'خزينة SRC1', fund: 2000 });
    const at = await setup(f, admin, 'SRC1');
    const productId = await product(f, admin, { name: 'قرض SRC1', amount: 1000, rate: 0, months: 10 });
    const b = await borrower(f, admin, { ...at, name: 'مقترض SRC1' });
    const loan = await registerLoan(admin, { borrowerId: b.id, productId, projectId: at.project });
    is('Loans', 'payout', await payout(admin, admin, loan, account));
    is('Loans', 'collection', await collect(admin, admin, loan, account, 100));
    assertParty('src1 6');
  });

  await s.proof(7, '«الحركات المالية»: every source filter returns exactly its rows and total; the detail has it; lockedBy is as before', async () => {
    for (const [source, docs] of Object.entries(made)) ok(Object.keys(docs).length > 0, `${source}: this run made one`);
    for (const source of Object.keys(SOURCES)) {
      const { rows, total } = await readAll(T, 'items', { source, from: today() });
      ok(rows.every((r) => r.source === source), `${source}: every row says so`);
      eq(sorted(rows.map((r) => r.id)), sorted(idsOf(source, today())), `${source}: the rows = psql`);
      eq(total, rows.length, `${source}: the total`);
      // The count difference is dated yesterday, outside this list.
      for (const d of all().filter((x) => x.what !== 'count difference')) {
        eq(rows.some((r) => r.id === d.id), d.source === source, `${source} filter: ${d.source} ${d.what}`);
      }
    }
    for (const d of all()) eq((await txn(admin, d.id)).source, d.source, `the detail of ${d.source} ${d.what}`);
    eq((await txn(admin, made.Sponsorships.payment)).lockedBy, 'Sponsorship', 'lockedBy of a sponsor payment');
    eq((await txn(admin, made.Kitchen['other cost'])).lockedBy, 'KitchenCost', 'lockedBy of a kitchen cost');
    eq((await txn(admin, made.Kitchen.receipt)).lockedBy, null, 'lockedBy of a kitchen receipt');
    // With no filter every row still carries one, and the filter narrows together with the others.
    const { rows } = await readAll(T, 'items', { accountId: ctx.cash });
    ok(rows.length > 0 && rows.every((r) => r.source in SOURCES), 'no filter: every row has a source');
    const both = await readAll(T, 'items', { accountId: ctx.cash, source: 'Needs' });
    eq(sorted(both.rows.map((r) => r.id)), sorted([made.Needs['need expense']]), 'source and account together');
  });

  await s.proof(8, '«سجل المستندات»: the same filter in the report and its CSV, with «المصدر» in Arabic', async () => {
    const from = dayOffset(-1); // the count difference too
    for (const [source, { ar }] of Object.entries(SOURCES)) {
      const { rows } = await readAll(REGISTER, 'rows', { source, from });
      ok(rows.every((r) => r.source === source), `${source}: every row says so`);
      eq(sorted(rows.map((r) => r.id)), sorted(idsOf(source, from)), `${source}: the rows = psql`);
      const query = new URLSearchParams({ source, from, to: today(), size: 5000, format: 'csv' });
      const res = await fetch(`${API_URL}${REGISTER}?${query}`, { headers: { Authorization: `Bearer ${admin}` } });
      eq(res.status, 200, `${source}: the CSV`);
      const [head, ...lines] = parseCsv(await res.text()).filter((r) => r.length > 1);
      const column = head.indexOf('المصدر');
      ok(column > 0, `the CSV has «المصدر» (${head.join(' | ')})`);
      eq(lines.length, Math.min(rows.length, 5000), `${source}: the CSV rows`);
      ok(lines.every((r) => r[column] === ar), `${source}: every CSV row says «${ar}»`);
    }
  });

  await s.proof(9, 'an unknown source is 400 with an Arabic message, in the list and in the report', async () => {
    for (const path of [T, REGISTER]) {
      const r = await request('GET', `${path}?source=Bogus`, { token: admin });
      eq(r.status, 400, `${path}?source=Bogus`);
      ok(JSON.stringify(r.data).includes('مصدر الحركة غير معروف'), `the message: ${JSON.stringify(r.data)}`);
    }
  });

  await s.proof(10, 'a reversal keeps its original\'s source, for every source', async () => {
    const originals = {
      Inventory: made.Inventory.receipt, Kitchen: made.Kitchen.receipt, Needs: made.Needs['need expense'],
      Sponsorships: made.Sponsorships['second payment'], Loans: made.Loans.collection, Manual: made.Manual.income,
    };
    for (const [source, id] of Object.entries(originals)) {
      const reversal = await reverse(admin, id, note);
      is(source, 'reversal', reversal);
      eq((await txn(admin, reversal)).source, source, `${source}: the reversal's detail`);
      await submit(admin, reversal);
      ok((await readAll(T, 'items', { source, type: 'Reversal', from: today() })).rows.some((r) => r.id === reversal), `${source}: listed under its filter`);
    }
    assertParty('src1 10');
  });

  await s.proof(11, 'fund scope stays: a kitchen-fund-only accountant sees only that fund\'s documents under every source', async () => {
    const inScope = `"FundId" = '${KIT}' or "ToFundId" = '${KIT}'`;
    for (const source of Object.keys(SOURCES)) {
      const expected = sorted(idsOf(source, today(), inScope));
      eq(sorted((await readAll(T, 'items', { source, from: today() }, ka)).rows.map((r) => r.id)), expected, `${source}: the list`);
      eq(sorted((await readAll(REGISTER, 'rows', { source, from: today() }, ka)).rows.map((r) => r.id)), expected, `${source}: the report`);
    }
    const seen = async (source, id) => (await readAll(T, 'items', { source, from: today() }, ka)).rows.some((r) => r.id === id);
    ok(await seen('Kitchen', made.Kitchen.receipt), 'the kitchen receipt is on the Kitchen fund: seen');
    ok(!(await seen('Inventory', made.Inventory.receipt)), 'the store receipt is on the store\'s fund: not seen');
    eq((await request('GET', `${T}/${made.Inventory.receipt}`, { token: ka })).status, 404, 'nor opened');
  });

  await s.proof(12, 'every document in the database: the source agrees with its links; a reversal with its original, a transfer with the payment it completes', async () => {
    const wrong = sql1(`select count(*) from fin."FinancialTransactions" t left join fin."FinancialTransactions" o on o."Id" = coalesce(t."ReversesTransactionId", t."PartOfTransactionId")
      where not case
        when o."Id" is not null then t."Source" = o."Source"
        when t."SourceSponsorshipDocumentId" is not null then t."Source" = 4
        when t."SourceKitchenCostId" is not null then t."Source" = 2
        when t."SourceReceiptId" is not null then t."Source" in (1, 2)
        when t."Type" = 6 and t."Notes" like 'إغلاق البرنامج:%' then t."Source" = 4 -- the closing of a program: a transfer for each account
        when t."LoanId" is not null then t."Source" = 5
        when exists (select 1 from fin."TransactionNeeds" n where n."TransactionId" = t."Id") then t."Source" = 3
        else t."Source" = 6 end`);
    log(`  by source: ${sql(`select "Source" || ': ' || count(*) from fin."FinancialTransactions" group by "Source" order by "Source"`).split('\n').join(', ')}`);
    eq(wrong, '0', 'documents whose source disagrees with their links');
  });

  await s.proof(13, 'linked documents left at 6 by the previous version, and their reversals, are filled; manual ones stay and a second run changes nothing (rolled back)', async () => {
    const linked = all().filter((d) => d.source !== 'Manual');
    const list = (docs) => docs.map((d) => `'${d.id}'`).join(', ');
    const out = sqlScript(`
BEGIN;
DO $$ BEGIN PERFORM fin.fill_transaction_sources(); END $$;
UPDATE fin."FinancialTransactions" SET "Source" = 6 WHERE "Id" IN (${list(linked)});
SELECT 'filled ' || fin.fill_transaction_sources();
SELECT 'again ' || fin.fill_transaction_sources();
SELECT "Id" || ' ' || "Source" FROM fin."FinancialTransactions" WHERE "Id" IN (${list(all())});
ROLLBACK;
`);
    const got = Object.fromEntries(out.split('\n').map((l) => l.trim().split(' ')));
    eq(got.filled, linked.length, 'every linked document, and nothing else');
    eq(got.again, 0, 'a second run');
    for (const d of all()) eq(got[d.id], SOURCES[d.source].value, `${d.source} ${d.what}`);
  });

  await s.proof(14, 'the migration\'s WARNING counts store receipts with no Inventory row, and those of a warehouse taken off the kitchen list (rolled back)', async () => {
    const file = readdirSync(MIGRATIONS).find((n) => /^\d{14}_SRCFillSources\.cs$/.test(n)) ?? fail('the SRCFillSources migration is missing');
    const block = readFileSync(join(MIGRATIONS, file), 'utf8').match(/DO \$unsure\$[\s\S]*?END \$unsure\$;/)?.[0] ?? fail('the counting block is not in the migration');
    ok(block.includes('RAISE WARNING'), 'it warns');
    // The migration's own block, raising an error instead: psql's error text reaches this script, a warning doesn't.
    const counts = (before) => {
      try {
        sqlScript(`BEGIN;\n${before}\n${block.replace('RAISE WARNING', 'RAISE EXCEPTION')}\nROLLBACK;`);
        return [0, 0]; // nothing to warn about
      } catch (e) {
        const m = /may be kitchen: (\d+) with no Inventory row, (\d+) whose warehouse/.exec(e.message);
        if (!m) throw e;
        return [Number(m[1]), Number(m[2])];
      }
    };
    const [noRow, wasKitchen] = counts('');
    log(`  now: ${noRow} with no Inventory row, ${wasKitchen} of a warehouse taken off the list`);
    const after = counts(`
UPDATE fin."FinancialTransactions" SET "SourceReceiptId" = gen_random_uuid() WHERE "Id" = '${made.Inventory.receipt}';
UPDATE fin."FinancialTransactions" SET "Source" = 1 WHERE "Id" IN ('${made.Kitchen.receipt}', '${made.Kitchen.return}');
DELETE FROM kit."KitchenWarehouses" WHERE "WarehouseId" = '${ctx.kitchen}';`);
    eq(after[0] - noRow, 1, 'the receipt whose Inventory row is gone');
    eq(after[1] - wasKitchen, 2, 'the receipt and the return of the warehouse taken off the list');
    eq(stored(made.Kitchen.receipt), SOURCES.Kitchen.value, 'rolled back');
  });

  return s.results;
}
