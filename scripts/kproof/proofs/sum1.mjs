// SUM1 (association_docs#141): «ملخص الحسابات» - income, expense and net by fund, the balances at both ends of the period, and the
// loans collected against what was required. Proofs:
//    0  setup: funds A and B with documents of LAST month: income, expense, transfers, a count difference, a starting balance
//    1  last month, exact: the transfer, the count difference and the starting balance are neither income nor expense
//    2  a document of last month reversed today: out of last month and of this one, every row still adds up; the income and expense
//       report keeps it (gross) and shows it as reversed this month
//    3  a document posted and reversed this month: in neither figure, the balance unchanged
//    4  opening and closing = «الأرصدة في تاريخ» of the day before and of the last day, by fund, account and type
//    5  every fund of the database, four periods: income and expense = the documents, in SQL
//    6  one account with movements of A and B: one line with their parts together, or the part of the fund asked for; a stopped
//       account is there only while it had a movement by the end of the period
//    7  loans, this month, against the loan dashboard: payout, collection, more than required, reversal, a payout reversed
//    8  loans, past periods: late installments, a collection dated in the past and its reversal, an opening loan, a written-off one
//    9  a user limited to fund A; a user without Finance.Loans.View; another fund asked for: loans is null
//   10  403, 404, bad dates, bad format; the CSV
//   11  the same number of SQL statements for a few funds and for many
//   12  the money checks
//
// Every answer read here goes through `summary`, which checks that it adds up: each row, the totals, accounts = funds, bank and cash.
// The database is shared: funds A and B are this run's own (exact figures); the loan fund is everybody's (differences only).
//
// «المطلوب» here is the installments DUE in the period. The dashboard's is what is still UNPAID of everything due up to the end of
// this month, late months too. So for a paid-out loan with nothing late or paid ahead: the two are equal before a collection, and the
// dashboard's is the Difference here after it. For a late one they agree over the months it has been due (proof 8).
//
// Users: kproof.financemanager (all funds), a fresh finance manager limited to fund A, a fresh reader of the reports without the
// loans or the export, and a fresh employee without any permission.
import { existsSync, readFileSync, statSync } from 'node:fs';
import { API_URL } from '../../lib/ams-client.mjs';
import { api, eq, fail, log, ok, sleep, sql, sql1, suite, today, userToken } from './lib.mjs';
import { assertLoanConsistent, balanceOf, createAccount, expectError, expense, financeFixture, FUND, grantPermission, income, reverse, setFundAccess, submit } from './finlib.mjs';
import { borrower, collect, LOAN, loanRow, payout, product, registerLoan, setup } from './loanlib.mjs';
import { parseCsv } from './csv1.mjs';
import { assertParty } from './pty.mjs';
import { newUser } from './rvlib.mjs';

const Rp = '/api/finance/reports';
const L = '/api/finance/loans';
const cents = (x) => Math.round(Number(x) * 100);
const total = (rows, of) => rows.reduce((n, r) => n + cents(of(r)), 0) / 100;

// ---------------- dates: whole months around today ----------------
const iso = (d) => d.toISOString().slice(0, 10);
const [YEAR, MONTH] = today().split('-').map(Number);
/** Day `d` of the month `n` months from this one; day 0 = the last day of the month before. */
const at = (n, d) => iso(new Date(Date.UTC(YEAR, MONTH - 1 + n, d)));
const monthOf = (n) => [at(n, 1), at(n + 1, 0)];
const dayBefore = (day) => iso(new Date(Date.parse(day) - 86400000));

