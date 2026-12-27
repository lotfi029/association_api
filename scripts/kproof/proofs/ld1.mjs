// LOAN-DELIVERY (docs/LOAN-DELIVERY-REVIEW.md rev. 2.1 §2.1, §2.2, §4 steps 2-6): the readiness read, the D-LD-1 seed and
// the API half of the end-to-end script. Users: the seeded Admin, kproof.financemanager (second approver),
// kproof.loansofficer (FundAccess removed, then granted), a fresh employee holding only a custom role without Loans.View.
//
// FRESH vs DEV: a database whose name ends in `_fresh` (AMS_KPROOF_DB) AND that no loan runner has touched yet (the seeded
// account is the loan fund's only account, no loan product exists) is a fresh install - absolute values are asserted. Any
// other database - dev, or a fresh one after fin10-fin15 in a full suite run - is checked by deltas.
// AMS_LD1_RESTART (optional) is a shell command that restarts the API under test (scripts/kproof/restart-api.sh ...); with
// it, proof 5 restarts the API and reads the seed again; the deactivate case runs on a fresh database only (C-5).
import { spawnSync } from 'node:child_process';
import { api, DB, eq, fail, log, ok, REPO, sleep, sql1, suite, today, userToken } from './lib.mjs';
import { apiLogCount, approve, assertBalanced, assertLoanConsistent, categoryId, expectError, financeFixture, FUND, setFundAccess, submit, fundOf } from './finlib.mjs';
import { borrower, LOAN, loanRow, product, registerLoan, setup } from './loanlib.mjs';
import { newUser } from './rvlib.mjs';

const SEEDED_NAME = 'خزينة القرض الحسن';
const SEED_LINE = 'Loan fund account: seeded';

