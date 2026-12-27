// ACW1 (association_docs#135): a bank check, a cash count, the date lock and an account's statement use EVERY movement on the
// account, whoever is looking; the documents of other funds are not named to a user limited to some funds. Proofs:
//   0  setup: funds A and B, a cash box and a bank with movements of both
//   1  a count needs all the funds (403 NeedsAllFunds); an open one blocks a second one (409 OpenExists)
//   2  cash count: the system balance is the whole account's; the difference stands on the fund that was picked
//   3  the date lock: a check of the other fund locks its dates for both users
//   4  bank check: the movements of both funds are its candidates; difference 0
//   5  statement: rows, running balance and totals equal for both users; the other fund's rows are not named
//   6  the same statement as CSV, by page, newest first; the cash movement report agrees with it
//   7  the account's own figures: balance, last check, what waits
//   8  a user with no fund at all: 404 everywhere; a user of a fund never opens a count (404)
//   9  NO answer the limited user got in this run holds an id, a number or a name of the other fund's documents
//  10  the money checks
//
// Users: kproof.financemanager (all funds) and two fresh finance managers without Finance.Funds.AllFunds, one per fund.
import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { API_URL } from '../../lib/ams-client.mjs';
import { api, dayOffset, eq, fail, log, ok, REPO, request, sql, sql1, suite, today, userToken } from './lib.mjs';
import { balanceOf, balanceProblems, createAccount, financeFixture, setFundAccess, sqlScript, submit } from './finlib.mjs';
import { parseCsv } from './csv1.mjs';
import { newUser } from './rvlib.mjs';

const WORDS = 'حركة من صندوق آخر';
const R = '/api/finance/reconciliations';
const Rp = '/api/finance/reports';
const checkSql = (name) => readFileSync(join(REPO, 'scripts', 'kproof', 'sql', `${name}.sql`), 'utf8');