export default async function sum1(f) {
  const s = suite('sum1');
  const { admin } = f.tokens;
  const { tag } = f;
  const fm = (await financeFixture(f)).tokens.financemanager;
  const LOANS = FUND.loan();
  const ctx = {};
  const THIS = monthOf(0);
  const LAST = monthOf(-1);

  /** The report, after checking that it adds up. */
  const summary = async (token, [from, to], fund = null) => {
    const r = await api('GET', `${Rp}/summary?from=${from}&to=${to}${fund ? `&fundId=${fund}` : ''}`, token);
    const what = `${from}..${to}${fund ? ' of one fund' : ''}`;
    eq(`${r.from} ${r.to}`, `${from} ${to}`, `${what}: the period`);
    for (const x of [...r.funds, r.total]) {
      eq(cents(x.net), cents(x.income) - cents(x.expense), `${what}, ${x.fundNameAr ?? 'total'}: net = income - expense`);
      eq(cents(x.opening) + cents(x.net) + cents(x.other), cents(x.closing), `${what}, ${x.fundNameAr ?? 'total'}: opening + net + other = closing`);
    }
    for (const key of ['opening', 'income', 'expense', 'net', 'other', 'closing']) eq(r.total[key], total(r.funds, (x) => x[key]), `${what}: total ${key} = the funds`);
    for (const [key, cash, bank] of [['opening', r.cashOpening, r.bankOpening], ['closing', r.cashClosing, r.bankClosing]]) {
      eq(total(r.accounts, (a) => a[key]), r.total[key], `${what}: the accounts' ${key} = the funds'`);
      eq(cash, total(r.accounts.filter((a) => a.type === 'Cash'), (a) => a[key]), `${what}: cash ${key}`);
      eq(bank, total(r.accounts.filter((a) => a.type === 'Bank'), (a) => a[key]), `${what}: bank ${key}`);
    }
    ok(r.accounts.every((a) => a.type === 'Cash' || a.type === 'Bank'), `${what}: every account is cash or bank`);
    ok(new Set(r.accounts.map((a) => a.accountId)).size === r.accounts.length, `${what}: one line per account`);
    ok(r.loans !== undefined, `${what}: loans is in the answer, also when null`);
    if (r.loans) eq(cents(r.loans.difference), cents(r.loans.required) - cents(r.loans.collected), `${what}: loans difference`);
    return r;
  };
  const figures = (x) => [x.opening, x.income, x.expense, x.net, x.other, x.closing].map(Number).join(' ');
  const rowOf = (r, fund) => r.funds.find((x) => x.fundId === fund) ?? fail('the fund is not in the report');
  const lineOf = (r, account) => {
    const a = r.accounts.find((x) => x.accountId === account);
    return a ? `${Number(a.opening)} ${Number(a.closing)}` : 'absent';
  };
  /** A fund's row is the same whether the report is asked for that fund or for all. */
  const exact = async (period, fund, expected, what) => {
    const one = await summary(fm, period, fund);
    eq(one.funds.map((x) => x.fundId).join(), fund, `${what}: only the fund asked for`);
    eq(figures(one.funds[0]), expected, `${what}: opening, income, expense, net, other, closing`);
    eq(figures(one.total), expected, `${what}: the total of one fund is its row`);
    eq(figures(rowOf(await summary(fm, period), fund)), expected, `${what}: the same row among all funds`);
    log(`  ${what}: ${expected}`);
    return one;
  };

  const posted = async (id) => { await submit(fm, id); return id; };
  const take = async (accountId, amount, date) => posted(await income(fm, { accountId, amount, date }));
  const spend = async (accountId, amount, date) => posted(await expense(fm, { accountId, amount, date }));
  const undo = async (id) => submit(fm, await reverse(fm, id));
  const transfer = async (fromAccountId, toAccountId, amount, date) => posted((await api('POST', '/api/finance/transfers', fm,
    { date, amount, fromAccountId, toAccountId, paymentMethod: null, reference: null, notes: 'KPROOF' }, [201])).id);
  const account = (name, fundId, opening, date, type = 'Cash') => createAccount(fm,
    { nameAr: `KPROOF-SUM1 ${name} ${tag}`, type, fundId, opening, date, accountNumber: `SUM1-${tag}` });

  await s.proof(0, 'setup: funds A and B with accounts of two months ago and documents of last month', async () => {
    const fund = async (letter) => (await api('POST', '/api/finance/funds', fm,
      { code: `SUM${letter}${tag}`.slice(0, 20), nameAr: `KPROOF-صندوق SUM1 ${letter} ${tag}`, notes: null }, [201])).id;
    ctx.A = await fund('A');
    ctx.B = await fund('B');
    ctx.cashA = await account('خزينة أ', ctx.A, 1000, at(-2, 5));
    ctx.bankA = await account('بنك أ', ctx.A, 500, at(-2, 5), 'Bank');
    ctx.countA = await account('خزينة جرد أ', ctx.A, 500, at(-2, 5));
    ctx.cashB = await account('خزينة ب', ctx.B, 200, at(-2, 5));
    ctx.newB = await account('بنك جديد ب', ctx.B, 70, at(-1, 3), 'Bank');
    await take(ctx.cashA, 300, at(-1, 5));
    await take(ctx.bankA, 50, at(-1, 6));
    await spend(ctx.cashA, 120, at(-1, 8));
    await take(ctx.cashB, 40, at(-1, 9));
    await transfer(ctx.cashA, ctx.cashB, 90, at(-1, 10));
    await transfer(ctx.cashA, ctx.bankA, 25, at(-1, 10));
    const R = '/api/finance/reconciliations';
    const count = (await api('POST', R, fm, { accountId: ctx.countA, kind: 'CashCount', asOfDate: at(-1, 12), notes: `KPROOF SUM1 ${tag}` }, [201])).id;
    const lines = [[200, 2], [50, 1], [20, 1], [10, 1]].map(([denomination, n]) => ({ denomination, count: n }));
    await api('PUT', `${R}/${count}/cash-count`, fm, { lines }, [204]);
    await api('POST', `${R}/${count}/submit`, fm, { reason: 'KPROOF: فرق جرد' }, [200, 204]);
    eq([ctx.cashA, ctx.bankA, ctx.countA, ctx.cashB, ctx.newB].map(balanceOf).join(), '1065,575,480,330,70', 'the balances');
  });

  await s.proof(1, 'Last month: only the documents of income and expense count; transfers, the count difference and the new balance are in «other»', async () => {
    // A: other = -90 to B, -20 counted; the 25 stays inside the fund. B: other = +90 from A, +70 starting balance.
    const a = await exact(LAST, ctx.A, '2000 350 120 230 -110 2120', 'A last month');
    eq([ctx.cashA, ctx.bankA, ctx.countA, ctx.cashB].map((id) => lineOf(a, id)).join(', '), '1000 1065, 500 575, 500 480, absent', 'A: its accounts');
    eq(`${a.cashOpening} ${a.cashClosing} ${a.bankOpening} ${a.bankClosing}`, '1500 1545 500 575', 'A: cash and bank');
    const b = await exact(LAST, ctx.B, '200 40 0 40 160 400', 'B last month');
    eq([ctx.cashB, ctx.newB].map((id) => lineOf(b, id)).join(', '), '200 330, 0 70', 'B: its accounts');
    await exact(monthOf(-2), ctx.A, '0 0 0 0 2000 2000', 'A two months ago (starting balances)');
    await exact(THIS, ctx.A, '2120 0 0 0 0 2120', 'A this month');
  });

  await s.proof(2, 'An income and an expense of last month, reversed today: out of last month and of this one; the row still adds up', async () => {
    const docs = [await take(ctx.cashA, 77, at(-1, 15)), await spend(ctx.cashA, 33, at(-1, 16))];
    await exact(LAST, ctx.A, '2000 427 153 274 -110 2164', 'A last month, before the reversals');
    for (const id of docs) await undo(id);
    // The closing of last month stays 2164: the money was there then. What the two left in it moves to «other».
    await exact(LAST, ctx.A, '2000 350 120 230 -66 2164', 'A last month, after them');
    await exact(THIS, ctx.A, '2164 0 0 0 -44 2120', 'A this month, after them');
    await exact([LAST[0], THIS[1]], ctx.A, '2000 350 120 230 -110 2120', 'A over both months');
    const gross = async ([from, to]) => {
      const r = await api('GET', `${Rp}/income-expense?from=${from}&to=${to}&fundId=${ctx.A}`, fm);
      return `${r.income} ${r.expense} ${r.reversedIncome} ${r.reversedExpense}`;
    };
    eq(await gross(LAST), '427 153 0 0', 'the income and expense report keeps last month gross');
    eq(await gross(THIS), '0 0 77 33', 'and shows both as reversed this month');
  });

  await s.proof(3, 'A document posted and reversed this month: in neither figure, and «other» and the closing don\'t move', async () => {
    const doc = await take(ctx.cashA, 60, today());
    await exact(THIS, ctx.A, '2164 60 0 60 -44 2180', 'A this month, before its reversal');
    await undo(doc);
    await exact(THIS, ctx.A, '2164 0 0 0 -44 2120', 'A this month, after it');
  });

  await s.proof(4, 'Opening and closing = the balances report on the day before and on the last day: funds, accounts, cash and bank', async () => {
    let compared = 0;
    for (const period of [monthOf(-2), LAST, THIS, [at(-1, 9), at(-1, 12)]]) {
      for (const fund of [null, ctx.A, ctx.B]) {
        const r = await summary(fm, period, fund);
        for (const [key, day] of [['opening', dayBefore(period[0])], ['closing', period[1]]]) {
          const b = await api('GET', `${Rp}/balances?asOf=${day}${fund ? `&fundId=${fund}` : ''}`, fm);
          const side = key === 'opening' ? [r.cashOpening, r.bankOpening, r.total.opening] : [r.cashClosing, r.bankClosing, r.total.closing];
          eq(side.map(Number).join(' '), [b.cashTotal, b.bankTotal, b.total].map(Number).join(' '), `${day}: cash, bank and total`);
          for (const x of r.funds) eq(x[key], Number(b.funds.find((y) => y.fundId === x.fundId)?.total ?? 0), `${day}: ${x.fundNameAr}`);
          ok(b.funds.every((y) => cents(y.total) === 0 || r.funds.some((x) => x.fundId === y.fundId)), `${day}: no fund with money is missing`);
          const parts = new Map();
          for (const a of b.funds.flatMap((y) => y.accounts)) parts.set(a.accountId, (parts.get(a.accountId) ?? 0) + cents(a.balance));
          for (const a of r.accounts) eq(cents(a[key]), parts.get(a.accountId) ?? 0, `${day}: account ${a.number}`);
          compared += r.funds.length + r.accounts.length;
        }
      }
    }
    log(`  ${compared} fund and account figures equal to the balances report`);
  });

  /** «fund | income | expense» of the posted documents of a period: no loan's, none that was reversed. */
  const documents = ([from, to]) => new Map(sql(`select "FundId", coalesce(sum("Amount") filter (where "Type" = 1), 0), coalesce(sum("Amount") filter (where "Type" = 2), 0)
    from fin."FinancialTransactions" where "Type" in (1, 2) and "Status" = 3 and "LoanId" is null and "ReversedByTransactionId" is null
      and "Date" between '${from}' and '${to}' group by "FundId"`).split('\n').filter(Boolean).map((line) => {
    const [fund, inc, exp] = line.split(' | ');
    return [fund, `${Number(inc)} ${Number(exp)}`];
  }));
  await s.proof(5, 'Every fund of the database: income and expense = its documents, in SQL, over four periods', async () => {
    for (const period of [monthOf(-2), LAST, THIS, ['2000-01-01', THIS[1]]]) {
      const expected = documents(period);
      const r = await summary(fm, period);
      for (const x of r.funds) eq(`${Number(x.income)} ${Number(x.expense)}`, expected.get(x.fundId) ?? '0 0', `${period.join('..')}: ${x.fundNameAr}`);
      ok([...expected.keys()].every((id) => r.funds.some((x) => x.fundId === id)), `${period.join('..')}: no fund with documents is missing`);
      log(`  ${period.join('..')}: ${r.funds.length} funds; income ${r.total.income}, expense ${r.total.expense}, net ${r.total.net}`);
    }
  });

  await s.proof(6, 'An account with movements of A and B is one line; a stopped account counts only in periods it had moved by', async () => {
    // As fbl1 and acw1 make it: B's document through the API, one UPDATE gives the ACCOUNT to A, A's document through the API.
    ctx.shared = await account('خزينة مشتركة', ctx.B, 0, today());
    await take(ctx.shared, 30, today());
    sql(`update fin."FinancialAccounts" set "FundId" = '${ctx.A}' where "Id" = '${ctx.shared}'`);
    await take(ctx.shared, 10, today());
    const lines = [];
    for (const fund of [null, ctx.A, ctx.B]) lines.push(lineOf(await summary(fm, THIS, fund), ctx.shared));
    eq(lines.join(', '), '0 40, 0 10, 0 30', 'all funds, A, B');
    await exact(THIS, ctx.A, '2164 10 0 10 -44 2130', 'A this month');
    await exact(THIS, ctx.B, '400 30 0 30 0 430', 'B this month');

    const moved = await account('خزينة تحركت ثم وقفت', ctx.B, 0, today());
    const never = await account('خزينة لم تتحرك', ctx.B, 0, today());
    await take(moved, 5, today());
    await spend(moved, 5, today());
    const seen = async (period) => [moved, never].map((id) => lineOf(r[period], id)).join(', ');
    const r = { last: await summary(fm, LAST, ctx.B), now: await summary(fm, THIS, ctx.B) };
    eq(`${await seen('last')} / ${await seen('now')}`, '0 0, 0 0 / 0 0, 0 0', 'while active: listed at 0');
    for (const id of [moved, never]) await api('POST', `/api/finance/accounts/${id}/status`, fm, { isActive: false }, [204]);
    Object.assign(r, { last: await summary(fm, LAST, ctx.B), now: await summary(fm, THIS, ctx.B) });
    eq(`${await seen('last')} / ${await seen('now')}`, 'absent, absent / 0 0, absent', 'stopped: only the one that moved, only from then on');
  });

  // ---------------- loans: the loan fund is shared, so every figure is a difference ----------------
  const loansIn = async (period) => (await summary(fm, period, LOANS)).loans ?? fail('no loans block');
  const watch = async (periods) => {
    const before = [];
    for (const p of periods) before.push(await loansIn(p));
    /** «required collected difference» of each period, since `watch`. */
    return async (expected, what) => {
      const now = [];
      for (const [i, p] of periods.entries()) {
        const x = await loansIn(p);
        now.push(['required', 'collected', 'difference'].map((k) => (cents(x[k]) - cents(before[i][k])) / 100).join(' '));
      }
      eq(now.join(', '), expected.join(', '), what);
      log(`  ${what}: ${now.join(', ')}`);
    };
  };
  /** The loan dashboard's month for one centre: what is still required, and what was collected. */
  const dashboard = async (center) => {
    const { month } = await api('GET', `${L}/dashboard?centerId=${center}`, fm);
    return `${Number(month.amountRequired)} ${Number(month.collectedThisMonth)}`;
  };
  const newBorrower = async (place, name) => (await borrower(f, fm, { ...place, name })).id;
  /** A loan whose schedule runs from `executed`: its installments fall due on that day of the next months. */
  const newLoan = async (place, name, productId, executed) => registerLoan(fm, { borrowerId: await newBorrower(place, name), productId,
    projectId: place.project, registrationDate: executed, executionDateOverride: executed });

  await s.proof(7, 'Loans this month against the dashboard: payout, collection, more than required, reversal; a payout reversed', async () => {
    ctx.loanCash = await account('خزينة القرض', LOANS, 20000, at(-4, 1));
    ctx.three = await product(f, fm, { name: 'SUM1 ثلاثة أقساط', amount: 1200, rate: 0, months: 3 });
    const place = await setup(f, fm, 'SUM1-أ');
    const loan = await newLoan(place, 'مقترض منتظم', ctx.three, at(-1, 10));
    const delta = await watch([THIS]);
    const rowBefore = rowOf(await summary(fm, LAST), LOANS);
    const nowBefore = rowOf(await summary(fm, THIS), LOANS);
    await delta(['0 0 0'], 'registered, not paid out: nothing required');
    log(`  the dashboard already asks for it before the payout: ${await dashboard(place.center)}`);

    await payout(fm, fm, loan, ctx.loanCash, { date: at(-1, 10) });
    await delta(['400 0 400'], 'paid out: the installment due this month');
    eq(await dashboard(place.center), '400 0', 'the dashboard: the same required, nothing collected');
    const paidOut = rowOf(await summary(fm, LAST), LOANS);
    eq(['income', 'expense', 'other'].map((k) => (cents(paidOut[k]) - cents(rowBefore[k])) / 100).join(' '), '0 0 -1200', 'the payout is not an expense');

    const first = await collect(fm, fm, loan, ctx.loanCash, 400);
    await delta(['400 400 0'], 'collected');
    eq(await dashboard(place.center), '0 400', 'the dashboard: its required is the difference here, the collected is the same');
    const second = await collect(fm, fm, loan, ctx.loanCash, 400);
    await delta(['400 800 -400'], 'one installment ahead: below zero');
    const collected = rowOf(await summary(fm, THIS), LOANS);
    eq(['income', 'expense'].map((k) => (cents(collected[k]) - cents(nowBefore[k])) / 100).join(' '), '0 0', 'a collection is not income');
    eq((cents(collected.closing) - cents(nowBefore.closing)) / 100, -400, 'the closing holds it: -1200 + 800');

    await undo(second);
    await undo(first);
    await delta(['400 0 400'], 'both collections reversed');
    eq(await dashboard(place.center), '400 0', 'the dashboard agrees');

    const undone = await newLoan(place, 'مقترض عُكس صرفه', ctx.three, at(-1, 10));
    const out = await payout(fm, fm, undone, ctx.loanCash, { date: at(-1, 10) });
    await delta(['800 0 800'], 'a second loan paid out');
    await undo(out);
    eq(loanRow(undone).status, LOAN.Cancelled, 'its payout reversed: cancelled');
    await delta(['400 0 400'], 'a cancelled loan asks nothing');
    assertLoanConsistent('sum1 7');
  });

  /** The write-off, asked for and posted. */
  const writeOff = async (loan) => {
    const form = new FormData();
    form.append('reason', 'KPROOF إعفاء');
    const res = await fetch(`${API_URL}${L}/${loan}/write-off`, { method: 'POST', headers: { Authorization: `Bearer ${fm}` }, body: form });
    const text = await res.text();
    eq(res.status, 201, `write-off request (${text.slice(0, 200)})`);
    await api('POST', `/api/finance/entries/${JSON.parse(text).id}/submit`, fm, undefined, [204]);
    eq(loanRow(loan).status, LOAN.WrittenOff, 'written off');
  };

  await s.proof(8, 'Loans over past periods: late installments, a past collection and its reversal, an opening loan, a written-off one', async () => {
    const six = await product(f, fm, { name: 'SUM1 ستة أقساط', amount: 600, rate: 0, months: 6 });
    const ALL = [at(-2, 1), THIS[1]];
    const periods = [monthOf(-2), LAST, THIS, ALL];

    const place = await setup(f, fm, 'SUM1-ب');
    const late = await newLoan(place, 'مقترض متأخر', six, at(-3, 10));
    let delta = await watch(periods);
    await payout(fm, fm, late, ctx.loanCash, { date: at(-3, 10) });
    await delta(['100 0 100', '100 0 100', '100 0 100', '300 0 300'], 'one installment due in each month');
    eq(await dashboard(place.center), '300 0', 'the dashboard asks for the late ones too: the three months together');

    const wrong = await collect(fm, fm, late, ctx.loanCash, 100, { date: at(-2, 15) });
    await delta(['100 100 0', '100 0 100', '100 0 100', '300 100 200'], 'a collection dated two months ago');
    eq(await dashboard(place.center), '200 0', 'the dashboard: the difference over the three months');
    await undo(wrong);
    await delta(['100 0 100', '100 0 100', '100 0 100', '300 0 300'], 'reversed today: out of its own month, and not in this one');

    await collect(fm, fm, late, ctx.loanCash, 100, { date: at(-2, 16) });
    await writeOff(late);
    await delta(['100 100 0', '0 0 0', '0 0 0', '100 100 0'], 'the rest written off: only what was paid is still asked');
    eq(await dashboard(place.center), '0 0', 'the dashboard asks nothing');

    const old = await setup(f, fm, 'SUM1-ج');
    delta = await watch(periods);
    const opening = (await api('POST', `${L}/opening`, fm, {
      borrowerId: await newBorrower(old, 'مقترض قائم'), newBorrower: null, productId: six, projectId: old.project, registrationDate: at(-3, 10),
      executionDateOverride: at(-3, 10), guarantor: null, notes: 'KPROOF SUM1', collectedToDate: 200, asOfDate: today() }, [201])).id;
    await delta(['0 0 0', '0 0 0', '0 0 0', '0 0 0'], 'an opening loan not activated');
    await api('POST', `${L}/${opening}/activate`, fm, undefined, [204]);
    await delta(['0 0 0', '0 0 0', '100 0 100', '100 0 100'], 'activated: what was collected before the system is not asked again');
    eq(await dashboard(old.center), '100 0', 'the dashboard agrees');
    assertLoanConsistent('sum1 8');
  });

  await s.proof(9, 'A user limited to fund A sees only A, totals included, and no loans; without Finance.Loans.View loans is null', async () => {
    const limited = await newUser(admin, 'sum1scoped', ['FinanceManager']);
    await api('POST', `/api/employees/${limited.id}/permissions/deny`, admin,
      { permission: 'Finance.Funds.AllFunds', reason: `KPROOF SUM1 ${tag}`, expiresAt: null }, [200, 204]);
    await setFundAccess(admin, ctx.A, limited.id, true);
    ctx.limited = { ...limited, token: await userToken(admin, limited) }; // the denied permission leaves the token on a new sign-in
    for (const period of [monthOf(-2), LAST, THIS]) {
      const mine = await summary(ctx.limited.token, period);
      eq(mine.funds.map((x) => x.fundId).join(), ctx.A, 'only fund A');
      const asked = await summary(fm, period, ctx.A);
      eq(asked.loans, null, 'loans of a report on another fund');
      eq(JSON.stringify(mine), JSON.stringify(asked), 'the same report as fund A\'s for a user with all funds: totals, accounts, loans null');
      eq(JSON.stringify(await summary(ctx.limited.token, period, ctx.A)), JSON.stringify(mine), 'asked for A by name');
      const text = JSON.stringify(mine);
      for (const hidden of [ctx.B, `KPROOF-صندوق SUM1 B ${tag}`, ctx.cashB, `KPROOF-SUM1 خزينة ب ${tag}`, LOANS, ctx.loanCash]) ok(!text.includes(hidden), `«${hidden}» is not in the answer`);
    }
    await expectError('GET', `${Rp}/summary?from=${LAST[0]}&to=${LAST[1]}&fundId=${ctx.B}`, ctx.limited.token, undefined, 404, 'Finance.FundNotFound');
    await expectError('GET', `${Rp}/summary?from=${LAST[0]}&to=${LAST[1]}&fundId=${LOANS}`, ctx.limited.token, undefined, 404, 'Finance.FundNotFound');

    const reader = await newUser(admin, 'sum1reader');
    for (const permission of ['Finance.Reports.View', 'Finance.Funds.AllFunds']) await grantPermission(admin, reader, permission);
    ctx.reader = { ...reader, token: await userToken(admin, reader) };
    const all = await summary(fm, THIS);
    ok(all.loans, 'all funds, with the loans');
    for (const fund of [null, LOANS]) {
      const seen = await summary(ctx.reader.token, THIS, fund);
      eq(seen.loans, null, 'no Finance.Loans.View: loans is null');
      eq(figures(rowOf(seen, LOANS)), figures(rowOf(all, LOANS)), 'the loan fund\'s row is there: it is a fund like the others');
    }
  });

  await s.proof(10, 'No permission 403; an unknown fund 404; bad dates and format 400; the CSV needs Reports.Export and holds the same figures', async () => {
    const path = `${Rp}/summary?from=${LAST[0]}&to=${LAST[1]}`;
    const nobody = await newUser(admin, 'sum1none');
    await expectError('GET', path, nobody.token, undefined, 403);
    await expectError('GET', `${path}&format=csv`, ctx.reader.token, undefined, 403, 'Report.ExportNotPermitted');
    await expectError('GET', `${Rp}/summary?from=${LAST[1]}&to=${LAST[0]}&format=csv`, ctx.reader.token, undefined, 403, 'Report.ExportNotPermitted'); // before the query runs
    await expectError('GET', `${path}&format=xml`, fm, undefined, 400, 'Finance.ReportFormatInvalid');
    await expectError('GET', `${path}&fundId=01a14800-0000-7000-8000-0000000000fd`, fm, undefined, 404, 'Finance.FundNotFound');
    for (const query of [`from=${LAST[1]}&to=${LAST[0]}`, `from=${LAST[0]}`, `to=${LAST[1]}`, `from=abc&to=${LAST[1]}`, `from=${LAST[0]}&to=2101-01-01`]) {
      await expectError('GET', `${Rp}/summary?${query}`, fm, undefined, 400);
    }
    eq((await summary(fm, [LAST[0], LAST[0]], ctx.A)).funds.length, 1, 'one day is a period');

    const csvOf = async (url) => {
      const res = await fetch(`${API_URL}${url}&format=csv`, { headers: { Authorization: `Bearer ${fm}` } });
      eq(res.status, 200, 'the CSV');
      ok((res.headers.get('content-disposition') ?? '').includes(`summary-${LAST.join('-').replaceAll('-', '').replace(/^(\d{8})/, '$1-')}.csv`), 'its file name');
      return parseCsv(await res.text());
    };
    const same = (rows, r) => {
      const [y, m, d] = LAST[0].split('-');
      eq(rows[0][1], `${d}/${m}/${y}`, 'the first line: the period');
      const line = (cells) => cells.map((c) => Number(c)).join(' ');
      for (const x of r.funds) eq(line((rows.find((c) => c[0] === x.fundNameAr) ?? fail(`no line for ${x.fundNameAr}`)).slice(1, 7)), figures(x), `CSV: ${x.fundNameAr}`);
      eq(line(rows.find((c) => c[0] === 'الإجمالي').slice(1, 7)), figures(r.total), 'CSV: the total');
      for (const a of r.accounts) eq(line((rows.find((c) => c[0] === a.number) ?? fail(`no line for ${a.number}`)).slice(3, 5)), `${Number(a.opening)} ${Number(a.closing)}`, `CSV: ${a.number}`);
      eq(line(rows.find((c) => c[0] === 'إجمالي الخزائن').slice(3, 5)), `${Number(r.cashOpening)} ${Number(r.cashClosing)}`, 'CSV: cash');
      eq(line(rows.find((c) => c[0] === 'إجمالي البنك').slice(3, 5)), `${Number(r.bankOpening)} ${Number(r.bankClosing)}`, 'CSV: bank');
      const loans = ['المطلوب في الفترة', 'المحصَّل في الفترة', 'الفرق'].map((label) => rows.find((c) => c[0] === label)?.[1]);
      eq(loans.map((x) => (x === undefined ? 'absent' : Number(x))).join(' '), r.loans ? line([r.loans.required, r.loans.collected, r.loans.difference]) : 'absent absent absent', 'CSV: loans');
    };
    same(await csvOf(`${path}&fundId=${ctx.A}`), await summary(fm, LAST, ctx.A));
    same(await csvOf(`${path}&fundId=${LOANS}`), await summary(fm, LAST, LOANS));
  });

  await s.proof(11, 'The same number of SQL statements for two funds and for many', async () => {
    const path = process.env.AMS_API_LOG ?? `${process.env.HOME}/ams-api.log`;
    if (!existsSync(path)) {
      log(`sum1 11: SKIP - no API log at ${path} (the count reads EF's Executed DbCommand lines)`);
      return;
    }
    // As fbl1 8: Serilog's line where it is written, else the console provider's (a test stack); the outbox poller is left out.
    const SERILOG = { command: /\[\d\d:\d\d:\d\d INF\] Executed DbCommand \(/, next: /\[\d\d:\d\d:\d\d / };
    const CONSOLE = { command: /^(?:[\dT:.-]+Z)?info: Microsoft\.EntityFrameworkCore\.Database\.Command\[\d+\]\r?\n\s+Executed DbCommand \(/m, next: /^(?:[\dT:.-]+Z)?[a-z]{4}: /m };
    const route = `${Rp}/summary?from=${LAST[0]}&to=${THIS[1]}`;
    const statements = async () => {
      let best = Infinity;
      for (let i = 0; i < 3; i += 1) {
        const start = statSync(path).size;
        await api('GET', route, ctx.limited.token);
        await sleep(400);
        const chunk = readFileSync(path).subarray(start).toString('utf8');
        const form = SERILOG.command.test(chunk) ? SERILOG : CONSOLE;
        best = Math.min(best, chunk.split(form.command).slice(1).filter((c) => !/outbox_messages|inbox_messages/.test(c.split(form.next)[0])).length);
      }
      return best;
    };
    const size = async () => {
      const r = await summary(ctx.limited.token, [LAST[0], THIS[1]]);
      ok(r.loans, 'the loans are part of the count');
      return [r.funds.length, r.accounts.length];
    };
    // The fund access is read on each request, so the same sign-in sees them at once. The loan fund first: its figures are 2 more.
    await setFundAccess(admin, LOANS, ctx.limited.id, true);
    const [fewFunds, fewAccounts] = await size();
    const few = await statements();
    for (const fund of [ctx.B, FUND.general(), FUND.kitchen()]) await setFundAccess(admin, fund, ctx.limited.id, true);
    const [funds, accounts] = await size();
    const many = await statements();
    log(`  ${fewFunds} funds and ${fewAccounts} accounts: ${few} statements; ${funds} funds and ${accounts} accounts: ${many}`);
    ok(few > 0, 'the log shows the commands');
    eq(fewFunds, 2, 'two funds');
    ok(funds >= 5 && accounts > fewAccounts, 'many funds');
    eq(many, few, 'the same number of statements');
  });

  await s.proof(12, 'Money checks: balances, loans and party accounts', async () => {
    eq(sql1(`select count(*) from fin."MoneyLedger" where "FundId" = '${ctx.A}'`) > 0, true, 'fund A has movements');
    assertLoanConsistent('end of sum1');
    assertParty('end of sum1');
  });

  return s.results;
}
