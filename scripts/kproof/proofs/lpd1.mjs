// association_docs#154 (choice 16): a loan's payout may wait as a Draft «صرف». POST /loans/{id}/payout with asDraft makes the document and
// posts nothing; POST /loans/{id}/payout/post posts it. The document is a normal Draft of the transactions list.
//
//   0  setup: a product, funded loan accounts
//   1  without asDraft (absent or false) the payout is what it was: posted at once, and a refusal leaves no document
//   2  asDraft: the Draft and its fields, the loan PayoutPending, no money moved, not even when the account is short; the loan's detail
//   3  asDraft keeps every other rule: account, fund, date, method, the loan's status; two at once make one document
//   4  the post: permission 403, scope 404, a loan with nothing waiting 409, then the loan is Active with its schedule
//   5  a refused post (balance, a closed day) leaves the loan and the Draft as they were
//   6  the Draft in the transactions list: found there, posted there by who holds Transactions.Submit
//   7  discarding it returns the loan to Draft, and it can be paid out again; cancelling the loan cancels it
//   8  editing it: account in the loan fund and date yes; amount, category, fund and party no
//   9  two posts at once give one posting; so do a post here and a post in the list
//  10  a post and a discard (or the loan's cancel) at once end in one of the two states, never between them; no 40P01
// Every step that changes a loan ends with the balance, loan and party checks at 0 rows.
import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { api, dayOffset, eq, ok, REPO, sql1, suite, userToken } from './lib.mjs';
import {
  apiLogCount, assertLoanConsistent, balanceOf, categoryId, concurrently, createAccount, expectError, financeFixture, FUND, grantPermission, income, ledgerRows,
  setFundAccess, sqlScript, submit, txn,
} from './finlib.mjs';
import { borrower, loanAccount, LOAN, loanRow, product, registerLoan, setup } from './loanlib.mjs';
import { attempt, newUser } from './rvlib.mjs';

const L = '/api/finance/loans';
const T = '/api/finance/transactions';
const PARTY_CHECK = readFileSync(join(REPO, 'scripts', 'kproof', 'sql', 'fin_party_check.sql'), 'utf8');
const NOWHERE = '00000000-0000-0000-0000-000000000001';

const count = (q) => Number(sql1(`select count(*) from ${q}`));
const documents = (loan) => count(`fin."FinancialTransactions" where "LoanId" = '${loan}'`);
const installments = (loan) => count(`fin."LoanInstallments" where "LoanId" = '${loan}'`);
/** Every column of the loan and of its document, but the time of the last save. */
const image = (loan) => sql1(`select jsonb_build_object(
  'loan', (select to_jsonb(l) - 'UpdatedAtUtc' from fin."Loans" l where l."Id" = '${loan}'),
  'documents', (select jsonb_agg(to_jsonb(t) - 'UpdatedAtUtc' order by t."Id") from fin."FinancialTransactions" t where t."LoanId" = '${loan}'))::text`);

