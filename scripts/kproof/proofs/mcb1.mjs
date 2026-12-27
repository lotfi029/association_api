// association_docs#131, the owner's follow-up: the association's main cash box (one for all funds, association_docs#157), the write-off inside a checked period, a supplier's own
// documents, and who entered a starting balance.
//
//   0  setup: a fund with no account, a loan box with two paid loans
//   1  the main box: a new box is not it while another runs; marking one takes the mark off the other, whatever their funds
//   2  a bank account and a stopped box can't be it (409); stopping it takes the mark off; the only box started again gets it back
//   3  the loans' lookup says which box is the main one and puts it first; the mark is taken off again
//   4  who: 404 for a user with no fund at all, 403 without Finance.Accounts.Manage; two marks and transfers at once: one mark, no deadlock
//   5  a write-off, and its reversal, are refused once today is inside a checked period of the loans' fund, and work after it
//   6  ?supplierId= keeps the documents that pay the supplier or come from them, with the other filters; a scoped user gets no more
//   7  the starting balance's row says who entered it, when, and in which fund; other rows say nothing of it
// Every step that posts ends with the balance, loan and party checks at 0 rows.
//
// Proof 5 needs an approved count dated today, which would stop every later write-off of the day in this database: it is moved back
// to its account's first day with SQL at the end.
import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { api, dayOffset, eq, ok, REPO, sql1, suite, today, userToken } from './lib.mjs';
import {
  apiLogCount, assertLoanConsistent, createAccount, expectError, expense, financeFixture, FUND, income, setFundAccess, sqlScript, submit, fundOf,
} from './finlib.mjs';
import { borrower, loanAccount, loanRow, LOAN, payout, product, registerLoan, setup } from './loanlib.mjs';
import { attempt, newUser } from './rvlib.mjs';

const API = process.env.AMS_API_URL ?? 'http://localhost:5280';
const A = '/api/finance/accounts';
const L = '/api/finance/loans';
const R = '/api/finance/reconciliations';
const T = '/api/finance/transactions';
const PARTY_CHECK = readFileSync(join(REPO, 'scripts', 'kproof', 'sql', 'fin_party_check.sql'), 'utf8');