export default async function acw1(f) {
  const s = suite('acw1');
  const { admin } = f.tokens;
  const { tag } = f;
  const fm = (await financeFixture(f)).tokens.financemanager;
  const ctx = {};
  const secrets = new Map(); // what -> text the limited user must never read
  const answers = []; // [what, text] of everything the limited user was answered

  /** One request as the limited user, kept for proof 9. JSON is parsed first: the API may escape Arabic letters. */
  const asLimited = async (method, path, body, expected = [200], code = null) => {
    const r = await request(method, path, { token: ctx.limited.token, body });
    answers.push([`${method} ${path}`, typeof r.data === 'string' ? r.data : JSON.stringify(r.data)]);
    const title = r.data?.title;
    if (!expected.includes(r.status) || (code && title !== code)) {
      fail(`${method} ${path} (limited) -> ${r.status} ${title ?? ''} ${r.data?.detail ?? ''} (expected ${expected} ${code ?? ''})`);
    }
    return r.data;
  };
  const asAll = async (method, path, body, expected = [200], code = null) => {
    const r = await request(method, path, { token: fm, body });
    if (!expected.includes(r.status) || (code && r.data?.title !== code)) {
      fail(`${method} ${path} (all funds) -> ${r.status} ${r.data?.title ?? ''} ${r.data?.detail ?? ''} (expected ${expected} ${code ?? ''})`);
    }
    return r.data;
  };
  const csvOf = async (path, token) => {
    const res = await fetch(`${API_URL}${path}`, { headers: { Authorization: `Bearer ${token}` } });
    const text = await res.text(); // drops the BOM
    eq(res.status, 200, `${path} status`);
    return text;
  };
  const numberOf = (id) => sql1(`select "Number" from fin."FinancialTransactions" where "Id" = '${id}'`);

  /** A document of fund B, posted unless `draft`: everything that could name it goes into `secrets`. */
  const otherFundDoc = async (kind, accountId, amount, date, label, { draft = false } = {}) => {
    const party = `KPROOF-طرف مخفي ${label} ${tag}`;
    const reference = `HIDREF-${label}-${tag}`;
    const notes = `KPROOF-ملاحظة مخفية ${label} ${tag}`;
    const body = kind === 'income'
      ? { sourceSupplierId: null, sourceText: party, categoryId: ctx.incomeCategory }
      : { payeeSupplierId: null, payeeFamilyId: null, payeeText: party, productionOrderId: null, categoryId: ctx.expenseCategory };
    const { id } = await api('POST', `/api/finance/${kind}s`, fm,
      { date, amount, accountId, fundId: ctx.B, paymentMethod: null, reference, notes, kitchenId: null, seasonId: null, ...body }, [201]);
    if (!draft) await submit(fm, id);
    secrets.set(`${label} id`, id);
    secrets.set(`${label} number`, numberOf(id));
    secrets.set(`${label} party`, party);
    secrets.set(`${label} reference`, reference);
    secrets.set(`${label} notes`, notes);
    return id;
  };
  const ownIncome = async (accountId, amount, date) => (await asLimited('POST', '/api/finance/incomes', {
    date, amount, accountId, fundId: ctx.A, categoryId: ctx.ownCategory, paymentMethod: null, sourceSupplierId: null, sourceText: `KPROOF-ACW1 متبرع ${tag}`,
    reference: null, notes: 'KPROOF', kitchenId: null, seasonId: null }, [201])).id;
  const post = (id, expected = [204], code = null) => asLimited('POST', `/api/finance/transactions/${id}/submit`, undefined, expected, code);
  const limitedTo = async (fund) => {
    const u = await newUser(admin, 'acw1scoped', ['FinanceManager']);
    await api('POST', `/api/employees/${u.id}/permissions/deny`, admin,
      { permission: 'Finance.Funds.AllFunds', reason: `KPROOF ACW1 ${tag}`, expiresAt: null }, [200, 204]);
    if (fund) await setFundAccess(admin, fund, u.id, true);
    return { ...u, token: await userToken(admin, u) }; // the denied permission leaves the token on a new sign-in
  };

  await s.proof(0, 'setup: a cash box and a bank of fund A that also hold posted movements of fund B', async () => {
    const fund = async (letter) => (await api('POST', '/api/finance/funds', fm,
      { code: `ACW${letter}${tag}`.slice(0, 20), nameAr: `KPROOF-صندوق ACW1 ${letter} ${tag}`, notes: null }, [201])).id;
    ctx.A = await fund('A');
    ctx.B = await fund('B');
    const category = async (letter, nameAr, direction) => (await api('POST', '/api/finance/categories', fm,
      { code: `ACW${letter}${tag}`.slice(0, 30), nameAr: `KPROOF-${nameAr} ${tag}`, direction, appliesTo: 'AnyFund', parentId: null }, [201])).id;
    ctx.ownCategory = await category('O', 'بند ظاهر', 'Income');
    ctx.incomeCategory = await category('I', 'بند إيراد مخفي', 'Income');
    ctx.expenseCategory = await category('E', 'بند صرف مخفي', 'Expense');
    secrets.set('fund B id', ctx.B);
    secrets.set('fund B name', `KPROOF-صندوق ACW1 B ${tag}`);
    secrets.set('income category id', ctx.incomeCategory);
    secrets.set('income category', `KPROOF-بند إيراد مخفي ${tag}`);
    secrets.set('expense category id', ctx.expenseCategory);
    secrets.set('expense category', `KPROOF-بند صرف مخفي ${tag}`);

    ctx.cash = await createAccount(fm, { nameAr: `KPROOF-ACW1 خزينة ${tag}`, fundId: ctx.B, date: dayOffset(-20) });
    ctx.bank = await createAccount(fm, { nameAr: `KPROOF-ACW1 بنك ${tag}`, type: 'Bank', fundId: ctx.B, date: dayOffset(-20), accountNumber: `ACW1-${tag}` });
    for (const [name, account] of [['cash', ctx.cash], ['bank', ctx.bank]]) {
      ctx[`${name}In`] = await otherFundDoc('income', account, 1000, dayOffset(-14), `${name}In`);
      ctx[`${name}Out`] = await otherFundDoc('expense', account, 300, dayOffset(-6), `${name}Out`);
    }
    await otherFundDoc('expense', ctx.cash, 40, dayOffset(-2), 'cashDraft', { draft: true });

    // The bank's check is posted (dates up to -9 locked), the box's stays open.
    ctx.bankCheck = (await asAll('POST', R, { accountId: ctx.bank, kind: 'BankStatement', asOfDate: dayOffset(-9), notes: null }, [201])).id;
    const rows = await asAll('GET', `${R}/${ctx.bankCheck}/candidates`);
    await asAll('PUT', `${R}/${ctx.bankCheck}/cleared-items`, { ledgerEntryIds: rows.map((c) => c.ledgerEntryId) }, [204]);
    await asAll('PUT', `${R}/${ctx.bankCheck}/statement-balance`, { statementBalance: 1000 }, [204]);
    await asAll('POST', `${R}/${ctx.bankCheck}/submit`, { reason: null });
    ctx.openCount = (await asAll('POST', R, { accountId: ctx.cash, kind: 'CashCount', asOfDate: dayOffset(-1), notes: null }, [201])).id;
    for (const [name, id] of [['bank check', ctx.bankCheck], ['open count', ctx.openCount]]) {
      secrets.set(`${name} id`, id);
      secrets.set(`${name} number`, sql1(`select "Number" from fin."Reconciliations" where "Id" = '${id}'`));
    }

    ctx.limited = await limitedTo(ctx.A);
    ctx.none = await limitedTo(null);
    for (const account of [ctx.cash, ctx.bank]) await post(await ownIncome(account, 200, dayOffset(-8)));
    for (const account of [ctx.cash, ctx.bank]) {
      eq(balanceOf(account), 900, 'balance: 1000 - 300 of fund B, 200 of fund A');
      eq(Number(sql1(`select count(distinct "FundId") from fin."MoneyLedger" where "AccountId" = '${account}'`)), 2, 'movements of two funds');
    }
  });

  await s.proof(1, 'A count needs all the funds: 403 for a limited user; an open one: a second is 409 OpenExists', async () => {
    const body = { accountId: ctx.cash, kind: 'CashCount', asOfDate: dayOffset(-1), notes: null };
    await asLimited('POST', R, body, [403], 'Reconciliation.NeedsAllFunds');
    await asLimited('POST', `${R}/${ctx.openCount}/cancel`, { reason: 'KPROOF' }, [404], 'Reconciliation.NotFound');
    await asAll('POST', R, body, [409], 'Reconciliation.OpenExists');
    await asAll('POST', `${R}/${ctx.openCount}/cancel`, { reason: 'KPROOF' }, [204]);
  });

  await s.proof(2, 'Cash count: system balance 900, the whole account; 880 counted → −20, one adjustment of 20 on the fund that was picked', async () => {
    const id = (await asAll('POST', R, { accountId: ctx.cash, kind: 'CashCount', asOfDate: dayOffset(-1), notes: null }, [201])).id;
    ctx.count = id;
    const lines = [[200, 4], [50, 1], [20, 1], [10, 1]].map(([denomination, count]) => ({ denomination, count }));
    await asAll('PUT', `${R}/${id}/cash-count`, { lines }, [204]);
    const d = await asAll('GET', `${R}/${id}`);
    eq(`${d.previewSystemBalance} ${d.countedBalance} ${d.previewDifference}`, '900 880 -20', 'system, counted, difference');
    const done = await asAll('POST', `${R}/${id}/submit`, { reason: 'KPROOF: نقص عشرين جنيهًا', fundId: ctx.A });
    eq(done.difference, -20, 'posted difference');
    eq(sql1(`select "Amount" || ' ' || "AdjustmentSign" || ' ' || "FundId" from fin."FinancialTransactions" where "Id" = '${done.adjustmentTransactionId}'`),
      `20.00 -1 ${ctx.A}`, 'the adjustment: amount, sign, fund');
    eq(balanceOf(ctx.cash), 880, 'balance = counted');
    eq((await asAll('GET', `${R}/${id}`)).systemBalance, 900, 'the stored system balance');
  });

  await s.proof(3, 'Date lock: the other fund\'s check of −9 refuses a posting of −10 for both users, and a new check of −9', async () => {
    const mine = await ownIncome(ctx.bank, 10, dayOffset(-10));
    await post(mine, [409], 'Finance.PeriodReconciled');
    await asAll('POST', `/api/finance/transactions/${mine}/submit`, undefined, [409], 'Finance.PeriodReconciled');
    const body = { accountId: ctx.bank, kind: 'BankStatement', asOfDate: dayOffset(-9), notes: null };
    await asAll('POST', R, body, [409], 'Reconciliation.BeforeLastReconciled');
    eq(balanceOf(ctx.bank), 900, 'nothing was posted');
    // The count of -1 locks the box for both.
    const late = await ownIncome(ctx.cash, 10, dayOffset(-3));
    await post(late, [409], 'Finance.PeriodReconciled');
    await asAll('POST', `/api/finance/transactions/${late}/submit`, undefined, [409], 'Finance.PeriodReconciled');
    for (const id of [mine, late]) await asLimited('POST', `/api/finance/transactions/${id}/cancel`, { reason: 'KPROOF' }, [200, 204]);
  });

  await s.proof(4, 'Bank check: the movements of both funds are its candidates; difference 0; its date is the last check for both users', async () => {
    const lastOf = async (call) => (await call('GET', `/api/finance/accounts/${ctx.bank}`)).lastReconciledOn;
    eq(await lastOf(asLimited), dayOffset(-9), 'limited: the last check is the other fund\'s');
    eq(await lastOf(asAll), dayOffset(-9), 'all funds: the same');

    const id = (await asAll('POST', R, { accountId: ctx.bank, kind: 'BankStatement', asOfDate: dayOffset(-1), notes: null }, [201])).id;
    ctx.check = id;
    const rows = await asAll('GET', `${R}/${id}/candidates`);
    eq(rows.map((c) => c.amount).join(), '200,-300', 'the movements of both funds (the 1000 was cleared by the check before)');
    ok(rows.every((c) => c.transactionNumber && c.transactionId && c.otherFund === false), 'both named');
    const d = await asAll('GET', `${R}/${id}`);
    eq(`${d.previewSystemBalance} ${d.previewOutstandingIn} ${d.previewOutstandingOut}`, '900 200 300', 'system balance, outstanding in and out');
    await asAll('PUT', `${R}/${id}/cleared-items`, { ledgerEntryIds: rows.map((c) => c.ledgerEntryId) }, [204]);
    await asAll('PUT', `${R}/${id}/statement-balance`, { statementBalance: 900 }, [204]);
    const done = await asAll('POST', `${R}/${id}/submit`, { reason: null });
    ok(done.difference === 0 && done.adjustmentTransactionId === null, 'no difference, no adjustment');
    eq(await lastOf(asAll), dayOffset(-1), 'the new last check');
  });

  const statement = (from, extra = '') => `${Rp}/account-statement?accountId=${ctx.cash}&from=${from}&to=${today()}${extra}`;
  const figures = (r) => JSON.stringify([r.opening, r.closing, r.totalCount, r.rows.map((x) => [x.ledgerEntryId, x.date, x.amount, x.running])]);
  /** What a row of the other fund may carry besides its date, amount, running balance, kind and row key: the words. */
  const unnamed = (x) => x.otherFund === true && x.counterpartyAr === WORDS
    && [x.transactionId, x.number, x.transactionType, x.categoryNameAr, x.reference].every((v) => v === null);

  await s.proof(5, 'Statement: the same rows, running balance and totals for both users; the other fund\'s rows are «حركة من صندوق آخر»', async () => {
    const seen = await asLimited('GET', statement(dayOffset(-10)));
    const all = await asAll('GET', statement(dayOffset(-10)));
    log(`  limited: opening ${seen.opening}; ${seen.rows.map((x) => `${x.date} ${x.number ?? x.counterpartyAr} ${x.amount} → ${x.running}`).join(' ; ')}; closing ${seen.closing}`);
    eq(figures(seen), figures(all), 'figures of both users');
    eq(`${seen.opening} ${seen.rows.map((x) => `${x.amount}→${x.running}`).join(' ')} ${seen.closing}`, '1000 200→1200 -300→900 -20→880 880', 'the exact figures');
    eq(seen.rows.map(unnamed).join(), 'false,true,false', 'only the other fund\'s row is unnamed');
    ok([seen.rows[0], seen.rows[2]].every((x) => x.number && x.transactionId && x.categoryNameAr && x.otherFund === false), 'the user\'s own rows are named');
    eq(all.rows[1].number, numberOf(ctx.cashOut), 'all funds: the same row by its number');
    ok(all.rows.every((x) => x.otherFund === false && x.counterpartyAr !== WORDS), 'all funds: nothing is hidden');

    const whole = await asLimited('GET', statement(dayOffset(-20)));
    eq(`${whole.opening} ${whole.rows.map((x) => x.running).join(' ')}`, '0 1000 1200 900 880', 'from the first movement');
    eq(whole.rows.map(unnamed).join(), 'true,false,true,false', 'both rows of the other fund are unnamed');
  });

  await s.proof(6, 'The CSV, a page of two and newest first agree; the cash movement report gives the statement\'s figures', async () => {
    const path = statement(dayOffset(-10), '&size=5000&format=csv');
    const text = await csvOf(path, ctx.limited.token);
    answers.push([`GET ${path}`, text]);
    const [head, , ...body] = parseCsv(text).filter((r) => r.length > 1);
    log(`  ${body.map((r) => r.join(' | ')).join(' ; ')}`);
    eq(`${Number(head[8])} ${Number(head[10])}`, '1000 880', 'opening and closing');
    eq(body.map((r) => `${Number(r[6])}→${Number(r[7])}`).join(' '), '200→1200 -300→900 -20→880', 'amounts and running balance');
    eq(body[1].slice(2, 6).join('|'), `||${WORDS}|`, 'document, category, party and reference of the other fund\'s row');
    const full = await csvOf(path, fm);
    ok(full.includes(secrets.get('cashOut number')) && full.includes(secrets.get('cashOut party')) && !full.includes(WORDS), 'all funds: the CSV names it');

    const page = await asLimited('GET', statement(dayOffset(-10), '&size=2&page=2'));
    eq(`${page.opening} ${page.rows.map((x) => x.running).join()} ${page.totalCount}`, '1000 880 3', 'page 2');
    const newest = await asLimited('GET', statement(dayOffset(-10), '&sort=-date'));
    eq(newest.rows.map((x) => x.running).join(), '880,900,1200', 'newest first');

    // Without a fund the report gives the account's own figures; with one, that fund's part of it (association_docs#134).
    const movement = async (call, fund = '') => {
      const m = (await call('GET', `${Rp}/cash-movement?from=${dayOffset(-10)}&to=${today()}${fund}`)).accounts.find((a) => a.accountId === ctx.cash);
      return `${m.opening} ${m.in} ${m.out} ${m.closing} ${m.rows}`;
    };
    for (const [who, call] of [['limited', asLimited], ['all funds', asAll]]) {
      eq(await movement(call), '1000 200 320 880 3', `${who}: the cash movement report`);
      eq(await movement(call, `&fundId=${ctx.A}`), '0 200 20 180 2', `${who}: the report of fund A, its part`);
    }
    eq(await movement(asAll, `&fundId=${ctx.B}`), '1000 0 300 700 1', 'the report of fund B, the rest');
  });

  await s.proof(7, 'The account\'s window and list: balance, last check and what waits are the same for both users', async () => {
    const short = (a) => `${a.balance} ${a.lastReconciledOn} ${a.pendingIn} ${a.pendingOut}`;
    for (const [who, call] of [['limited', asLimited], ['all funds', asAll]]) {
      eq(short(await call('GET', `/api/finance/accounts/${ctx.cash}`)), `880 ${dayOffset(-1)} 0 40`, `${who}: the window`);
      eq(short((await call('GET', `/api/finance/accounts?fundId=${ctx.A}`)).find((a) => a.id === ctx.cash)), `880 ${dayOffset(-1)} 0 40`, `${who}: the list`);
    }
  });

  await s.proof(8, 'A user with no fund: 404 on the account, its statement, its CSV and a new check; a limited user opens no count', async () => {
    const refused = async (user, method, path, code, body) => {
      const r = await request(method, path, { token: user.token, body });
      eq(`${r.status} ${r.data?.title}`, `404 ${code}`, `${method} ${path}`);
    };
    await refused(ctx.none, 'GET', `/api/finance/accounts/${ctx.cash}`, 'Finance.AccountNotFound');
    await refused(ctx.none, 'GET', statement(dayOffset(-10)), 'Finance.AccountNotFound');
    await refused(ctx.none, 'GET', statement(dayOffset(-10), '&format=csv'), 'Finance.AccountNotFound');
    await refused(ctx.none, 'POST', R, 'Finance.AccountNotFound', { accountId: ctx.cash, kind: 'CashCount', asOfDate: today(), notes: null });
    for (const user of [ctx.none, ctx.limited]) {
      await refused(user, 'GET', `${R}/${ctx.count}`, 'Reconciliation.NotFound');
      await refused(user, 'GET', `${R}/${ctx.check}/candidates`, 'Reconciliation.NotFound');
    }
  });

  await s.proof(9, 'No answer to the limited user holds an id, number, party, reference, note, category or fund of the other fund\'s documents', async () => {
    await asLimited('GET', `${R}?accountId=${ctx.cash}`);
    await asLimited('GET', `${R}?accountId=${ctx.bank}`);
    ok(secrets.size >= 35 && [...secrets.values()].every((v) => v && v.length > 5), `the searched texts are real (${secrets.size})`);
    ok(answers.length >= 20, `the answers were kept (${answers.length})`);
    const found = [];
    for (const [path, text] of answers) {
      for (const [what, secret] of secrets) if (text?.includes(secret)) found.push(`${path}: ${what}`);
    }
    ok(found.length === 0, `named to the limited user:\n${found.join('\n')}`);
    log(`  ${answers.length} answers searched for ${secrets.size} texts: none found`);
  });

  await s.proof(10, 'Money checks: every balance = its movements, and the party ledger agrees with the money ledger', async () => {
    eq(balanceProblems(), '', 'fin_balance_check.sql');
    eq(sqlScript(checkSql('fin_party_check')), '', 'fin_party_check.sql');
  });

  return s.results;
}