export default async function lpd1(f) {
  const s = suite('lpd1');
  const { admin, cook } = f.tokens;
  const fin = await financeFixture(f, { loans: true });
  const fm = fin.tokens.financemanager;
  const acc = fin.tokens.accountant;
  const officer = fin.tokens.loansofficer;
  const loanFund = FUND.loan();
  const ctx = {};

  const checks = (label) => {
    assertLoanConsistent(label);
    eq(sqlScript(PARTY_CHECK), '', `${label}: fin_party_check.sql`);
  };
  const body = (accountId, extra = {}) => ({ accountId, date: null, method: null, reference: null, ...extra });
  const newLoan = async (name) => registerLoan(acc, {
    borrowerId: (await borrower(f, acc, { center: ctx.base.center, village: ctx.base.village, name })).id, productId: ctx.product, projectId: ctx.base.project });
  /** A new loan of 1,200 whose payout waits as a Draft. Returns { loan, doc, number }. */
  const waitingLoan = async (name, { account = ctx.account, date = null } = {}) => {
    const loan = await newLoan(name);
    const r = await api('POST', `${L}/${loan}/payout`, acc, body(account, { date, asDraft: true }), [201]);
    return { loan, doc: r.transactionId, number: r.number };
  };
  const postPath = (loan) => `${L}/${loan}/payout/post`;
  const detail = (loan) => api('GET', `${L}/${loan}`, fm);

  /** The three states a loan and its payout document may stand in together. */
  const isWaiting = async ({ loan, doc }, label) => {
    const row = loanRow(loan);
    eq(`${row.status} ${row.payout}`, `${LOAN.PayoutPending} ${doc}`, `${label}: the loan waits for this document`);
    eq((await txn(fm, doc)).status, 'Draft', `${label}: the document is a Draft`);
    eq(ledgerRows(doc) + installments(loan), 0, `${label}: no ledger row, no schedule`);
  };
  const isPaidOut = async ({ loan, doc }, label) => {
    const row = loanRow(loan);
    eq(`${row.status} ${row.payout}`, `${LOAN.Active} ${doc}`, `${label}: the loan is Active on this document`);
    eq((await txn(fm, doc)).status, 'Approved', `${label}: the document is posted`);
    eq(ledgerRows(doc), 1, `${label}: one ledger row`);
    eq(installments(loan), 12, `${label}: one schedule`);
  };
  const isDropped = async ({ loan, doc }, label, status = LOAN.Draft) => {
    eq(loanRow(loan).status, status, `${label}: the loan`);
    if (status === LOAN.Draft) eq(loanRow(loan).payout, null, `${label}: no payout document`);
    eq((await txn(fm, doc)).status, 'Cancelled', `${label}: the document is Cancelled`);
    eq(ledgerRows(doc) + installments(loan), 0, `${label}: no ledger row, no schedule`);
  };

  await s.proof(0, 'Setup: a product (1,200 / 12), a funded loan account, a second one, an account of the general fund', async () => {
    ctx.base = await setup(f, fm, 'LPD');
    ctx.product = await product(f, fm, { name: 'LPD 1200', amount: 1200, rate: 0, months: 12 });
    ctx.account = await loanAccount(f, fm, { label: 'خزينة LPD', fund: 60000, date: dayOffset(-20) });
    ctx.second = await loanAccount(f, fm, { label: 'خزينة LPD الثانية', fund: 5000, date: dayOffset(-20) });
    ctx.general = await createAccount(fm, { nameAr: `KPROOF-خزينة عامة LPD ${f.tag}`, fundId: FUND.general(), opening: 5000, date: dayOffset(-20) });
    checks('lpd1 0');
  });

  await s.proof(1, 'Without asDraft, or with false, the payout posts at once as before; short of balance → 409 and no document', async () => {
    for (const extra of [{}, { asDraft: false }]) {
      const loan = await newLoan('فوري');
      const before = balanceOf(ctx.account);
      const r = await api('POST', `${L}/${loan}/payout`, acc, body(ctx.account, extra), [201]);
      eq(Object.keys(r).sort().join(' '), 'number transactionId', 'the answer');
      await isPaidOut({ loan, doc: r.transactionId }, 'at once');
      eq(balanceOf(ctx.account), before - 1200, 'the balance');
    }
    const empty = await loanAccount(f, fm, { label: 'خزينة LPD فارغة' });
    const loan = await newLoan('بلا رصيد');
    await expectError('POST', `${L}/${loan}/payout`, acc, body(empty), 409, 'Finance.InsufficientBalance');
    eq(loanRow(loan).status, LOAN.Draft, 'still Draft');
    eq(documents(loan), 0, 'no document');
    checks('lpd1 1');
  });

  await s.proof(2, 'asDraft: a Draft expense of the loan, the loan PayoutPending, nothing posted (the account has less); the loan\'s detail says the document', async () => {
    ctx.short = await loanAccount(f, fm, { label: 'خزينة LPD ناقصة', fund: 100, date: dayOffset(-20) });
    ctx.waiting = await waitingLoan('منتظر', { account: ctx.short, date: dayOffset(-1) });
    const { loan, doc, number } = ctx.waiting;
    await isWaiting(ctx.waiting, 'asDraft');
    eq(balanceOf(ctx.short), 100, 'the balance has not moved');
    const t = await txn(fm, doc);
    eq(`${t.number} ${t.type} ${t.amount} ${t.date} ${t.fundId} ${t.accountId} ${t.categoryId} ${t.loanId}`,
      `${number} Expense 1200 ${dayOffset(-1)} ${loanFund} ${ctx.short} ${categoryId('LOAN-PAYOUT')} ${loan}`, 'the document');
    const d = await detail(loan);
    eq(`${d.loan.status} ${d.loan.payoutTransactionId} ${d.payoutNumber} ${d.payoutAccountId} ${d.payoutDate}`,
      `PayoutPending ${doc} ${number} ${ctx.short} ${dayOffset(-1)}`, 'the loan\'s detail');
    eq(d.payoutAccountNameAr, t.accountNameAr, 'the account\'s name');
    eq(t.payeeText, `${d.loan.borrowerName} - ${d.loan.nationalId}`, 'the party is the borrower');
    const none = await detail(await newLoan('بلا مستند'));
    eq(`${none.payoutNumber} ${none.payoutAccountId} ${none.payoutAccountNameAr} ${none.payoutDate}`, 'null null null null', 'a loan with no document');
    checks('lpd1 2');
  });

  await s.proof(3, 'asDraft is refused by every other rule of a payout, and saves nothing; two at once make one document', async () => {
    const loan = await newLoan('رفض');
    const path = `${L}/${loan}/payout`;
    const draft = (account, extra = {}) => body(account, { asDraft: true, ...extra });
    await expectError('POST', path, acc, draft(ctx.general), 409, 'Loan.AccountNotInLoanFund');
    await expectError('POST', path, acc, draft(NOWHERE), 404, 'Finance.AccountNotFound');
    await expectError('POST', path, acc, draft(ctx.account, { date: dayOffset(2) }), 400, 'Finance.FutureDate');
    await expectError('POST', path, acc, draft(ctx.account, { method: 'Cheque' }), 409, 'Finance.PaymentMethodMismatch');
    await expectError('POST', path, cook, draft(ctx.account), 403);
    eq(`${loanRow(loan).status} ${documents(loan)}`, `${LOAN.Draft} 0`, 'nothing saved');
    await expectError('POST', `${L}/${ctx.waiting.loan}/payout`, acc, draft(ctx.account), 409, 'Loan.NotPayable');
    await expectError('POST', `${L}/${ctx.waiting.loan}/payout`, acc, body(ctx.account), 409, 'Loan.NotPayable');

    const pair = await concurrently(() => attempt('POST', path, acc, draft(ctx.account)), () => attempt('POST', path, acc, draft(ctx.account)));
    eq(pair.map((r) => r.status).sort().join(' '), '201 409', 'one of the two');
    eq(pair.find((r) => r.status === 409).code, 'Loan.NotPayable', 'the other finds it waiting');
    eq(documents(loan), 1, 'one document');
    await isWaiting({ loan, doc: pair.find((r) => r.status === 201).data.transactionId }, 'two at once');
    checks('lpd1 3');
  });

  await s.proof(4, 'The post: no Loans.Manage 403, no fund 404, nothing waiting 409; then a loans officer posts it and the loan is Active', async () => {
    const w = await waitingLoan('ترحيل');
    ctx.poster = await newUser(admin, 'lpd1post');
    for (const p of ['Finance.Transactions.View', 'Finance.Transactions.Submit', 'Finance.Loans.View']) await grantPermission(admin, ctx.poster, p);
    await setFundAccess(admin, loanFund, ctx.poster.id, true);
    ctx.poster.token = await userToken(admin, ctx.poster);
    await expectError('POST', postPath(w.loan), ctx.poster.token, undefined, 403); // sees the loan, posts in the list, does not manage loans
    await expectError('POST', postPath(w.loan), cook, undefined, 403);
    await setFundAccess(admin, loanFund, fin.users.loansofficer.id, false);
    await expectError('POST', postPath(w.loan), await userToken(admin, fin.users.loansofficer), undefined, 404, 'Loan.NotFound');
    await expectError('POST', postPath(NOWHERE), acc, undefined, 404, 'Loan.NotFound');
    await expectError('POST', postPath(await newLoan('لا ينتظر')), acc, undefined, 409, 'Loan.NotPayable');
    await isWaiting(w, 'after the refusals');

    await setFundAccess(admin, loanFund, fin.users.loansofficer.id, true);
    const before = balanceOf(ctx.account);
    const r = await api('POST', postPath(w.loan), await userToken(admin, fin.users.loansofficer), undefined, [201]); // no Transactions.Submit: who pays out today
    eq(`${Object.keys(r).sort().join(' ')} ${r.transactionId} ${r.number}`, `number transactionId ${w.doc} ${w.number}`, 'the same answer as the payout');
    await isPaidOut(w, 'posted');
    eq(balanceOf(ctx.account), before - 1200, 'the balance');
    await expectError('POST', postPath(w.loan), acc, undefined, 409, 'Loan.NotPayable'); // Active
    checks('lpd1 4');
  });

  await s.proof(5, 'A refused post (balance, a closed day) leaves the loan and the Draft as they were; with the money there it posts', async () => {
    const before = image(ctx.waiting.loan);
    await expectError('POST', postPath(ctx.waiting.loan), acc, undefined, 409, 'Finance.InsufficientBalance');
    eq(image(ctx.waiting.loan), before, 'short of balance: every column of the loan and of its document');
    await isWaiting(ctx.waiting, 'short of balance');
    checks('lpd1 5 balance');

    const R = '/api/finance/reconciliations';
    const counted = await createAccount(fm, { nameAr: `KPROOF-خزينة جرد LPD ${f.tag}`, fundId: loanFund, opening: 2000, date: dayOffset(-20) });
    const w = await waitingLoan('يوم مقفل', { account: counted, date: dayOffset(-5) });
    const r = (await api('POST', R, fm, { accountId: counted, kind: 'CashCount', asOfDate: dayOffset(-3), notes: `KPROOF LPD ${f.tag}` })).id;
    await api('PUT', `${R}/${r}/cash-count`, fm, { lines: [{ denomination: 200, count: 10 }] }, [204]);
    await api('POST', `${R}/${r}/submit`, fm, { reason: null }, [200, 204]);
    const closed = image(w.loan);
    await expectError('POST', postPath(w.loan), acc, undefined, 409, 'Finance.PeriodReconciled');
    eq(image(w.loan), closed, 'a closed day: every column of the loan and of its document');
    await isWaiting(w, 'a closed day');
    checks('lpd1 5 closed day');

    await submit(fm, await income(fm, { accountId: ctx.short, amount: 2000, date: dayOffset(-1), category: 'LOAN-DONATIONS' }));
    await api('POST', postPath(ctx.waiting.loan), acc, undefined, [201]);
    await isPaidOut(ctx.waiting, 'with the money there');
    eq(balanceOf(ctx.short), 900, 'the balance');
    checks('lpd1 5');
  });

  await s.proof(6, 'The Draft is in the transactions list, and «ترحيل» there makes the loan Active, by who holds Transactions.Submit alone', async () => {
    const w = await waitingLoan('من القائمة');
    const page = await api('GET', `${T}?status=Draft&accountId=${ctx.account}&search=${w.number}`, ctx.poster.token);
    eq(page.items.map((i) => `${i.id} ${i.loanId}`).join(), `${w.doc} ${w.loan}`, 'the list');
    await expectError('POST', `${T}/${w.doc}/submit`, officer, undefined, 403);
    await submit(ctx.poster.token, w.doc);
    await isPaidOut(w, 'posted from the list');
    await expectError('POST', postPath(w.loan), acc, undefined, 409, 'Loan.NotPayable');
    checks('lpd1 6');
  });

  await s.proof(7, 'Discarded, the loan is Draft again and is paid out anew; the loan cancelled, its document is Cancelled too', async () => {
    const w = await waitingLoan('استغناء');
    await api('POST', `${T}/${w.doc}/cancel`, fm, { reason: 'KPROOF' }, [204]);
    await isDropped(w, 'discarded');
    await expectError('POST', postPath(w.loan), acc, undefined, 409, 'Loan.NotPayable');
    checks('lpd1 7 discarded');
    const again = await api('POST', `${L}/${w.loan}/payout`, acc, body(ctx.account), [201]);
    await isPaidOut({ loan: w.loan, doc: again.transactionId }, 'paid out anew');

    const c = await waitingLoan('إلغاء القرض');
    await api('POST', `${L}/${c.loan}/cancel`, acc, { reason: 'KPROOF إلغاء' }, [204]);
    await isDropped(c, 'the loan cancelled', LOAN.Cancelled);
    await expectError('POST', postPath(c.loan), acc, undefined, 409, 'Loan.NotPayable');
    await expectError('POST', `${T}/${c.doc}/submit`, fm, undefined, 409, 'Finance.InvalidTransition');
    checks('lpd1 7');
  });

  await s.proof(8, 'Editing it: another account of the loan fund and the date are saved; amount, category, fund and party are refused', async () => {
    const w = await waitingLoan('تعديل');
    const t = await txn(acc, w.doc);
    const edit = (changes) => ({
      date: t.date, amount: t.amount, accountId: t.accountId, categoryId: t.categoryId, paymentMethod: t.paymentMethod, sourceSupplierId: null, sourceText: null,
      payeeSupplierId: t.payeeSupplierId, payeeFamilyId: t.payeeFamilyId, payeeText: t.payeeText, reference: t.reference, notes: t.notes,
      fromAccountId: null, toAccountId: null, ...changes });
    const before = image(w.loan);
    const refuse = (changes, code) => expectError('PUT', `${T}/${w.doc}`, acc, edit(changes), 409, code);
    await refuse({ amount: 1100 }, 'Loan.InvalidTransition');
    await refuse({ categoryId: categoryId('GENERAL-EXP') }, 'Finance.CategoryMismatch');
    await refuse({ accountId: ctx.general }, 'Loan.AccountNotInLoanFund');
    await refuse({ accountId: ctx.general, categoryId: categoryId('GENERAL-EXP') }, 'Finance.CategoryMismatch');
    await refuse({ payeeFamilyId: f.ids.beneficiary }, 'Loan.InvalidTransition');
    await refuse({ payeeSupplierId: f.ids.vendor }, 'Loan.InvalidTransition');
    await refuse({ payeeText: 'KPROOF شخص آخر' }, 'Loan.InvalidTransition');
    await refuse({ payeeText: null }, 'Loan.InvalidTransition');
    eq(image(w.loan), before, 'nothing changed');

    await api('PUT', `${T}/${w.doc}`, acc, edit({ accountId: ctx.second, date: dayOffset(-2), notes: 'KPROOF ملاحظة' }), [204]);
    const d = await detail(w.loan);
    eq(`${d.payoutAccountId} ${d.payoutDate}`, `${ctx.second} ${dayOffset(-2)}`, 'the loan says the new account and date');
    await isWaiting(w, 'edited');
    const balance = balanceOf(ctx.second);
    await api('POST', postPath(w.loan), acc, undefined, [201]);
    await isPaidOut(w, 'edited, then posted');
    eq(balanceOf(ctx.second), balance - 1200, 'the new account paid');
    checks('lpd1 8');
  });

  await s.proof(9, 'Two posts at once give one posting; so do a post on the loan and one in the list', async () => {
    const deadlocks = apiLogCount('40P01');
    const w = await waitingLoan('نقرتان');
    const before = balanceOf(ctx.account);
    const post = (loan) => attempt('POST', postPath(loan), acc);
    const pair = await concurrently(() => post(w.loan), () => post(w.loan));
    eq(pair.map((r) => r.status).sort().join(' '), '201 409', 'one of the two');
    eq(pair.find((r) => r.status === 409).code, 'Loan.NotPayable', 'the other finds it paid out');
    await isPaidOut(w, 'two posts');

    const m = await waitingLoan('من مكانين');
    const [here, list] = await concurrently(() => post(m.loan), () => attempt('POST', `${T}/${m.doc}/submit`, fm));
    ok(here.status === 201 && list.status === 409 && list.code === 'Finance.InvalidTransition'
      || here.status === 409 && here.code === 'Loan.NotPayable' && list.status === 204, `one of the two: ${here.status} ${here.code}, ${list.status} ${list.code}`);
    await isPaidOut(m, 'loan and list');
    eq(balanceOf(ctx.account), before - 2400, 'each loan paid once');
    eq(apiLogCount('40P01') - deadlocks, 0, 'no 40P01 in the API log');
    checks('lpd1 9');
  });

  await s.proof(10, 'A post and a discard at once, and a post and the loan\'s cancel at once: one wins, the other is 409, the loan and its document agree', async () => {
    const deadlocks = apiLogCount('40P01');
    for (let round = 1; round <= 4; round += 1) {
      const w = await waitingLoan(`سباق ${round}`);
      const cancelLoan = round % 2 === 0;
      const drop = () => (cancelLoan
        ? attempt('POST', `${L}/${w.loan}/cancel`, fm, { reason: 'KPROOF' })
        : attempt('POST', `${T}/${w.doc}/cancel`, fm, { reason: 'KPROOF' }));
      const [posted, dropped] = await concurrently(() => attempt('POST', postPath(w.loan), acc), drop);
      const label = `round ${round}: ${posted.status} ${posted.code ?? ''}, ${dropped.status} ${dropped.code ?? ''}`;
      if (posted.status === 201) {
        eq(`${dropped.status} ${dropped.code}`, `409 ${cancelLoan ? 'Loan' : 'Finance'}.InvalidTransition`, label);
        await isPaidOut(w, label);
      } else {
        eq(`${posted.status} ${posted.code} ${dropped.status}`, '409 Loan.NotPayable 204', label);
        await isDropped(w, label, cancelLoan ? LOAN.Cancelled : LOAN.Draft);
      }
      checks(`lpd1 10 round ${round}`);
    }
    eq(apiLogCount('40P01') - deadlocks, 0, 'no 40P01 in the API log');
  });

  return s.results;
}
