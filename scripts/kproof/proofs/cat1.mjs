// CAT1 (ticket 137): «مشتريات المخزن», «مشتريات المطبخ» and «تكاليف تشغيل المطبخ» post on any fund, and a purchase gets the store
// or the kitchen category from where it came from, never from the kind of its fund.
// Each run makes its own KPROOF data. "The user fund" is a fund opened through the API (kind Other).
//
//   0  setup: the user fund, a cash account on it and on the General and Kitchen funds, four warehouses and an item
//   1  the user fund serves the store: a vendor receipt into it: a STORE-PURCH draft, not flagged, posted with the category it came with
//   2  the user fund serves the kitchen: the same into a warehouse of «مخازن المطبخ»: KITCHEN-PURCH
//   3  a «تكلفة أخرى» of a production line on the user fund: KITCHEN-OTHER
//   4  the fund does not decide: with the Kitchen fund serving the store, STORE-PURCH; with none serving the kitchen, KITCHEN-PURCH
//   5  a loan category is refused on the user fund and on the General fund, and still posts on the loan fund
//   6  the picker: the user fund is offered the three and no loan category
//   7  a category the user made for the Kitchen fund keeps its setting: accepted there, refused and not offered elsewhere
//   8  the data migration on rows as they were before it, rolled back: only the three change, a second run changes nothing,
//      and Down puts them back
// Every money proof ends with the balance and party checks (0 rows each).
import { readdirSync, readFileSync } from 'node:fs';
import { join } from 'node:path';
import { api, dayOffset, eq, fail, log, ok, REPO, sql1, suite, today, waitFor } from './lib.mjs';
import { balanceOf, categoryId, createAccount, expectError, expense, financeFixture, FUND, serveModule, sqlScript, submit, txn, fundOf } from './finlib.mjs';
import { loanAccount } from './loanlib.mjs';
import { assertParty } from './pty.mjs';

const T = '/api/finance/transactions';
const THREE = ['KITCHEN-OTHER', 'KITCHEN-PURCH', 'STORE-PURCH'];
const MIGRATIONS = join(REPO, 'src', 'Modules', 'Finance', 'Finance.Infrastructure', 'Persistence', 'Migrations');

/** The Up and the Down statement of the data migration, read from its file: the proof runs what production runs. */
function migrationSql() {
  const file = readdirSync(MIGRATIONS).find((n) => n.endsWith('_PurchaseCategoriesAnyFund.cs')) ?? fail('the migration file is not there');
  const blocks = [...readFileSync(join(MIGRATIONS, file), 'utf8').matchAll(/"""\r?\n([\s\S]*?)"""/g)].map((m) => m[1]);
  eq(blocks.length, 2, 'the migration has one Up and one Down statement');
  return { up: blocks[0], down: blocks[1] };
}