export default async function ld1(f) {
  const s = suite('ld1');
  const { admin } = f.tokens;
  const fin = await financeFixture(f, { loans: true });
  const fm = fin.tokens.financemanager;
  const officer = fin.users.loansofficer;
  const loanFund = FUND.loan();
  const ctx = {};
  const FRESH = /_fresh$/.test(DB)
    && sql1(`select count(*) from fin."FinancialAccounts" where "FundId"='${loanFund}'`) === '1'
    && sql1('select count(*) from fin."LoanProducts"') === '0';
  const readiness = (token) => api('GET', '/api/finance/loans/readiness', token);
  const loanAccounts = () => Number(sql1(`select count(*) from fin."FinancialAccounts" where "FundId"='${loanFund}'`));
  const seeded = () => sql1(`select "Id" from fin."FinancialAccounts" where "FundId"='${loanFund}' and "NameAr"='${SEEDED_NAME}' order by "CreatedAtUtc" limit 1`);
  log(`ld1: database ${DB} → ${FRESH ? 'FRESH, untouched (absolute values)' : 'not pristine (deltas)'}`);

  await s.proof(1, 'Admin readiness: in scope; the loan fund and its seeded account; fresh = 1 account, 0 / 0, every setup count 0', async () => {
    const r = await readiness(admin);
    log(`ld1 1: Admin ${JSON.stringify(r)}`);
    ctx.before = r;
    ctx.account = seeded();
    eq(r.loanFundId, loanFund, 'loanFundId = the LOAN fund');
    eq(r.inScope, true, 'Admin (AllFunds) is in scope');
    ok(seeded(), `«${SEEDED_NAME}» exists in the loan fund`);
    if (FRESH) {
      eq(JSON.stringify({ a: r.activeAccounts, b: r.availableBalance, l: r.largestAccountAvailable, p: r.activeProducts, c: r.centersWithActiveVillage, j: r.activeProjects }),
        JSON.stringify({ a: 1, b: 0, l: 0, p: 0, c: 0, j: 0 }), 'fresh readiness');
    } else {
      ok(r.activeAccounts >= 1, 'dev: at least the loan-fund account');
    }
  });

  await s.proof(2, 'LoansOfficer without FundAccess → inScope false, activeAccounts 0, both money figures null (counts still returned)', async () => {
    await setFundAccess(admin, loanFund, officer.id, false);
    const r = await readiness(await userToken(admin, officer));
    log(`ld1 2: LoansOfficer, no FundAccess ${JSON.stringify(r)}`);
    eq(r.loanFundId, loanFund, 'loanFundId still given');
    eq(r.inScope, false, 'inScope');
    eq(r.activeAccounts, 0, 'activeAccounts');
    eq(r.availableBalance, null, 'availableBalance');
    eq(r.largestAccountAvailable, null, 'largestAccountAvailable');
    eq(r.activeProducts, ctx.before.activeProducts, 'setup counts are not fund-scoped');
  });

  await s.proof(3, 'Grant FundAccess on the loan fund, sign in again → inScope true and the seeded account is offered', async () => {
    await setFundAccess(admin, loanFund, officer.id, true);
    ctx.officer = await userToken(admin, officer);
    const r = await readiness(ctx.officer);
    log(`ld1 3: LoansOfficer, with FundAccess ${JSON.stringify(r)}`);
    eq(r.inScope, true, 'inScope');
    eq(r.activeAccounts, ctx.before.activeAccounts, 'the same accounts as Admin');
    const lookup = await api('GET', '/api/finance/loans/lookups/accounts', ctx.officer);
    ok(lookup.some((a) => a.id === ctx.account), 'the seeded account is in the loan account lookup');
  });

  await s.proof(4, 'A custom role without Finance.Loans.View → 403 on /loans/readiness', async () => {
    const name = `KPROOF-LD-${f.tag}`;
    const roleId = (await api('POST', '/api/roles', admin, { name, nameAr: `KPROOF-دور ${f.tag}`, description: 'KPROOF LD: no Loans.View (and no Finance claim - fin1 2 checks that)' }, [201])).id;
    await api('PUT', `/api/roles/${roleId}/permissions`, admin, { permissions: ['Settings.View'] }, [204]);
    const user = await newUser(admin, 'ld1-custom', [name]);
    await expectError('GET', '/api/finance/loans/readiness', user.token, undefined, 403);
    log(`ld1 4: ${user.userName} (role ${name}, Settings.View only) → 403`);
  });

  await s.proof(5, 'D-LD-1 seed: one account; a restart adds none; fresh: a deactivated seed stays deactivated across a restart', async () => {
    const restart = process.env.AMS_LD1_RESTART;
    const count0 = loanAccounts();
    const lines0 = process.env.AMS_API_LOG ? apiLogCount(SEED_LINE) : null;
    log(`ld1 5: loan-fund accounts ${count0}, seed log lines so far ${lines0}`);
    if (FRESH) eq(count0, 1, 'fresh: exactly one loan-fund account');
    if (!restart) {
      log('ld1 5: AMS_LD1_RESTART not set - restart cases skipped');
      return;
    }
    const boot = () => {
      const r = spawnSync('bash', ['-c', restart], { cwd: REPO, encoding: 'utf8' });
      if (r.status !== 0) fail(`restart failed: ${r.stderr || r.stdout}`);
      log(`ld1 5: ${r.stdout.trim().split('\n').pop()}`);
    };
    // After a restart the first pooled keep-alive socket is dead: let it fail once, then go on.
    const settle = async () => {
      for (let i = 0; i < 5; i += 1) {
        try { await readiness(admin); return; } catch { await sleep(500); }
      }
    };
    boot();
    await settle();
    eq(loanAccounts(), count0, 'restart: no account added');
    if (lines0 !== null) eq(apiLogCount(SEED_LINE), lines0, 'restart: no seed log line');
    if (!FRESH) return;
    await api('POST', `/api/finance/accounts/${ctx.account}/status`, admin, { isActive: false }, [204]);
    boot();
    await settle();
    const row = sql1(`select count(*) || ' ' || bool_or("IsActive") from fin."FinancialAccounts" where "FundId"='${loanFund}'`);
    log(`ld1 5: after deactivate + restart: ${row}`);
    eq(row, '1 false', 'still one account, still deactivated');
    eq(apiLogCount(SEED_LINE), lines0, 'no seed log line on either restart');
    await api('POST', `/api/finance/accounts/${ctx.account}/status`, admin, { isActive: true }, [204]);
  });

  await s.proof(6, 'Setup (12,000 / 10 % / 12, a center + village, a project) → each readiness count +1', async () => {
    const base = await readiness(admin);
    ctx.setup = await setup(f, admin, 'LD');
    ctx.product = await product(f, admin, { name: 'LD 12000', amount: 12000, rate: 0.1, months: 12 });
    const r = await readiness(admin);
    log(`ld1 6: ${JSON.stringify({ products: [base.activeProducts, r.activeProducts], centers: [base.centersWithActiveVillage, r.centersWithActiveVillage], projects: [base.activeProjects, r.activeProjects] })}`);
    eq(r.activeProducts, base.activeProducts + 1, 'activeProducts +1');
    eq(r.centersWithActiveVillage, base.centersWithActiveVillage + 1, 'centersWithActiveVillage +1');
    eq(r.activeProjects, base.activeProjects + 1, 'activeProjects +1');
    if (FRESH) eq(`${r.activeProducts} ${r.centersWithActiveVillage} ${r.activeProjects}`, '1 1 1', 'fresh: 1 / 1 / 1');
  });

  await s.proof(7, '50,000 «تبرعات للقرض الحسن» into «خزينة القرض الحسن», recorded by Admin, approved by the finance manager → +50,000', async () => {
    const base = await readiness(admin);
    const balance0 = Number(sql1(`select "Balance" from fin."FinancialAccounts" where "Id"='${ctx.account}'`));
    const id = (await api('POST', '/api/finance/incomes', admin, {
      date: today(), amount: 50000, accountId: ctx.account, fundId: fundOf(ctx.account), categoryId: categoryId('LOAN-DONATIONS'), paymentMethod: null, sourceSupplierId: null,
      sourceText: 'KPROOF-LD donor', reference: null, notes: `KPROOF-LD ${f.tag}`, kitchenId: null, seasonId: null,
    }, [201])).id;
    await submit(admin, id);
    await approve(fm, id);
    const approvedBy = sql1(`select u."UserName" from fin."FinancialTransactions" t join hr."AspNetUsers" u on u."Id" = t."ApprovedBy" where t."Id"='${id}'`);
    const r = await readiness(admin);
    const balance1 = Number(sql1(`select "Balance" from fin."FinancialAccounts" where "Id"='${ctx.account}'`));
    log(`ld1 7: approved by ${approvedBy}; account ${balance0} → ${balance1}; readiness available ${base.availableBalance} → ${r.availableBalance}, largest ${r.largestAccountAvailable}`);
    eq(balance1, balance0 + 50000, 'account balance +50,000 (psql)');
    eq(r.availableBalance, base.availableBalance + 50000, 'availableBalance +50,000');
    if (FRESH) eq(`${r.availableBalance} ${r.largestAccountAvailable}`, '50000 50000', 'fresh: 50,000 / 50,000');
    ctx.balance0 = balance0;
  });

  await s.proof(8, 'Officer registers + requests the payout (−12,000 reserved on both figures); a payout above the largest → 409; approval → Active, 12 × 900, net 10,800', async () => {
    const b = await borrower(f, ctx.officer, { center: ctx.setup.center, village: ctx.setup.village, name: 'مستفيد LD' });
    ctx.loan = await registerLoan(ctx.officer, { borrowerId: b.id, productId: ctx.product, projectId: ctx.setup.project });
    const base = await readiness(admin);
    const req = await api('POST', `/api/finance/loans/${ctx.loan}/payout`, ctx.officer, { accountId: ctx.account, date: null, method: null, reference: null });
    const pending = await readiness(admin);
    log(`ld1 8: payout ${req.number ?? req.transactionId} pending: available ${base.availableBalance} → ${pending.availableBalance}, largest ${base.largestAccountAvailable} → ${pending.largestAccountAvailable}`);
    eq(pending.availableBalance, base.availableBalance - 12000, 'availableBalance −12,000 while pending');
    if (FRESH) eq(`${pending.availableBalance} ${pending.largestAccountAvailable}`, '38000 38000', 'fresh: 38,000 / 38,000');
    eq(loanRow(ctx.loan).status, LOAN.PayoutPending, 'PayoutPending');

    // A second loan whose amount is above what the largest account can give → the existing check refuses it (W-3).
    const big = Math.ceil((pending.largestAccountAvailable + 1000) / 1000) * 1000;
    const bigProduct = await product(f, admin, { name: `LD ${big}`, amount: big, rate: 0, months: 10 });
    const b2 = await borrower(f, ctx.officer, { center: ctx.setup.center, village: ctx.setup.village, name: 'مستفيد LD 2' });
    const loan2 = await registerLoan(ctx.officer, { borrowerId: b2.id, productId: bigProduct, projectId: ctx.setup.project });
    const err = await expectError('POST', `/api/finance/loans/${loan2}/payout`, ctx.officer, { accountId: ctx.account, date: null, method: null, reference: null }, 409, 'Finance.InsufficientBalance');
    log(`ld1 8: payout of ${big} > largest ${pending.largestAccountAvailable} → 409 ${JSON.stringify(err?.title ?? err)}`);
    eq(loanRow(loan2).status, LOAN.Draft, 'the refused loan stays Draft');

    await approve(fm, req.transactionId);
    const row = sql1(`select "Status" || ' ' || "NetDue" || ' ' || "InstallmentCount" || ' ' || "InstallmentAmount" || ' ' || "LastInstallmentAmount" || ' ' || "CollectedAmount" from fin."Loans" where "Id"='${ctx.loan}'`);
    const inst = sql1(`select count(*) || ' ' || min("Amount") || ' ' || max("Amount") || ' ' || sum("Amount") from fin."LoanInstallments" where "LoanId"='${ctx.loan}'`);
    const last = sql1(`select "Amount" from fin."LoanInstallments" where "LoanId"='${ctx.loan}' order by "SeqNo" desc limit 1`);
    log(`ld1 8: psql loan (status netDue count installment last collected) = ${row}; installments (count min max sum) = ${inst}; last row ${last}`);
    eq(row, `${LOAN.Active} 10800.00 12 900.00 900.00 0.00`, 'Active, net 10,800, N 900, last 900');
    eq(inst, '12 900.00 900.00 10800.00', '12 installments of 900, summing to 10,800');
    eq(last, '900.00', 'last installment 900');
    if (FRESH) eq((await readiness(admin)).availableBalance, 38000, 'fresh: 38,000 after the approved payout');
  });

  await s.proof(9, 'Collect 900, approved → collected 900, remaining 9,900, available +900 (fresh: 38,900); balance and loan checks 0 rows', async () => {
    const base = await readiness(admin);
    const r = await api('POST', `/api/finance/loans/${ctx.loan}/collections`, ctx.officer, { date: today(), amount: 900, accountId: ctx.account, method: null, notes: null });
    await approve(fm, r.transactionId);
    const row = sql1(`select "CollectedAmount" || ' ' || ("NetDue" - "CollectedAmount" - "WrittenOffAmount") from fin."Loans" where "Id"='${ctx.loan}'`);
    const after = await readiness(admin);
    const balance = Number(sql1(`select "Balance" from fin."FinancialAccounts" where "Id"='${ctx.account}'`));
    log(`ld1 9: psql collected remaining = ${row}; account ${ctx.balance0} → ${balance}; readiness available ${base.availableBalance} → ${after.availableBalance}`);
    eq(row, '900.00 9900.00', 'collected 900, remaining 9,900');
    eq(balance, ctx.balance0 + 50000 - 12000 + 900, 'account: +50,000 − 12,000 + 900 (psql)');
    eq(after.availableBalance, base.availableBalance + 900, 'availableBalance +900');
    if (FRESH) eq(`${after.availableBalance} ${after.largestAccountAvailable}`, '38900 38900', 'fresh: 38,900');
    assertBalanced('ld1 9');
    assertLoanConsistent('ld1 9');
  });

  return s.results;
}