export default async function mcb1(f) {
  const s = suite('mcb1');
  const { admin, hr } = f.tokens;
  const { tag } = f;
  const fin = await financeFixture(f, { loans: true });
  const fm = fin.tokens.financemanager;
  const acc = fin.tokens.accountant;
  const ctx = {};

  const checks = (label) => {
    assertLoanConsistent(label);
    eq(sqlScript(PARTY_CHECK), '', `${label}: fin_party_check.sql`);
  };
  const box = (label, fundId, more = {}) => createAccount(fm, { nameAr: `KPROOF-MCB ${label} ${tag}`, fundId, date: dayOffset(-10), ...more });
  const isMain = async (id) => (await api('GET', `${A}/${id}`, fm)).isMain;
  const mark = (id, main = true, token = fm, expected = [204]) => api('POST', `${A}/${id}/main`, token, { isMain: main }, expected);
  const active = (id, isActive) => api('POST', `${A}/${id}/status`, fm, { isActive }, [204]);
  const main = () => sql1(`select coalesce(string_agg("Id"::text, ','), '-') from fin."FinancialAccounts" where "IsMain"`);

  await s.proof(0, 'Setup: a fund with no account; a loan box with two paid loans', async () => {
    const fund = async (letter) => (await api('POST', '/api/finance/funds', fm, { code: `MC${letter}${tag}`.slice(0, 20), nameAr: `KPROOF-صندوق MCB ${letter} ${tag}`, notes: null }, [201])).id;
    ctx.fund = await fund('A');
    ctx.other = await fund('B');
    const base = await setup(f, fm, 'MCB');
    const type = await product(f, fm, { name: 'MCB 1200', amount: 1200, rate: 0, months: 12 });
    ctx.loanBox = await loanAccount(f, fm, { label: 'خزينة MCB', fund: 5000, date: dayOffset(-10) });
    ctx.loans = [];
    ctx.before = main();
    for (const name of ['أول', 'ثان']) {
      const { id } = await borrower(f, acc, { center: base.center, village: base.village, name });
      const loan = await registerLoan(acc, { borrowerId: id, productId: type, projectId: base.project });
      await payout(acc, fm, loan, ctx.loanBox);
      ctx.loans.push(loan);
    }
    checks('mcb1 0');
  });

  await s.proof(1, 'A new box is not the main one while another runs; marking one takes the mark off the other, also across funds', async () => {
    ctx.bank = await box('بنك', ctx.fund, { type: 'Bank', bankName: 'KPROOF', accountNumber: tag });
    ctx.a = await box('أ', ctx.fund, { opening: 100 });
    ctx.b = await box('ب', ctx.fund, { opening: 100 });
    eq(main(), ctx.before, 'nobody is chosen for them');
    await mark(ctx.a);
    eq(main(), ctx.a, 'the one mark of the association');
    const far = await box('هـ', ctx.other);
    await mark(far);
    eq(main(), far, 'moved to a box of another fund');
    await mark(ctx.a);
    await mark(ctx.b);
    eq(`${await isMain(ctx.a)} ${await isMain(ctx.b)}`, 'false true', 'moved');
    await mark(ctx.b);
    eq(main(), ctx.b, 'marked twice, still the one');
    const listed = await api('GET', A, fm);
    eq(listed.filter((x) => x.isMain).map((x) => x.id).join(), ctx.b, 'the list says it');
    checks('mcb1 1');
  });

  await s.proof(2, 'A bank account and a stopped box → 409; stopping it takes the mark off; the only box started again gets it back', async () => {
    await expectError('POST', `${A}/${ctx.bank}/main`, fm, { isMain: true }, 409, 'Finance.MainBoxCashOnly');
    eq(main(), ctx.b, 'a refusal leaves the mark where it was');
    const [c, d] = [await box('ج', ctx.other), await box('د', ctx.other)];
    await mark(c);
    await active(c, false);
    eq(main(), '-', 'stopped: no mark');
    await expectError('POST', `${A}/${c}/main`, fm, { isMain: true }, 409, 'Finance.MainBoxCashOnly');
    await active(c, true);
    eq(main(), '-', 'another box runs, so nobody is chosen for them');
    await active(c, false);
    await active(d, false);
    // Every other running box, out of the way for a moment (boxes with money can't be stopped).
    const running = sqlScript('select "Id" from fin."FinancialAccounts" where "Type" = 1 and "IsActive"').split('\n').map((id) => `'${id}'`).join();
    sql1(`update fin."FinancialAccounts" set "IsActive" = false where "Id" in (${running})`);
    try {
      await active(d, true);
      eq(main(), d, 'the only one running');
    } finally {
      sql1(`update fin."FinancialAccounts" set "IsActive" = true where "Id" in (${running})`);
    }
  });

  await s.proof(3, 'The loans\' lookup: the main box is first and says so; without a mark no row does', async () => {
    const lookup = () => api('GET', `${L}/lookups/accounts`, fm);
    await mark(ctx.loanBox);
    const rows = await lookup();
    eq(`${rows[0].id} ${rows.filter((r) => r.isMain).length}`, `${ctx.loanBox} 1`, 'first, and the only one');
    await mark(ctx.loanBox, false);
    eq((await lookup()).filter((r) => r.isMain).length, 0, 'no mark');
    if (ctx.before !== '-') await mark(ctx.before);
  });

  await s.proof(4, 'No fund at all 404, no permission 403; marks and transfers on the same two boxes at once: one mark, no deadlock', async () => {
    const u = await newUser(admin, 'mcb1scoped', ['FinanceManager']);
    await api('POST', `/api/employees/${u.id}/permissions/deny`, admin, { permission: 'Finance.Funds.AllFunds', reason: 'KPROOF', expiresAt: null }, [200, 204]);
    ctx.scoped = await userToken(admin, u);
    await expectError('POST', `${A}/${ctx.a}/main`, ctx.scoped, { isMain: true }, 404, 'Finance.AccountNotFound');
    await setFundAccess(admin, ctx.other, u.id, true);
    await expectError('POST', `${A}/${ctx.a}/main`, hr, { isMain: true }, 403);
    const deadlocks = apiLogCount('40P01');
    for (let i = 0; i < 6; i += 1) {
      const moves = await Promise.all([[ctx.a, ctx.b], [ctx.b, ctx.a]].map(async ([fromAccountId, toAccountId]) => (await api('POST', '/api/finance/transfers', fm, {
        date: today(), amount: 1, fundId: fundOf(fromAccountId), fromAccountId, toAccountId, paymentMethod: null, reference: null, notes: 'KPROOF' }, [201])).id));
      const seen = await Promise.all([
        attempt('POST', `${A}/${ctx.a}/main`, fm, { isMain: true }), attempt('POST', `${A}/${ctx.b}/main`, fm, { isMain: true }),
        ...moves.map((id) => attempt('POST', `${T}/${id}/submit`, fm)),
      ]);
      eq(seen.map((r) => r.status).join(' '), '204 204 204 204', 'all four');
      ok([ctx.a, ctx.b].includes(main()), 'exactly one mark');
    }
    eq(apiLogCount('40P01') - deadlocks, 0, 'no 40P01 in the API log');
    checks('mcb1 4');
  });

  await s.proof(5, 'Today inside a checked period of the loans\' fund: the write-off and its reversal are 409, and nothing changes; after it both work', async () => {
    const [first, second] = ctx.loans;
    const writeOff = async (loan) => {
      const body = new FormData();
      body.append('reason', `KPROOF MCB ${tag}`);
      const res = await fetch(`${API}${L}/${loan}/write-off`, { method: 'POST', headers: { Authorization: `Bearer ${fm}` }, body });
      const data = await res.json().catch(() => null);
      return { status: res.status, code: data?.title ?? null, id: data?.id ?? null };
    };
    const done = await writeOff(first);
    eq(done.status, 201, 'before the check');
    const box0 = await loanAccount(f, fm, { label: 'خزينة جرد MCB', fund: 1, date: dayOffset(-10) });
    const count = (await api('POST', R, fm, { accountId: box0, kind: 'CashCount', asOfDate: today(), notes: `KPROOF MCB ${tag}` })).id;
    try {
      await api('PUT', `${R}/${count}/cash-count`, fm, { lines: [{ denomination: 1, count: 1 }] }, [204]);
      await api('POST', `${R}/${count}/submit`, fm, { reason: null }, [200, 204]);
      const refused = await writeOff(second);
      eq(`${refused.status} ${refused.code}`, '409 Finance.PeriodReconciled', 'the write-off');
      eq(loanRow(second).status, LOAN.Active, 'the loan is as it was');
      await expectError('POST', `${L}/${first}/write-offs/${done.id}/reverse`, fm, { reason: 'KPROOF' }, 409, 'Finance.PeriodReconciled');
      eq(loanRow(first).status, LOAN.WrittenOff, 'still written off');
    } finally {
      sql1(`update fin."Reconciliations" set "AsOfDate" = '${dayOffset(-10)}' where "Id" = '${count}'`);
    }
    await api('POST', `${L}/${first}/write-offs/${done.id}/reverse`, fm, { reason: 'KPROOF' }, [200, 204]);
    eq(loanRow(first).status, LOAN.Active, 'reversed');
    eq((await writeOff(second)).status, 201, 'written off');
    checks('mcb1 5');
  });

  await s.proof(6, '?supplierId=: what pays the supplier and what comes from them, with the other filters; nothing outside the caller\'s funds', async () => {
    const notes = `KPROOF MCB6 ${tag}`;
    const bought = await expense(fm, { accountId: ctx.a, amount: 3, payeeSupplierId: f.ids.vendor, payeeText: null, notes });
    const given = await income(fm, { accountId: ctx.a, amount: 4, sourceSupplierId: f.ids.vendor, sourceText: null, notes });
    await expense(fm, { accountId: ctx.a, amount: 5, notes });
    await submit(fm, given);
    const find = async (query, token = fm) => (await api('GET', `${T}?supplierId=${f.ids.vendor}&search=${encodeURIComponent(notes)}${query}`, token)).items.map((x) => x.id).sort().join();
    eq(await find(''), [bought, given].sort().join(), 'both sides, and only the supplier\'s');
    eq(await find('&type=Expense'), bought, 'with the type');
    eq(await find('&needsAction=true'), bought, 'with what waits');
    eq(await find('', ctx.scoped), '', 'another fund\'s user');
    await expectError('GET', `${T}?supplierId=${f.ids.vendor}`, hr, undefined, 403);
    checks('mcb1 6');
  });

  await s.proof(7, 'The starting balance\'s row: who entered it, when, in which fund; the other rows say nothing of it', async () => {
    const { rows } = await api('GET', `/api/finance/reports/account-statement?accountId=${ctx.a}&from=${dayOffset(-30)}&to=${today()}&size=100`, fm);
    const [opening, ...rest] = rows;
    const who = await api('GET', '/api/employees/me', fm);
    eq(`${opening.entryType} ${opening.amount} ${opening.fundNameAr}`, `Opening 100 KPROOF-صندوق MCB A ${tag}`, 'what and where');
    ok(opening.enteredByNameAr && opening.enteredAtUtc.startsWith(new Date().toISOString().slice(0, 10)), JSON.stringify(opening));
    eq(opening.enteredByNameAr, who.displayName, 'who');
    ok(rest.length > 0 && rest.every((r) => r.entryType !== 'Opening' && r.enteredByNameAr === null && r.enteredAtUtc === null), 'the others');
  });

  return s.results;
}
