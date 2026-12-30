// FINANCE F8 (docs/FINANCE-EXEC-PLAN.md §6): the §5 reports and the dashboard, each identity proved against psql. A fresh
// KPROOF fund carries a known history (an opening before the period, a bank opened inside it, an income, an expense whose
// payee text looks like a formula, an intra-fund and an inter-fund transfer, a reconciliation gain, a reversal), so the fund
// statement's identity is checked on exact numbers. Plus: the Kitchen report against the Kitchen-fund statement, the
// sponsorship groupings against each other and psql, overdue aging buckets, the register and dashboard counts against
// psql, the CSV guard and export permission, fund scope, and the EF command count per report (the C10 rule).
// Non-admin users: kproof.accountant, kproof.financemanager, kproof.kitchenaccountant, kproof.cook.
import { readFileSync } from 'node:fs';
import { instant, missing, parseCsv, sorted } from '../inv3/reports.mjs';
import { api, dayOffset, eq, log, ok, request, sql, sql1, suite, today, userToken, waitFor } from './lib.mjs';
import { approve, assertConsistent, categoryId, createAccount, expectError, expense, financeFixture, FUND, income, reverse, submit, fundOf, fundTransfer, serveModule } from './finlib.mjs';

export default async function fin8(f) {
  const s = suite('fin8');
  const { admin } = f.tokens;
  const fin = await financeFixture(f, { scoped: true });
  const acc = fin.tokens.accountant;
  const fm = fin.tokens.financemanager;
  const kacc = fin.tokens.kitchenaccountant;
  const GEN = FUND.general();
  const KIT = FUND.kitchen();
  const Rp = '/api/finance/reports';
  const from = dayOffset(-15);
  const to = today();
  const num = (x) => Number(x);
  const approved = async (fn) => { const id = await fn(); await submit(acc, id); await approve(fm, id); return id; };
  const transfer = async (fromAccountId, toAccountId, amount, date) => approved(async () =>
    (await api('POST', '/api/finance/transfers', acc, { date, amount, fundId: fundOf(fromAccountId), fromAccountId, toAccountId, paymentMethod: null, reference: null, notes: 'KPROOF F8' })).id);
  const commands = async (fn) => {
    const path = process.env.AMS_API_LOG;
    const countNow = () => readFileSync(path, 'utf8').split('Executed DbCommand').length - 1;
    // The fewest of three reads: a check of what waits, after an earlier save, adds commands of its own (association_docs#293).
    const counts = [];
    let result;
    for (let i = 0; i < 3; i += 1) {
      const before = countNow();
      result = await fn();
      await new Promise((r) => setTimeout(r, 300));
      counts.push(countNow() - before);
    }
    return { result, commands: Math.min(...counts) };
  };

  // ---- the known history of a fresh fund ----
  const fund = (await api('POST', '/api/finance/funds', fm, { code: `F8${f.tag}`.slice(0, 20), nameAr: `KPROOF-صندوق التقارير ${f.tag}`, notes: null }, [201])).id;
  const cash = await createAccount(fm, { nameAr: `KPROOF-F8 خزينة ${f.tag}`, fundId: fund, opening: 1000, date: dayOffset(-20) });
  const bank = await createAccount(fm, { nameAr: `KPROOF-F8 بنك ${f.tag}`, type: 'Bank', fundId: fund, opening: 500, date: dayOffset(-12), accountNumber: `F8-${f.tag}` });
  const genCash = await createAccount(fm, { nameAr: `KPROOF-F8 خزينة عامة ${f.tag}`, fundId: GEN, opening: 0, date: dayOffset(-20) });
  const inc = await approved(() => income(acc, { accountId: cash, amount: 300, date: dayOffset(-10) }));
  const exp = await approved(async () => (await api('POST', '/api/finance/expenses', acc, {
    date: dayOffset(-8), amount: 100, accountId: cash, fundId: fundOf(cash), categoryId: sql1(`select "Id" from fin."TransactionCategories" where "Code" = 'GENERAL-EXP'`),
    paymentMethod: null, payeeSupplierId: null, payeeFamilyId: null, payeeText: '=HYPERLINK("http://x","y")', reference: '-5', notes: null,
    kitchenId: null, seasonId: null, productionOrderId: null }, [201])).id);
  await transfer(cash, bank, 200, dayOffset(-6));
  await approved(() => fundTransfer(acc, { fundId: fund, toFundId: GEN, accountId: cash, amount: 50, date: dayOffset(-5) }));
  const rec = (await api('POST', '/api/finance/reconciliations', acc, { accountId: cash, kind: 'CashCount', asOfDate: dayOffset(-3), notes: null })).id;
  await api('PUT', `/api/finance/reconciliations/${rec}/cash-count`, acc, { lines: [{ denomination: 200, count: 4 }, { denomination: 100, count: 1 }, { denomination: 50, count: 2 }, { denomination: 10, count: 1 }] });
  await api('POST', `/api/finance/reconciliations/${rec}/submit`, acc, { reason: 'KPROOF F8: زيادة عشرة', fundId: fund });
  // NOAPP: submit already posted the reconciliation (no approve step).
  // cash at -3: 1000 + 300 − 100 − 200 = 1000 (the 50 changed its fund, not its box); counted 800 + 100 + 100 + 10 = 1010 → +10.
  const kitCash = await createAccount(fm, { nameAr: `KPROOF-F8 خزينة المطبخ ${f.tag}`, fundId: KIT, opening: 200, date: dayOffset(-20) });
  await approved(() => expense(acc, { accountId: kitCash, amount: 40, date: dayOffset(-4), category: 'KITCHEN-PURCH', kitchenId: f.ids.kitchen, seasonId: f.ids.season }));
  const revExp = await reverse(acc, exp);
  await approve(fm, revExp);
  log(`  fund ${fund}: cash opening 1000 (-20), bank opening 500 (-12), income 300 (-10), expense 100 (-8), cash→bank 200 (-6), 50 to the general fund, in the box (-5), count +10 (-3), expense reversed (today)`);

  let statement;
  await s.proof(1, 'Fund statement identity: opening + openings + income − expense + tin − tout + adj ± + rev ± = closing = Σ ledger ≤ to (psql), on exact numbers', async () => {
    const { result, commands: n } = await commands(() => api('GET', `${Rp}/fund-statement?fundId=${fund}&from=${from}&to=${to}`, acc));
    statement = result;
    const r = statement;
    log(`  ${JSON.stringify({ opening: r.opening, newAccountOpenings: r.newAccountOpenings, income: r.income, expense: r.expense, transfersIn: r.transfersIn, transfersOut: r.transfersOut, interFundIn: r.interFundIn, interFundOut: r.interFundOut, adjustmentsIn: r.adjustmentsIn, adjustmentsOut: r.adjustmentsOut, reversalsIn: r.reversalsIn, reversalsOut: r.reversalsOut, closing: r.closing })} ; ${n} commands`);
    const identity = r.opening + r.newAccountOpenings + r.income - r.expense + r.transfersIn - r.transfersOut + r.adjustmentsIn - r.adjustmentsOut + r.reversalsIn - r.reversalsOut;
    eq(identity, r.closing, 'identity');
    const psqlClosing = num(sql1(`select coalesce(sum("Amount"),0) from fin."MoneyLedger" where "FundId" = '${fund}' and "Date" <= '${to}'`));
    const psqlOpening = num(sql1(`select coalesce(sum("Amount"),0) from fin."MoneyLedger" where "FundId" = '${fund}' and "Date" < '${from}'`));
    log(`  psql: opening ${psqlOpening}, closing ${psqlClosing}`);
    eq(r.closing, psqlClosing, 'closing = psql Σ ledger ≤ to');
    eq(r.opening, psqlOpening, 'opening = psql Σ ledger < from');
    eq([r.opening, r.newAccountOpenings, r.income, r.expense, r.transfersIn, r.transfersOut, r.interFundIn, r.interFundOut, r.adjustmentsIn, r.reversalsIn, r.closing].join(','),
      '1000,500,300,100,200,250,0,50,10,100,1760', 'the exact figures');
    ok(n <= 12, `a bounded number of commands (${n})`);
  });

  await s.proof(2, 'Account statement: running balance per row; the last row = closing = psql Σ ledger ≤ to; page 2 continues page 1', async () => {
    const all = await api('GET', `${Rp}/account-statement?accountId=${cash}&from=${from}&to=${to}&size=50`, acc);
    log(`  rows: ${all.rows.map((x) => `${x.date} ${x.number} ${x.amount} → ${x.running}${x.counterpartyAr ? ` [${x.counterpartyAr}]` : ''}`).join(' ; ')}`);
    const last = all.rows[all.rows.length - 1].running;
    const psql = num(sql1(`select sum("Amount") from fin."MoneyLedger" where "AccountId" = '${cash}' and "Date" <= '${to}'`));
    eq(last, all.closing, 'last running = closing');
    eq(all.closing, psql, 'closing = psql');
    const p1 = await api('GET', `${Rp}/account-statement?accountId=${cash}&from=${from}&to=${to}&page=1&size=2`, acc);
    const { result: p2, commands: n } = await commands(() => api('GET', `${Rp}/account-statement?accountId=${cash}&from=${from}&to=${to}&page=2&size=2`, acc));
    eq(p2.rows[0].running, p1.rows[1].running + p2.rows[0].amount, 'page 2 starts from page 1');
    eq(p2.rows[0].running, all.rows[2].running, 'page 2 row 1 = full row 3');
    log(`  page 2: ${n} commands`);
  });

  await s.proof(3, 'Balances as of a date = psql Σ ledger ≤ date per account; cash + bank = total; movement: opening + in − out = closing per account', async () => {
    const asOf = dayOffset(-7);
    const { result: b, commands: n } = await commands(() => api('GET', `${Rp}/balances?asOf=${asOf}&fundId=${fund}`, acc));
    const ours = b.funds[0];
    const psqlCash = num(sql1(`select coalesce(sum("Amount"),0) from fin."MoneyLedger" where "AccountId" = '${cash}' and "Date" <= '${asOf}'`));
    const psqlBank = num(sql1(`select coalesce(sum("Amount"),0) from fin."MoneyLedger" where "AccountId" = '${bank}' and "Date" <= '${asOf}'`));
    log(`  as of ${asOf}: cash ${ours.cash} (psql ${psqlCash}), bank ${ours.bank} (psql ${psqlBank}), total ${ours.total} ; ${n} commands`);
    eq(ours.cash, psqlCash, 'cash');
    eq(ours.bank, psqlBank, 'bank');
    eq(ours.cash + ours.bank, ours.total, 'total');
    for (const kind of ['cash', 'bank']) {
      const m = await api('GET', `${Rp}/${kind}-movement?from=${from}&to=${to}&fundId=${fund}`, acc);
      for (const a of m.accounts) eq(a.opening + a.in - a.out, a.closing, `${kind} movement ${a.number}`);
      eq(m.opening + m.in - m.out, m.closing, `${kind} movement total`);
      log(`  ${kind}-movement: opening ${m.opening}, in ${m.in}, out ${m.out}, closing ${m.closing}`);
    }
  });

  await s.proof(4, 'Income & expense: transfers and adjustments excluded; totals = the fund statement\'s; the reversal shows as Reversed', async () => {
    const { result: r, commands: n } = await commands(() => api('GET', `${Rp}/income-expense?from=${from}&to=${to}&fundId=${fund}`, acc));
    log(`  income ${r.income}, expense ${r.expense}, reversedIncome ${r.reversedIncome}, reversedExpense ${r.reversedExpense} ; rows ${r.rows.length} ; ${n} commands`);
    eq(r.income, statement.income, 'income = fund statement');
    eq(r.expense, statement.expense, 'expense = fund statement');
    eq(r.reversedExpense, 100, 'the reversed expense');
  });

  await s.proof(5, 'Kitchen report = Kitchen-fund statement (expense, inter-fund funding received) for the same period; auto drafts and review counts = psql', async () => {
    const k = await api('GET', `${Rp}/kitchen?from=${from}&to=${to}`, fm);
    const ks = await api('GET', `${Rp}/fund-statement?fundId=${KIT}&from=${from}&to=${to}`, fm);
    log(`  kitchen report: expense ${k.expense}, funding ${k.fundingReceived}, balance ${k.balance}, open auto drafts ${k.openAutoDrafts}, needs review ${k.needsReview}`);
    log(`  kitchen-fund statement: expense ${ks.expense}, inter-fund in ${ks.interFundIn}, closing ${ks.closing}`);
    eq(k.expense, ks.expense, 'expense');
    ok(k.byKitchen.some((x) => x.id === f.ids.kitchen && x.amount >= 40), 'the fixture kitchen carries its expense');
    ok(k.bySeason.some((x) => x.id === f.ids.season && x.amount >= 40), 'and its season');
    const one = await api('GET', `${Rp}/kitchen?from=${from}&to=${to}&kitchenId=${f.ids.kitchen}&seasonId=${f.ids.season}`, fm);
    eq(one.expense, 40, 'filtered to the fixture kitchen and season');
    eq(k.fundingReceived, ks.interFundIn, 'funding received');
    eq(k.balance, ks.closing, 'balance');
    eq(k.openAutoDrafts, num(sql1(`select count(*) from fin."FinancialTransactions" where "FundId" = '${KIT}' and "IsSystemGenerated" and "Status" in (1,2)`)), 'open auto drafts = psql');
    eq(k.needsReview, num(sql1(`select count(*) from fin."FinancialTransactions" where "FundId" = '${KIT}' and "NeedsReview" and "Status" not in (4,5)`)), 'needs review = psql');
  });

  await s.proof(6, 'Sponsorships report: the three groupings add up to the same total; received = psql Σ PaidAmount; overdue aging buckets = psql', async () => {
    const sp = (await api('POST', '/api/finance/sponsorships', acc, {
      sponsorSupplierId: f.ids.donor, familyId: f.ids.beneficiary, fundId: null, categoryId: null, amount: 100, preset: 'Monthly', intervalUnit: null,
      intervalCount: null, startDate: dayOffset(-100), endDate: dayOffset(20), purpose: `KPROOF F8 ${f.tag}`, notes: null })).id;
    await api('POST', `/api/finance/sponsorships/${sp}/activate`, acc, undefined, [204]);
    const totals = [];
    for (const g of ['sponsorship', 'sponsor', 'beneficiary']) {
      const r = await api('GET', `${Rp}/sponsorships?groupBy=${g}`, fm);
      totals.push(r.total);
      eq(r.rows.reduce((a, x) => a + x.received, 0).toFixed(2), r.total.received.toFixed(2), `${g} rows add up`);
    }
    eq(JSON.stringify(totals[0]), JSON.stringify(totals[1]), 'sponsor total = sponsorship total');
    eq(JSON.stringify(totals[0]), JSON.stringify(totals[2]), 'beneficiary total = sponsorship total');
    const psqlPaid = num(sql1(`select coalesce(sum("PaidAmount"),0) from fin."SponsorshipInstallments"`));
    log(`  total ${JSON.stringify(totals[0])} ; psql Σ PaidAmount ${psqlPaid}`);
    eq(totals[0].received, psqlPaid, 'received = psql');

    const { result: aging, commands: n } = await commands(() => api('GET', `${Rp}/overdue-aging?sponsorId=${f.ids.donor}`, fm));
    const mine = aging.rows.filter((x) => x.sponsorshipId === sp);
    log(`  aging (this sponsorship): ${mine.map((x) => `#${x.seqNo} due ${x.dueDate} +${x.graceDays}d → ${x.daysOverdue} days, ${x.bucket}`).join(' ; ')} ; ${n} commands`);
    const grace = num(sql1(`select coalesce((select "GraceDays" from fin."SponsorSettings" where "SupplierId" = '${f.ids.donor}'), (select "Value"::int from fin."Settings" where "Key" = 'Finance.SponsorshipGraceDays'))`));
    const psqlOverdue = sql1(`select count(*) || '|' || coalesce(sum("ExpectedAmount" - "PaidAmount"),0) from fin."SponsorshipInstallments"
      where "SponsorshipId" = '${sp}' and "State" = 1 and "PaidAmount" < "ExpectedAmount" and "DueDate" + ${grace} < '${today()}'::date`);
    eq(`${mine.length}|${mine.reduce((a, x) => a + x.outstanding, 0).toFixed(2)}`, psqlOverdue, 'overdue count|amount = psql');
    for (const x of mine) eq(x.bucket, x.daysOverdue <= 30 ? '1-30' : x.daysOverdue <= 60 ? '31-60' : x.daysOverdue <= 90 ? '61-90' : '90+', `bucket of #${x.seqNo}`);
    ok(new Set(mine.map((x) => x.bucket)).size >= 3, 'the schedule spans several buckets');
  });

  await s.proof(7, 'Register and dashboard counts = psql (the finance manager sees every fund)', async () => {
    const reg = await api('GET', `${Rp}/register?status=PendingApproval&size=1`, fm);
    const dash = await api('GET', '/api/finance/dashboard', fm);
    const pending = num(sql1(`select count(*) from fin."FinancialTransactions" where "Status" = 2`));
    const review = num(sql1(`select count(*) from fin."FinancialTransactions" where "NeedsReview" and "Status" not in (4,5)`));
    const drafts = num(sql1(`select count(*) from fin."FinancialTransactions" where "IsSystemGenerated" and "Status" = 1 and "AccountId" is null and "Type" = 2`));
    log(`  register pending ${reg.totalCount}, dashboard pending ${dash.pendingApprovals} (psql ${pending}); needs review ${dash.needsReview} (psql ${review}); drafts awaiting an account ${dash.draftsAwaitingAccount} (psql ${drafts}); stale accounts ${dash.accountsNotReconciled.length}`);
    eq(reg.totalCount, pending, 'register');
    eq(dash.pendingApprovals, pending, 'dashboard pending');
    eq(dash.needsReview, review, 'needs review');
    eq(dash.draftsAwaitingAccount, drafts, 'drafts awaiting an account');
    ok(!dash.accountsNotReconciled.some((a) => a.accountId === cash), 'the reconciled cash box is not stale');
  });

  await s.proof(8, 'CSV: BOM, formula-looking text neutralised with an apostrophe, numbers untouched; export needs Reports.Export (403), a bad format 400, the cook 403', async () => {
    const res = await fetch(`${process.env.AMS_API_URL ?? 'http://localhost:5280'}${Rp}/account-statement?accountId=${cash}&from=${from}&to=${to}&format=csv`,
      { headers: { Authorization: `Bearer ${acc}` } });
    const bytes = Buffer.from(await res.arrayBuffer());
    const text = bytes.toString('utf8');
    log(`  ${res.status} ${res.headers.get('content-type')} ; first bytes ${[...bytes.subarray(0, 3)].map((b) => b.toString(16)).join(' ')}`);
    eq(res.status, 200, 'csv status');
    ok(bytes[0] === 0xef && bytes[1] === 0xbb && bytes[2] === 0xbf, 'UTF-8 BOM');
    const line = text.split('\n').find((l) => l.includes('HYPERLINK'));
    log(`  the expense line: ${line?.trim()}`);
    ok(line.includes(`"'=HYPERLINK(""http://x"",""y"")"`), 'the formula text starts with an apostrophe (and is quoted)');
    ok(line.includes(`'-5`), 'a text reference starting with - is neutralised');
    ok(/,-100(\.00)?,/.test(line), 'the negative amount stays a number');
    await expectError('GET', `${Rp}/balances?format=xml`, acc, undefined, 400, 'Finance.ReportFormatInvalid');
    eq((await request('GET', `${Rp}/balances`, { token: f.tokens.cook })).status, 403, 'cook');
    const u = fin.users.kitchenaccountant;
    await api('POST', `/api/employees/${u.id}/permissions/deny`, admin, { permission: 'Finance.Reports.Export', reason: 'KPROOF F8', expiresAt: null }, [200, 204]);
    try {
      const t = await userToken(admin, u);
      await expectError('GET', `${Rp}/balances?format=csv`, t, undefined, 403, 'Report.ExportNotPermitted');
      eq((await request('GET', `${Rp}/balances`, { token: t })).status, 200, 'JSON still allowed');
    } finally {
      await api('DELETE', `/api/employees/${u.id}/permissions/Finance.Reports.Export`, admin, undefined, [200, 204]);
    }
  });

  await s.proof(9, 'Fund scope on reports: the kitchen-only accountant gets 404 on a General fund statement and sees only the Kitchen fund in balances and the register', async () => {
    const t = await userToken(admin, fin.users.kitchenaccountant);
    await expectError('GET', `${Rp}/fund-statement?fundId=${GEN}&from=${from}&to=${to}`, t, undefined, 404, 'Finance.FundNotFound');
    const theirs = await api('GET', `${Rp}/account-statement?accountId=${cash}&from=${from}&to=${to}`, t);
    ok(theirs.rows.length > 0 && theirs.rows.every((x) => x.otherFund && x.number === null), 'an account of others: its movements, unnamed');
    const b = await api('GET', `${Rp}/balances`, t);
    eq(b.funds.map((x) => x.fundId).join(','), KIT, 'only the Kitchen fund');
    const reg = await api('GET', `${Rp}/register?size=1`, t);
    const psql = num(sql1(`select count(*) from fin."FinancialTransactions" where "FundId" = '${KIT}' or "ToFundId" = '${KIT}'`));
    log(`  register ${reg.totalCount} = psql Kitchen-fund documents ${psql}`);
    eq(reg.totalCount, psql, 'register in scope');
    assertConsistent('end of fin8');
  });

  // ---------------- issue 119: the account statement and the register sort by a column title ----------------
  // After proof 9 on purpose: this adds documents to the fund whose exact figures proofs 1-8 assert.
  const API_URL = process.env.AMS_API_URL ?? 'http://localhost:5280';
  const same = (actual, expected, what) => {
    const at = actual.findIndex((x, i) => x !== expected[i]);
    if (actual.length !== expected.length || at >= 0) ok(false, `${what}: ${actual.length} rows for ${expected.length}, first difference at ${at}: got ${actual[at]}, expected ${expected[at]}`);
  };
  const sortOf = (sort) => (sort ? `&sort=${sort}` : '');
  /** Every page (1-based, `size`) of a report; `check` sees each reply. */
  const readAll = async (path, sort, size, { token = fm, check = () => {} } = {}) => {
    const rows = [];
    for (let page = 1; ; page++) {
      const r = await api('GET', `${path}&page=${page}&size=${size}${sortOf(sort)}`, token);
      check(r);
      rows.push(...r.rows);
      if (page * size >= r.totalCount) return rows;
    }
  };
  const csvOf = async (path, sort, page, size) => {
    const res = await fetch(`${API_URL}${path}&format=csv&page=${page}&size=${size}${sortOf(sort)}`, { headers: { Authorization: `Bearer ${fm}` } });
    ok(res.status === 200, `csv ${path} ${sort} -> ${res.status}`);
    return parseCsv((await res.text()).replaceAll('\r', '').trimEnd());
  };
  let box;
  const statementAt = (a, b) => `${Rp}/account-statement?accountId=${box}&from=${a}&to=${b}`;
  const registerAt = `${Rp}/register?fundId=${fund}`;

  await s.proof(10, 'Sort data: an account with several movements on one day, posted in another order than their dates; documents in four states, with and without an account, a category, a review flag', async () => {
    // A box of its own: the reconciliation of `cash` above locks its days up to -3.
    box = await createAccount(fm, { nameAr: `KPROOF-F8 خزينة ترتيب 10 ${f.tag}`, fundId: fund, opening: 1000, date: dayOffset(-20) });
    const second = await createAccount(fm, { nameAr: `KPROOF-F8 خزينة ترتيب 9 ${f.tag}`, fundId: fund, opening: 0, date: dayOffset(-20) });
    const inOut = (fn, amount, day) => approved(() => fn(acc, { accountId: box, amount, date: dayOffset(day) }));
    await transfer(kitCash, box, 20, dayOffset(-4));
    await inOut(income, 300, -7);
    await inOut(expense, 100, -7);
    await inOut(income, 300, -7);
    await inOut(income, 40, -9);
    await inOut(expense, 50, -7);
    await transfer(box, second, 60, dayOffset(-4));
    await transfer(kitCash, box, 30, dayOffset(-4));
    await approved(() => fundTransfer(acc, { fundId: KIT, toFundId: fund, accountId: kitCash, amount: 10, date: dayOffset(-4) }));
    await inOut(expense, 10, 0);

    const draft = (amount, day) => expense(acc, { accountId: second, amount, date: dayOffset(day) });
    for (const amount of [7, 6, 5]) await draft(amount, -6);
    for (const amount of [8, 300]) await api('POST', `/api/finance/transactions/${await draft(amount, -5)}/cancel`, acc, { reason: 'KPROOF F8' }, [204]);
    // NOAPP left no way to reject a document; the ones rejected before it are still listed. Two are staged as they look.
    for (const [amount, hours] of [[9, 5], [11, 30]]) {
      sql(`update fin."FinancialTransactions" set "Status" = 4, "SubmittedBy" = "CreatedBy", "SubmittedAtUtc" = now() - interval '${hours + 1} hours',
        "RejectedBy" = "CreatedBy", "RejectedAtUtc" = now() - interval '${hours} hours', "RejectReason" = 'KPROOF F8' where "Id" = '${await draft(amount, -2)}'`);
    }

    // The system's own documents: a vendor receipt while this fund serves the store is a draft with no account; one paid and then
    // cancelled in the store needs review.
    const wh = (await api('POST', '/api/inventory/warehouses', admin, { code: `KP8-${f.tag}`, nameAr: `KPROOF-F8 مخزن ${f.tag}`, warehouseType: 'Main', categoryId: '0193a000-0000-7000-8000-00000000c001', address: null, notes: 'KPROOF F8' })).id;
    const back = await serveModule(admin, fund, 'Inventory');
    const product = await f.product('F8');
    const [open, paid] = [await f.receipt(wh, [[product, 2, 6]]), await f.receipt(wh, [[product, 3, 5]])];
    const documentOf = (receipt) => waitFor(() => sql1(`select "Id" from fin."FinancialTransactions" where "SourceReceiptId" = '${receipt}'`), 'the draft of the receipt');
    await documentOf(open);
    const doc = await documentOf(paid);
    await back();
    await api('PUT', `/api/finance/transactions/${doc}`, acc, {
      date: dayOffset(-4), amount: 15, accountId: box, categoryId: categoryId('GENERAL-EXP'), paymentMethod: null, sourceSupplierId: null, sourceText: null,
      payeeSupplierId: null, payeeFamilyId: null, payeeText: 'KPROOF', reference: null, notes: null, fromAccountId: null, toAccountId: null }, [204]);
    await submit(acc, doc);
    await f.cancelEntry(paid);
    await waitFor(() => sql1(`select "NeedsReview" from fin."FinancialTransactions" where "Id" = '${doc}'`) === 't', 'the review flag');
    assertConsistent('fin8 sort data');
  });

  await s.proof(11, 'Account statement: no sort = oldest first; newest first is the same rows reversed, each with the same balance after it, on every page; opening and closing keep their meaning', async () => {
    const row = (r) => `${r.ledgerEntryId} ${r.amount} ${r.running}`;
    for (const [a, b] of [[from, to], [dayOffset(-7), dayOffset(-4)]]) {
      const psql = JSON.parse(sql(`select json_agg(json_build_array("Id", "Amount", running, "Date") order by "Date", "PostedAtUtc", "Id")
        from (select *, sum("Amount") over (order by "Date", "PostedAtUtc", "Id") running from fin."MoneyLedger" where "AccountId" = '${box}') x where "Date" between '${a}' and '${b}'`));
      const expected = psql.map(([id, amount, running]) => `${id} ${amount} ${running}`);
      const perDay = Math.max(...Object.values(psql.reduce((days, [, , , d]) => ({ ...days, [d]: (days[d] ?? 0) + 1 }), {})));
      ok(expected.length >= 8 && perDay >= 4, `${expected.length} movements, ${perDay} on one day`);
      const opening = num(sql1(`select sum("Amount") from fin."MoneyLedger" where "AccountId" = '${box}' and "Date" < '${a}'`));
      const closing = num(sql1(`select sum("Amount") from fin."MoneyLedger" where "AccountId" = '${box}' and "Date" <= '${b}'`));
      const check = (r) => { eq(r.opening, opening, 'opening'); eq(r.closing, closing, 'closing'); eq(r.totalCount, expected.length, 'total'); };
      for (const size of [1, 3, 200]) {
        const [plain, oldest, newest] = await Promise.all([null, 'date', '-date'].map((sort) => readAll(statementAt(a, b), sort, size, { token: acc, check })));
        same(plain.map(row), expected, `no sort, pages of ${size}`);
        same(oldest.map(row), expected, `sort=date, pages of ${size}`);
        same(newest.map(row), [...expected].reverse(), `sort=-date, pages of ${size}`);
        eq(newest[0].running, closing, 'the newest row shows the closing balance');
        eq(newest.at(-1).running - newest.at(-1).amount, opening, 'the oldest row starts from the opening balance');
      }
      log(`  ${a} to ${b}: opening ${opening}, ${expected.length} movements (${perDay} on one day), closing ${closing}`);
    }
  });

  const yes = (v) => (v ? 'نعم' : '—');
  const at = (iso) => (iso ? instant(iso) : null);
  const typeAr = { Income: 'قبض', Expense: 'صرف', Transfer: 'تحويل', Adjustment: 'تسوية فرق', Reversal: 'عكس', FundTransfer: 'تحويل بين الصناديق' };
  const statusAr = { Draft: 'مسودة', PendingApproval: 'بانتظار الترحيل', Approved: 'مُرحّل', Rejected: 'مرفوض', Cancelled: 'ملغي' };
  const registerKeys = ['name', 'status', 'date', 'amount', 'fund', 'account', 'category', 'system', 'review', 'created', 'submitted', 'approved', 'rejected', 'cancelled'];

  await s.proof(12, 'Register: no sort = date then number, newest first; every column title both ways over several pages: no row lost or repeated, a missing value last, equal rows in the default order', async () => {
    const valueOf = {
      name: (r) => typeAr[r.type], status: (r) => statusAr[r.status], date: (r) => r.date, amount: (r) => r.amount,
      fund: (r) => r.fundNameAr, account: (r) => r.accountNameAr, category: (r) => r.categoryNameAr,
      system: (r) => yes(r.isSystemGenerated), review: (r) => yes(r.needsReview), created: (r) => at(r.createdAtUtc),
      submitted: (r) => at(r.submittedAtUtc), approved: (r) => at(r.approvedAtUtc), rejected: (r) => at(r.rejectedAtUtc), cancelled: (r) => at(r.cancelledAtUtc),
    };
    eq(Object.keys(valueOf).join(), registerKeys.join(), 'every column title is proved');
    const gaps = ['account', 'category', 'system', 'review', 'submitted', 'approved', 'rejected', 'cancelled'];
    const ids = (rows) => rows.map((r) => r.id);
    const all = await readAll(registerAt, null, 200);
    same(ids(all), JSON.parse(sql1(`select json_agg("Id" order by "Date" desc, "Number" desc) from fin."FinancialTransactions" where "FundId" = '${fund}' or "ToFundId" = '${fund}'`)), 'no sort');
    ok(all.length >= 20, `${all.length} documents`);
    const size = Math.ceil(all.length / 3);
    same(ids(await readAll(registerAt, null, size)), ids(all), `no sort, pages of ${size}`);
    for (const key of registerKeys) {
      const values = all.map(valueOf[key]);
      ok(new Set(values).size > 1, `${key}: one value in every row proves nothing`);
      if (gaps.includes(key)) ok(values.some(missing) && !values.every(missing), `${key}: needs rows with and without a value`);
      const [up, down] = await Promise.all([key, `-${key}`].map((sort) => readAll(registerAt, sort, size)));
      same(ids(up), ids(sorted(all, valueOf[key], false)), `sort=${key}`);
      same(ids(down), ids(sorted(all, valueOf[key], true)), `sort=-${key}`);
    }
    for (const key of ['amount', 'date', 'fund']) ok(new Set(all.map(valueOf[key])).size < all.length, `${key}: two equal values prove the tie`);
    // the two boxes of the sort data: the name that ends in 9 before the one that ends in 10
    const boxes = async (sort) => [...new Set((await readAll(registerAt, sort, size)).map((r) => / خزينة ترتيب (\d+) /.exec(r.accountNameAr)?.[1]).filter(Boolean))].join();
    eq(await boxes('account'), '9,10', 'sort=account: 9 before 10');
    eq(await boxes('-account'), '10,9', 'sort=-account: 10 before 9');
    log(`  ${all.length} documents, pages of ${size}, ${registerKeys.length} keys both ways`);
  });

  await s.proof(13, 'The CSV follows the sort, on its second page too; the statement\'s balances and first line stay', async () => {
    const line = (r) => `${r.number} ${r.amount} ${r.running}`;
    for (const sort of [null, 'date', '-date']) {
      const list = (await readAll(statementAt(from, to), sort, 200)).map(line);
      const rows = async (page, size) => {
        const [head, , ...lines] = await csvOf(statementAt(from, to), sort, page, size);
        eq(num(head[8]), 1000, 'the opening balance in the first line');
        return lines.map((l) => `${l[2]} ${num(l[6])} ${num(l[7])}`);
      };
      same(await rows(1, 5000), list, `statement csv sort=${sort}`);
      same(await rows(2, 3), list.slice(3, 6), `statement csv sort=${sort}, page 2`);
    }
    for (const sort of [null, 'name', '-account', '-rejected', 'amount']) {
      const list = (await readAll(registerAt, sort, 200)).map((r) => r.number);
      const rows = async (page, size) => (await csvOf(registerAt, sort, page, size)).slice(1).map((l) => l[0]);
      same(await rows(1, 5000), list, `register csv sort=${sort}`);
      same(await rows(2, 5), list.slice(5, 10), `register csv sort=${sort}, page 2`);
    }
  });

  await s.proof(14, 'An unknown or empty key is 400 and the Arabic message lists the keys; the statement refuses every title but the date; a sort never widens the fund scope', async () => {
    for (const [path, keys, more] of [[statementAt(from, to), ['date'], ['running', 'debit', 'name']], [registerAt, registerKeys, ['number', 'Name']]]) {
      for (const sort of ['bogus', '', '-', `--${keys[0]}`, ...more]) {
        const res = await request('GET', `${path}&sort=${sort}`, { token: fm });
        eq(res.status, 400, `${path} sort=«${sort}»`);
        const text = JSON.stringify(res.data);
        ok(text.includes('الترتيب المتاح') && keys.every((k) => text.includes(k)), `the message lists the keys: ${text}`);
      }
    }
    const t = await userToken(admin, fin.users.kitchenaccountant);
    const others = (await api('GET', `${statementAt(from, to)}&sort=-date`, t)).rows.filter((x) => x.otherFund);
    ok(others.length > 0 && others.every((x) => x.number === null), 'the statement names no other fund\'s document');
    const day = dayOffset(-4);
    const psql = JSON.parse(sql1(`select json_agg("Id" order by "Id") from fin."FinancialTransactions" where "Date" = '${day}' and ("FundId" = '${KIT}' or "ToFundId" = '${KIT}')`));
    for (const sort of ['fund', '-account', '-approved']) {
      const rows = await readAll(`${Rp}/register?from=${day}&to=${day}`, sort, 200, { token: t });
      same(rows.map((r) => r.id).sort(), psql, `the Kitchen fund's documents only, sort=${sort}`);
    }
    assertConsistent('end of the fin8 sorts');
  });

  void inc;
  return s.results;
}
