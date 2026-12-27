// association_docs#131 (stories 13 and 16): «حفظ كمسودة» works before the user has everything, and «حفظ بلا صرف» works before the
// paying account is chosen. A Draft may have no account, no category and no amount; submit asks for each and posts nothing.
//
//   0  setup: an account of the general fund, one of another fund, a loan account
//   1  an income, an expense and a transfer with a date alone: Drafts on the general fund, with no effect on any figure
//   2  what a Draft does carry is still checked: date, account, category, method, party, a negative amount
//   3  submit asks for the amount, then the account, then the category; it posts once all are there, and the fund follows the account
//   4  a Draft that had an account may lose it: it keeps its fund; a transfer keeps the side it has
//   5  who may not use the general fund must choose the account first; with one, the Draft is on that account's fund
//   6  the lists, the fund's page and the accounts read an incomplete Draft; it is cancelled like any other, and never comes back
//   7  the database: an incomplete document in any other status is refused
//   8  a loan's payout with no account waits; it is posted with one of the loan fund's accounts, by the loan's own post
// Every step that posts ends with the balance, loan and party checks at 0 rows.
import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { api, dayOffset, eq, fail, REPO, sql1, suite, today, userToken } from './lib.mjs';
import {
  assertLoanConsistent, balanceOf, categoryId, createAccount, expectError, financeFixture, FUND, ledgerRows, sqlScript, submit, txn, fundOf,
} from './finlib.mjs';
import { borrower, loanAccount, LOAN, loanRow, product, registerLoan, setup } from './loanlib.mjs';

const T = '/api/finance/transactions';
const L = '/api/finance/loans';
const PARTY_CHECK = readFileSync(join(REPO, 'scripts', 'kproof', 'sql', 'fin_party_check.sql'), 'utf8');

const EMPTY = { amount: 0, accountId: null, categoryId: null, paymentMethod: null, reference: null, notes: 'KPROOF' };
const incomeBody = (extra = {}) => ({ date: today(), ...EMPTY, sourceSupplierId: null, sourceText: null, ...extra });
const expenseBody = (extra = {}) => ({ date: today(), ...EMPTY, payeeSupplierId: null, payeeFamilyId: null, payeeText: null, ...extra });
const transferBody = (extra = {}) => ({ date: today(), amount: 0, fromAccountId: null, toAccountId: null, paymentMethod: null, reference: null, notes: 'KPROOF', ...extra });

