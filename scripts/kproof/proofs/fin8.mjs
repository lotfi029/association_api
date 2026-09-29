// FINANCE F8 (docs/FINANCE-EXEC-PLAN.md §6): the §5 reports and the dashboard, each identity proved against psql. A fresh
// KPROOF fund carries a known history (an opening before the period, a bank opened inside it, an income, an expense whose
// payee text looks like a formula, an intra-fund and an inter-fund transfer, a reconciliation gain, a reversal), so the fund
// statement's identity is checked on exact numbers. Plus: the Kitchen report against the Kitchen-fund statement, the
// sponsorship groupings against each other and psql, overdue aging buckets, the register and dashboard counts against
// psql, the CSV guard and export permission, fund scope, and the EF command count per report (the C10 rule).
// Non-admin users: kproof.accountant, kproof.financemanager, kproof.kitchenaccountant, kproof.cook.
import { readFileSync } from 'node:fs';
import { api, dayOffset, eq, log, ok, request, sql1, suite, today, userToken } from './lib.mjs';
import { approve, assertConsistent, createAccount, expectError, expense, financeFixture, FUND, income, reverse, submit } from './finlib.mjs';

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
    (await api('POST', '/api/finance/transfers', acc, { date, amount, fromAccountId, toAccountId, paymentMethod: null, reference: null, notes: 'KPROOF F8' })).id);
  const commands = async (fn) => {
    const path = process.env.AMS_API_LOG;
    const countNow = () => readFileSync(path, 'utf8').split('Executed DbCommand').length - 1;
    const before = countNow();
    const result = await fn();
    await new Promise((r) => setTimeout(r, 300));
    return { result, commands: countNow() - before };
  };

  // ---- the known history of a fresh fund ----
  const fund = (await api('POST', '/api/finance/funds', fm, { code: `F8${f.tag}`.slice(0, 20), nameAr: `KPROOF-صندوق التقارير ${f.tag}`, nameEn: null, notes: null }, [201])).id;
  const cash = await createAccount(fm, { nameAr: `KPROOF-F8 خزينة ${f.tag}`, fundId: fund, opening: 1000, date: dayOffset(-20) });
  const bank = await createAccount(fm, { nameAr: `KPROOF-F8 بنك ${f.tag}`, type: 'Bank', fundId: fund, opening: 500, date: dayOffset(-12), accountNumber: `F8-${f.tag}` });
  const genCash = await createAccount(fm, { nameAr: `KPROOF-F8 خزينة عامة ${f.tag}`, fundId: GEN, opening: 0, date: dayOffset(-20) });
  const inc = await approved(() => income(acc, { accountId: cash, amount: 300, date: dayOffset(-10) }));
  const exp = await approved(async () => (await api('POST', '/api/finance/expenses', acc, {
    date: dayOffset(-8), amount: 100, accountId: cash, categoryId: sql1(`select "Id" from fin."TransactionCategories" where "Code" = 'GENERAL-EXP'`),
    paymentMethod: null, payeeSupplierId: null, payeeBeneficiaryId: null, payeeText: '=HYPERLINK("http://x","y")', reference: '-5', notes: null,
    kitchenId: null, seasonId: null, productionOrderId: null }, [201])).id);
  await transfer(cash, bank, 200, dayOffset(-6));
  await transfer(cash, genCash, 50, dayOffset(-5));
  const rec = (await api('POST', '/api/finance/reconciliations', acc, { accountId: cash, kind: 'CashCount', asOfDate: dayOffset(-3), notes: null })).id;
  await api('PUT', `/api/finance/reconciliations/${rec}/cash-count`, acc, { lines: [{ denomination: 200, count: 4 }, { denomination: 100, count: 1 }, { denomination: 50, count: 1 }, { denomination: 10, count: 1 }] });
  await api('POST', `/api/finance/reconciliations/${rec}/submit`, acc, { reason: 'KPROOF F8: زيادة عشرة' });
  await api('POST', `/api/finance/reconciliations/${rec}/approve`, fm, undefined, [200]);
  // cash at -3: 1000 + 300 − 100 − 200 − 50 = 950; counted 800 + 100 + 50 + 10 = 960 → +10.
  const kitCash = await createAccount(fm, { nameAr: `KPROOF-F8 خزينة المطبخ ${f.tag}`, fundId: KIT, opening: 200, date: dayOffset(-20) });
  await approved(() => expense(acc, { accountId: kitCash, amount: 40, date: dayOffset(-4), category: 'KITCHEN-PURCH', kitchenId: f.ids.kitchen, seasonId: f.ids.season }));
  const revExp = await reverse(acc, exp);
  await approve(fm, revExp);
  log(`  fund ${fund}: cash opening 1000 (-20), bank opening 500 (-12), income 300 (-10), expense 100 (-8), cash→bank 200 (-6), cash→General 50 (-5), count +10 (-3), expense reversed (today)`);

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
      sponsorSupplierId: f.ids.donor, beneficiaryId: f.ids.beneficiary, fundId: null, categoryId: null, amount: 100, preset: 'Monthly', intervalUnit: null,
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
    await expectError('GET', `${Rp}/account-statement?accountId=${cash}&from=${from}&to=${to}`, t, undefined, 404, 'Finance.AccountNotFound');
    const b = await api('GET', `${Rp}/balances`, t);
    eq(b.funds.map((x) => x.fundId).join(','), KIT, 'only the Kitchen fund');
    const reg = await api('GET', `${Rp}/register?size=1`, t);
    const psql = num(sql1(`select count(*) from fin."FinancialTransactions" where "FundId" = '${KIT}' or "ToFundId" = '${KIT}'`));
    log(`  register ${reg.totalCount} = psql Kitchen-fund documents ${psql}`);
    eq(reg.totalCount, psql, 'register in scope');
    assertConsistent('end of fin8');
  });

  void inc;
  return s.results;
}