export default async function cat1(f) {
  const s = suite('cat1');
  const { admin } = f.tokens;
  const { tag } = f;
  const note = `KPROOF-CAT1 ${tag}`;
  const fin = await financeFixture(f, { scoped: true });
  const fm = fin.tokens.financemanager;
  const GEN = FUND.general();
  const KIT = FUND.kitchen();
  const ctx = {};

  /** What the database holds of a document: its category code, its fund and whether it is flagged. */
  const stored = (id) => sql1(`select coalesce(c."Code", '-') || ' ' || t."FundId" || ' ' || t."NeedsReview"
    from fin."FinancialTransactions" t left join fin."TransactionCategories" c on c."Id" = t."CategoryId" where t."Id" = '${id}'`);
  const isDraft = async (id, code, fundId, what) => {
    eq(stored(id), `${code} ${fundId} false`, `${what}: the category, the fund, not flagged`);
    eq((await txn(admin, id)).status, 'Draft', `${what}: a Draft`);
  };
  /** Puts a system draft on `accountId` (an account of its own fund), changing nothing else, and posts it. */
  const post = async (id, accountId, code, what) => {
    const d = await txn(admin, id);
    const before = balanceOf(accountId);
    await api('PUT', `${T}/${id}`, admin, {
      date: d.date, amount: d.amount, accountId, categoryId: d.categoryId, paymentMethod: null, sourceSupplierId: d.sourceSupplierId,
      sourceText: d.sourceText, payeeSupplierId: d.payeeSupplierId, payeeFamilyId: d.payeeFamilyId, payeeText: d.payeeText,
      reference: d.reference, notes: d.notes, fromAccountId: null, toAccountId: null }, [204]);
    await submit(admin, id);
    eq((await txn(admin, id)).status, 'Approved', `${what}: posted`);
    eq(stored(id).split(' ')[0], code, `${what}: posted under the category it came with`);
    eq(balanceOf(accountId), before - d.amount, `${what}: the money left the account`);
  };
  const receiptDraft = async (warehouseId, qty, what) => {
    const receipt = await f.receipt(warehouseId, [[ctx.item, qty, 10]]);
    return waitFor(() => sql1(`select "Id" from fin."FinancialTransactions" where "SourceReceiptId" = '${receipt}'`), `the finance draft of ${what}`);
  };
  const lookup = (fundId) => api('GET', `/api/finance/lookups/categories?fundId=${fundId}`, fm);
  const incomeBody = (accountId, code) => ({
    date: today(), amount: 5, accountId, fundId: fundOf(accountId), categoryId: categoryId(code), paymentMethod: null, sourceSupplierId: null, sourceText: 'KPROOF',
    reference: null, notes: note, kitchenId: null, seasonId: null });
  const expenseBody = (accountId, code) => ({
    date: today(), amount: 5, accountId, fundId: fundOf(accountId), categoryId: categoryId(code), paymentMethod: null, payeeSupplierId: null, payeeFamilyId: null,
    payeeText: 'KPROOF', reference: null, notes: note, kitchenId: null, seasonId: null });

  await s.proof(0, 'setup: a fund opened by the user, three cash accounts, and a store and a kitchen warehouse on funds of every kind', async () => {
    ctx.fund = (await api('POST', '/api/finance/funds', fm, { code: `CAT1${tag}`.slice(0, 20), nameAr: `KPROOF-صندوق CAT1 ${tag}`, notes: null }, [201])).id;
    eq(sql1(`select "Kind" || ' ' || "IsSystem" from fin."Funds" where "Id" = '${ctx.fund}'`), '3 false', 'not General, Kitchen or Loan');
    ctx.cash = await createAccount(fm, { nameAr: `KPROOF-CAT1 خزينة ${tag}`, fundId: ctx.fund, opening: 1000 });
    ctx.generalCash = await createAccount(fm, { nameAr: `KPROOF-CAT1 خزينة العام ${tag}`, fundId: GEN, opening: 1000 });
    ctx.kitchenCash = await createAccount(fm, { nameAr: `KPROOF-CAT1 خزينة المطبخ ${tag}`, fundId: KIT, opening: 1000 });
    const warehouse = async (nameAr, kitchen) => {
      const r = await api('POST', '/api/inventory/warehouses', admin, {
        code: null, nameAr: `KPROOF-CAT1 ${nameAr} ${tag}`, warehouseType: 'Main', categoryId: '0193a000-0000-7000-8000-00000000c001', address: null, notes: note });
      const id = r.id ?? r;
      if (kitchen) await api('POST', '/api/kitchen/warehouses', admin, { warehouseId: id, makeDefault: false });
      return id;
    };
    ctx.store = await warehouse('مخزن', false);
    ctx.kitchen = await warehouse('مخزن مطبخ', true);
    ctx.item = await f.product('CAT1');
    assertParty('cat1 0');
  });

  await s.proof(1, 'a purchase into a store on the user fund: a STORE-PURCH draft, posted without changing its category', async () => {
    const back = await serveModule(admin, ctx.fund, 'Inventory');
    const id = await receiptDraft(ctx.store, 4, 'the store receipt');
    await back();
    await isDraft(id, 'STORE-PURCH', ctx.fund, 'the store receipt');
    await post(id, ctx.cash, 'STORE-PURCH', 'the store receipt');
    assertParty('cat1 1');
  });

  await s.proof(2, 'a purchase into a kitchen warehouse on the user fund: a KITCHEN-PURCH draft, posted without changing its category', async () => {
    ctx.giveBack = await serveModule(admin, ctx.fund, 'Kitchen'); // for proof 3 too
    const id = await receiptDraft(ctx.kitchen, 3, 'the kitchen receipt');
    await isDraft(id, 'KITCHEN-PURCH', ctx.fund, 'the kitchen receipt');
    await post(id, ctx.cash, 'KITCHEN-PURCH', 'the kitchen receipt');
    assertParty('cat1 2');
  });

  await s.proof(3, 'a «تكلفة أخرى» of a production line on the user fund: a KITCHEN-OTHER draft, posted without changing its category', async () => {
    const meal = (await api('POST', '/api/kitchen/meals', admin, {
      nameAr: `KPROOF-CAT1 وجبة ${tag}`, categoryId: null, unitLabel: 'وجبة', shelfLife: 6, shelfLifeUnit: 'Hours', description: note })).id;
    const version = (await api('POST', `/api/kitchen/meals/${meal}/recipe-versions`, admin, {
      nameAr: 'وصفة CAT1', mode: 'PerMeal', yieldServings: 1, copyFromVersionId: null })).id;
    await api('POST', `/api/kitchen/recipe-versions/${version}/ingredients`, admin, { itemId: ctx.item, uomId: null, qty: 0.1, notes: null });
    await api('POST', `/api/kitchen/recipe-versions/${version}/activate`, admin, {});
    const line = await api('POST', '/api/kitchen/production-lines', admin, {
      mealId: meal, servings: 5, plannedDate: dayOffset(1), recipeVersionId: null, sponsorSupplierId: null, warehouseId: ctx.kitchen,
      nameAr: null, notes: note }, [201]);
    const cost = (await api('POST', `/api/kitchen/production-lines/${line.id}/other-costs`, admin, {
      nameAr: 'عمالة', unitAmount: 12, quantity: 1, note }, [201])).id;
    const id = await waitFor(
      () => sql1(`select "Id" from fin."FinancialTransactions" where "SourceKitchenCostId" = '${cost}'`), 'the finance draft of the kitchen cost');
    await ctx.giveBack();
    await isDraft(id, 'KITCHEN-OTHER', ctx.fund, 'the kitchen cost');
    await post(id, ctx.cash, 'KITCHEN-OTHER', 'the kitchen cost');
    assertParty('cat1 3');
  });

  await s.proof(4, 'the fund does not decide: a store receipt on the Kitchen fund gets STORE-PURCH, a kitchen receipt on the General fund KITCHEN-PURCH', async () => {
    const kitchenBack = await serveModule(admin, KIT, null); // no fund serves the kitchen now: the General fund pays
    const storeBack = await serveModule(admin, KIT, 'Inventory');
    const store = await receiptDraft(ctx.store, 2, 'the store receipt on the Kitchen fund');
    const kitchen = await receiptDraft(ctx.kitchen, 2, 'the kitchen receipt on the General fund');
    await storeBack();
    await kitchenBack();
    await isDraft(store, 'STORE-PURCH', KIT, 'the store receipt on the Kitchen fund');
    await post(store, ctx.kitchenCash, 'STORE-PURCH', 'the store receipt on the Kitchen fund');
    await isDraft(kitchen, 'KITCHEN-PURCH', GEN, 'the kitchen receipt on the General fund');
    await post(kitchen, ctx.generalCash, 'KITCHEN-PURCH', 'the kitchen receipt on the General fund');
    assertParty('cat1 4');
  });

  await s.proof(5, 'a loan category: 409 on the user fund and on the General fund, still posted on the loan fund', async () => {
    for (const accountId of [ctx.cash, ctx.generalCash]) {
      await expectError('POST', '/api/finance/incomes', fm, incomeBody(accountId, 'LOAN-DONATIONS'), 409, 'Finance.CategoryMismatch');
      await expectError('POST', '/api/finance/incomes', fm, incomeBody(accountId, 'LOAN-REPAY'), 409, 'Finance.CategoryMismatch');
      await expectError('POST', '/api/finance/expenses', fm, expenseBody(accountId, 'LOAN-PAYOUT'), 409, 'Finance.CategoryMismatch');
    }
    const loanCash = await loanAccount(f, fm, { label: 'خزينة CAT1', fund: 100 }); // a posted LOAN-DONATIONS income
    eq(balanceOf(loanCash), 100, 'the loan donation is on the loan fund');
    assertParty('cat1 5');
  });

  await s.proof(6, 'the category picker of the user fund offers the three and no loan category', async () => {
    const offered = await lookup(ctx.fund);
    for (const code of THREE) eq(offered.find((c) => c.code === code)?.appliesTo, 'AnyFund', `${code} offered on the user fund`);
    ok(!offered.some((c) => c.appliesTo === 'Loan' || c.code.startsWith('LOAN-')), 'no loan category on the user fund');
    ok(!(await lookup(GEN)).some((c) => c.appliesTo === 'Loan'), 'nor on the General fund');
    const loans = (await lookup(FUND.loan())).map((c) => c.code);
    for (const code of ['LOAN-PAYOUT', 'LOAN-REPAY', 'LOAN-DONATIONS']) ok(loans.includes(code), `${code} offered on the loan fund`);
  });

  await s.proof(7, 'a category the user made for the Kitchen fund keeps its setting: accepted there, refused and not offered elsewhere', async () => {
    ctx.userCode = `C1K${tag}`;
    const id = (await api('POST', '/api/finance/categories', fm, {
      code: ctx.userCode, nameAr: `KPROOF-بند للمطبخ ${tag}`, direction: 'Expense', appliesTo: 'Kitchen', parentId: null }, [201])).id;
    const own = (await api('GET', '/api/finance/categories', fm)).find((c) => c.id === id);
    eq(`${own?.appliesTo} ${own?.isSystem}`, 'Kitchen false', 'its setting');
    for (const accountId of [ctx.cash, ctx.generalCash]) {
      await expectError('POST', '/api/finance/expenses', fm, expenseBody(accountId, ctx.userCode), 409, 'Finance.CategoryMismatch');
    }
    await submit(fm, await expense(fm, { accountId: ctx.kitchenCash, amount: 5, category: ctx.userCode, notes: note }));
    ok(!(await lookup(ctx.fund)).some((c) => c.id === id), 'not offered on the user fund');
    ok((await lookup(KIT)).some((c) => c.id === id), 'offered on the Kitchen fund');
    assertParty('cat1 7');
  });

  await s.proof(8, 'the data migration on the old rows (rolled back): the three change, no other category does, a second run writes nothing, Down restores', async () => {
    const three = THREE.map((c) => `'${c}'`).join(', ');
    const setting = `select string_agg("Code" || '=' || "AppliesTo", ' ' order by "Code") from fin."TransactionCategories" where "Code" in (${three});`;
    // Every other category, the user's included, with its row version: an UPDATE that rewrites a row moves its ctid.
    const others = `select md5(string_agg("Id"::text || "AppliesTo" || ctid, ' ' order by "Id")) from fin."TransactionCategories" where "Code" not in (${three});`;
    const versions = `select string_agg(ctid::text, ' ' order by "Code") from fin."TransactionCategories" where "Code" in (${three});`;
    const { up, down } = migrationSql();
    const old = `update fin."TransactionCategories" set "AppliesTo" = case "Code" when 'STORE-PURCH' then 1 else 2 end where "Code" in (${three});`;
    const [before, was, now, first, second, after, back, last] = sqlScript(['begin;', others, old, setting, up, setting, versions, up, versions, others,
      down, setting, others, 'rollback;'].join('\n')).split('\n');
    eq(was, 'KITCHEN-OTHER=2 KITCHEN-PURCH=2 STORE-PURCH=1', 'the old settings');
    eq(now, 'KITCHEN-OTHER=0 KITCHEN-PURCH=0 STORE-PURCH=0', 'after Up: any fund');
    eq(second, first, 'a second Up writes no row');
    eq(after, before, 'no other category was written');
    eq(back, was, 'after Down: the old settings');
    eq(last, before, 'nor by Down');
    const live = sqlScript(setting);
    eq(live, now, 'this database has the new settings');
    log(`  ${live}`);
  });

  return s.results;
}