export default async function dft1(f) {
  const s = suite('dft1');
  const { admin } = f.tokens;
  const fin = await financeFixture(f, { scoped: true, loans: true });
  const fm = fin.tokens.financemanager;
  const acc = fin.tokens.accountant;
  const general = FUND.general();
  const ctx = {};

  const checks = (label) => {
    assertLoanConsistent(label);
    eq(sqlScript(PARTY_CHECK), '', `${label}: fin_party_check.sql`);
  };
  const make = async (kind, body, token = acc) => (await api('POST', `/api/finance/${kind}`, token, body, [201])).id;
  const edit = (id, body, expected = [204]) => api('PUT', `${T}/${id}`, acc, body, expected);
  const stands = async (id, text, label) => {
    const d = await txn(fm, id);
    eq(`${d.status} ${d.fundId} ${d.amount} ${d.accountId} ${d.categoryId} ${d.fromAccountId} ${d.toAccountId} ${d.toFundId}`, text, label);
    eq(ledgerRows(id), 0, `${label}: nothing posted`);
  };

  await s.proof(0, 'Setup: an account of the general fund, one of another fund, a funded loan account', async () => {
    ctx.other = (await api('POST', '/api/finance/funds', fm, { code: `DFT${f.tag}`.slice(0, 20), nameAr: `KPROOF-صندوق DFT ${f.tag}`, notes: 'KPROOF' }, [201])).id;
    ctx.cash = await createAccount(fm, { nameAr: `KPROOF-خزينة DFT ${f.tag}`, fundId: general, opening: 1000, date: dayOffset(-20) });
    ctx.away = await createAccount(fm, { nameAr: `KPROOF-خزينة أخرى DFT ${f.tag}`, fundId: ctx.other, opening: 1000, date: dayOffset(-20) });
    ctx.base = await setup(f, fm, 'DFT');
    ctx.product = await product(f, fm, { name: 'DFT 1200', amount: 1200, rate: 0, months: 12 });
    ctx.loanAccount = await loanAccount(f, fm, { label: 'خزينة قروض DFT', fund: 5000, date: dayOffset(-20) });
    checks('dft1 0');
  });

  await s.proof(1, 'A date alone makes a Draft income, expense and transfer on the general fund; no balance moves', async () => {
    const before = `${balanceOf(ctx.cash)} ${balanceOf(ctx.away)}`;
    ctx.income = await make('incomes', incomeBody());
    ctx.expense = await make('expenses', expenseBody());
    ctx.transfer = await make('transfers', transferBody());
    for (const id of [ctx.income, ctx.expense, ctx.transfer]) await stands(id, `Draft ${general} 0 null null null null null`, 'a date alone');
    ctx.oneSide = await make('transfers', transferBody({ toAccountId: ctx.away, amount: 5 }));
    await stands(ctx.oneSide, `Draft ${general} 5 null null null ${ctx.away} ${general}`, 'the receiving account alone');
    eq((await txn(fm, ctx.oneSide)).isInterFund, false, 'one fund, wherever the account is');
    eq(`${balanceOf(ctx.cash)} ${balanceOf(ctx.away)}`, before, 'the balances');
    checks('dft1 1');
  });

  await s.proof(2, 'What the Draft carries is still checked at once', async () => {
    const e = (body, status, code) => expectError('POST', '/api/finance/expenses', acc, expenseBody(body), status, code);
    await e({ date: dayOffset(1) }, 400, 'Finance.FutureDate');
    await e({ amount: -1 }, 400);
    await e({ amount: 1.234 }, 400);
    await e({ accountId: '00000000-0000-0000-0000-000000000001' }, 404, 'Finance.AccountNotFound');
    await e({ categoryId: '00000000-0000-0000-0000-000000000001' }, 404, 'Finance.CategoryNotFound');
    await e({ categoryId: categoryId('DONATIONS') }, 409, 'Finance.CategoryMismatch');
    await e({ categoryId: categoryId('LOAN-PAYOUT'), fundId: FUND.loan() }, 409, 'Finance.SystemCategory');
    await e({ accountId: ctx.cash, paymentMethod: 'Cheque' }, 409, 'Finance.PaymentMethodMismatch');
    await e({ payeeSupplierId: '00000000-0000-0000-0000-000000000001' }, 404, 'Finance.SupplierNotFound');
    await expectError('POST', '/api/finance/transfers', acc, transferBody({ fundId: fundOf(ctx.cash), fromAccountId: ctx.cash, toAccountId: ctx.cash }), 400, 'Finance.SameAccount');
  });

  await s.proof(3, 'Submit asks for the amount, the account and the category in turn, then posts; the fund is the one picked, whatever the account', async () => {
    const send = (code) => expectError('POST', `${T}/${ctx.expense}/submit`, fm, undefined, 409, code);
    await send('Finance.AmountRequired');
    await edit(ctx.expense, expenseBody({ amount: 40 }));
    await send('Finance.AccountRequired');
    await edit(ctx.expense, expenseBody({ amount: 40, accountId: ctx.away }));
    await stands(ctx.expense, `Draft ${general} 40 ${ctx.away} null null null null`, 'the account does not change the fund');
    await edit(ctx.expense, expenseBody({ amount: 40, accountId: ctx.away, fundId: ctx.other }));
    await stands(ctx.expense, `Draft ${ctx.other} 40 ${ctx.away} null null null null`, 'the fund is the one picked');
    await send('Finance.CategoryRequired');
    await edit(ctx.expense, expenseBody({ amount: 40, accountId: ctx.away, categoryId: categoryId('GENERAL-EXP') }));
    const before = balanceOf(ctx.away);
    await submit(fm, ctx.expense);
    eq(balanceOf(ctx.away), before - 40, 'posted once, on the account');
    eq((await txn(fm, ctx.expense)).status, 'Approved', 'posted');

    const t = (code) => expectError('POST', `${T}/${ctx.oneSide}/submit`, fm, undefined, 409, code);
    await t('Finance.AccountRequired');
    await edit(ctx.oneSide, { ...expenseBody({ amount: 5 }), fromAccountId: ctx.cash, toAccountId: ctx.away });
    eq((await txn(fm, ctx.oneSide)).isInterFund, false, 'still one fund');
    await submit(fm, ctx.oneSide);
    eq(ledgerRows(ctx.oneSide), 2, 'two ledger rows');
    eq(sql1(`select string_agg(distinct "FundId"::text, ',') from fin."MoneyLedger" where "TransactionId" = '${ctx.oneSide}'`), general, 'both of its fund');
    checks('dft1 3');
  });

  await s.proof(4, 'A Draft may lose its account: it keeps its fund, and a transfer the side it has', async () => {
    const id = await make('expenses', expenseBody({ amount: 10, accountId: ctx.away, fundId: ctx.other, categoryId: categoryId('GENERAL-EXP') }));
    await edit(id, expenseBody({ amount: 10 }));
    await stands(id, `Draft ${ctx.other} 10 null null null null null`, 'it waits where it was');
    const move = await make('transfers', transferBody({ amount: 5, fundId: ctx.other, fromAccountId: ctx.away, toAccountId: ctx.cash }));
    await edit(move, { ...expenseBody({ amount: 5 }), fromAccountId: ctx.away, toAccountId: null });
    await stands(move, `Draft ${ctx.other} 5 null null ${ctx.away} null null`, 'the paying side stays');
    checks('dft1 4');
  });

  await s.proof(5, 'Without the general fund: 409 until a fund is picked, then the Draft is on it', async () => {
    const kitchen = FUND.kitchen();
    const box = await createAccount(fm, { nameAr: `KPROOF-خزينة مطبخ DFT ${f.tag}`, fundId: kitchen });
    const scoped = fin.tokens.kitchenaccountant;
    await expectError('POST', '/api/finance/expenses', scoped, expenseBody({ amount: 3 }), 409, 'Finance.FundRequired');
    await expectError('POST', '/api/finance/transfers', scoped, transferBody({ toAccountId: box }), 409, 'Finance.FundRequired');
    const id = await make('expenses', expenseBody({ accountId: box, fundId: kitchen }), scoped);
    await stands(id, `Draft ${kitchen} 0 ${box} null null null null`, 'on the kitchen fund');
  });

  await s.proof(6, 'The pages that list Drafts read them, and one is cancelled like any other', async () => {
    const list = await api('GET', `${T}?status=Draft&fundId=${general}&size=200`, fm);
    if (!list.items.some((d) => d.id === ctx.income && d.accountId === null && d.categoryId === null && d.amount === 0)) fail('the register');
    if (!list.items.some((d) => d.id === ctx.transfer)) fail('the transfer in the register');
    const funds = await api('GET', '/api/finance/funds', fm);
    if (!((funds.items ?? funds).find((x) => x.id === general).waitingCount >= 2)) fail('the fund counts them');
    for (const path of [`/api/finance/funds/${general}/documents`, '/api/finance/accounts', `${T}/${ctx.transfer}`, `${T}/${ctx.income}/history`]) await api('GET', path, fm);
    await api('POST', `${T}/${ctx.transfer}/cancel`, acc, { reason: 'KPROOF' }, [204]);
    await stands(ctx.transfer, `Cancelled ${general} 0 null null null null null`, 'cancelled');
    await expectError('POST', `${T}/${ctx.transfer}/submit`, fm, undefined, 409, 'Finance.InvalidTransition');
  });

  await s.proof(7, 'The database refuses an incomplete document in any other status', async () => {
    const refused = (id, change, name) => {
      const out = sqlScript(`do $$ begin
        update fin."FinancialTransactions" set ${change} where "Id" = '${id}';
        raise exception 'saved' using errcode = 'P0002';
      exception when check_violation then null; end $$; select 'refused';`);
      eq(out, 'refused', name);
    };
    refused(ctx.income, `"Status" = 3, "Amount" = 5`, 'posted with no account');
    refused(ctx.expense, `"Amount" = 0`, 'posted with no amount');
    refused(ctx.oneSide, `"ToAccountId" = null`, 'a posted transfer with one side');
    refused(ctx.oneSide, `"ToAccountId" = "FromAccountId"`, 'the same account twice');
  });

  await s.proof(8, 'A loan\'s payout with no account waits, and its own post pays it from an account of the loan fund', async () => {
    const newLoan = async (name) => registerLoan(acc, {
      borrowerId: (await borrower(f, acc, { center: ctx.base.center, village: ctx.base.village, name })).id, productId: ctx.product, projectId: ctx.base.project });
    const none = { accountId: null, date: null, method: null, reference: null };
    const loan = await newLoan('بلا حساب');
    await expectError('POST', `${L}/${loan}/payout`, acc, none, 400); // «صرف» still needs the account
    const r = await api('POST', `${L}/${loan}/payout`, acc, { ...none, asDraft: true }, [201]);
    await stands(r.transactionId, `Draft ${FUND.loan()} 1200 null ${categoryId('LOAN-PAYOUT')} null null null`, 'it waits on the loan fund');
    eq(loanRow(loan).status, LOAN.PayoutPending, 'the loan waits');
    eq((await api('GET', `${L}/${loan}`, fm)).payoutAccountId, null, 'the loan\'s window knows it has no account');

    const post = `${L}/${loan}/payout/post`;
    await expectError('POST', post, acc, undefined, 409, 'Finance.AccountRequired');
    await expectError('POST', post, acc, { accountId: null }, 409, 'Finance.AccountRequired');
    await expectError('POST', post, acc, { accountId: ctx.cash }, 409, 'Finance.InsufficientBalance'); // any account may pay; this one has too little
    await expectError('POST', post, await userToken(admin, fin.users.kitchenaccountant), { accountId: ctx.loanAccount }, 404, 'Loan.NotFound'); // not his fund
    await stands(r.transactionId, `Draft ${FUND.loan()} 1200 null ${categoryId('LOAN-PAYOUT')} null null null`, 'a refused post changes nothing');
    const before = balanceOf(ctx.loanAccount);
    await api('POST', post, acc, { accountId: ctx.loanAccount }, [201]);
    eq(balanceOf(ctx.loanAccount), before - 1200, 'paid from the account');
    eq(loanRow(loan).status, LOAN.Active, 'the loan is Active');

    // Another way: the account set on the document, then the post without one.
    const second = await newLoan('حساب لاحق');
    const doc = (await api('POST', `${L}/${second}/payout`, acc, { ...none, asDraft: true }, [201])).transactionId;
    const d = await txn(fm, doc);
    const keep = expenseBody({ amount: 1200, categoryId: d.categoryId, payeeText: d.payeeText, reference: d.reference, notes: d.notes });
    await edit(doc, { ...keep, notes: 'KPROOF still waiting' });
    await edit(doc, { ...keep, accountId: ctx.loanAccount });
    await api('POST', `${L}/${second}/payout/post`, acc, undefined, [201]);
    eq(loanRow(second).status, LOAN.Active, 'the second loan is Active');
    checks('dft1 8');
  });

  return s.results;
}
