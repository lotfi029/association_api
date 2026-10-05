// FINANCE rev. 2 L2 + L3 (docs/FINANCE-R2-PLAN.md §3.1, §7): loan setup and the loan lifecycle. Every proof tries what the
// rule forbids and reads the database back. Users: kproof.financemanager (setup, approvals - holds AllFunds),
// kproof.accountant (Loans View/Manage/Collect), kproof.loansofficer (Loans View/Manage/Collect, no AllFunds: given
// FundAccess to the loan fund here), the fixture's Cook and HR users (no Finance permission).
import { spawnSync } from 'node:child_process';
import { cpSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { api, eq, log, ok, REPO, sql, sql1, suite, today } from './lib.mjs';
import { approve, assertLoanConsistent, createAccount, expectError, financeFixture, FUND, setFundAccess, setSetting } from './finlib.mjs';
import { borrower, LOAN, loanAccount, loanRow, product, registerLoan, setup } from './loanlib.mjs';

export default async function fin10(f) {
  const s = suite('fin10');
  const { admin } = f.tokens;
  const fin = await financeFixture(f, { loans: true });
  const fm = fin.tokens.financemanager;
  const ctx = { fin, fm };

  // ---------------- L2: setup ----------------
  await s.proof(1, 'Product 12,000 / 10 % / 12 → net 10,800, installment 900, last 900 (computed and stored at save)', async () => {
    const id = await product(f, fm, { name: 'نوع 12000', amount: 12000, rate: 0.1, months: 12 });
    const p = await api('GET', `/api/finance/loans/products/${id}`, fm);
    log(`fin10 1: ${JSON.stringify({ amount: p.amount, rate: p.discountRate, discount: p.discountAmount, netDue: p.netDue, installment: p.installment, last: p.lastInstallment })}`);
    eq(p.netDue, 10800, 'net due');
    eq(p.installment, 900, 'installment');
    eq(p.lastInstallment, 900, 'last installment');
    eq(p.discountAmount, 1200, 'discount (grant)');
    ctx.product12 = id;
  });

  await s.proof(2, 'Product 10,000 / 0 % / 12 → installment 833.33, last 833.37 (I-3: the last absorbs the rounding)', async () => {
    const id = await product(f, fm, { name: 'نوع 10000', amount: 10000, rate: 0, months: 12 });
    const p = await api('GET', `/api/finance/loans/products/${id}`, fm);
    log(`fin10 2: installment ${p.installment}, last ${p.lastInstallment}, net ${p.netDue}`);
    eq(p.installment, 833.33, 'installment');
    eq(p.lastInstallment, 833.37, 'last installment');
    eq(sql1(`select "NetDue" || ' ' || "Installment" || ' ' || "LastInstallment" from fin."LoanProducts" where "Id"='${id}'`), '10000.00 833.33 833.37', 'stored');
    ctx.product10 = id;
  });

  await s.proof(3, 'A duplicate product name → 409 Loan.NameTaken', async () => {
    await expectError('POST', '/api/finance/loans/products', fm, { nameAr: `KPROOF-نوع 12000 ${f.tag}`, amount: 5000, discountRate: 0, months: 5, notes: null }, 409, 'Loan.NameTaken');
  });

  await s.proof(4, 'Months 0 and 121 → 400 (field Months)', async () => {
    for (const months of [0, 121]) {
      const body = await expectError('POST', '/api/finance/loans/products', fm, { nameAr: `KPROOF-شهور ${months} ${f.tag}`, amount: 5000, discountRate: 0, months, notes: null }, 400);
      ok(body.errors && Object.keys(body.errors).some((k) => k.toLowerCase() === 'months'), `months ${months}: a Months field error (${JSON.stringify(body.errors)})`);
    }
  });

  await s.proof(5, 'A borrower in a village of another center → 400 Loan.VillageNotInCenter', async () => {
    ctx.setup = await setup(f, fm, 'A');
    const other = await setup(f, fm, 'B');
    ctx.setupB = other;
    await expectError('POST', '/api/finance/borrowers', fm, {
      fullName: `KPROOF-مستفيد خطأ ${f.tag}`, nationalId: '29912319999991', phone: null, centerId: ctx.setup.center, villageId: other.village, beneficiaryId: null, notes: null,
    }, 400, 'Loan.VillageNotInCenter');
  });

  await s.proof(6, 'National ID of 13 digits → 400; a duplicate → 409 Loan.NationalIdTaken naming the existing borrower', async () => {
    const body = await expectError('POST', '/api/finance/borrowers', fm, {
      fullName: `KPROOF-مستفيد 13 ${f.tag}`, nationalId: '2991231999999', phone: null, centerId: ctx.setup.center, villageId: ctx.setup.village, beneficiaryId: null, notes: null,
    }, 400);
    ok(body.errors && Object.keys(body.errors).some((k) => k.toLowerCase() === 'nationalid'), 'a NationalId field error');
    const first = await borrower(f, fm, ctx.setup);
    const dup = await expectError('POST', '/api/finance/borrowers', fm, {
      fullName: `KPROOF-مستفيد مكرر ${f.tag}`, nationalId: first.nid, phone: null, centerId: ctx.setup.center, villageId: ctx.setup.village, beneficiaryId: null, notes: null,
    }, 409, 'Loan.NationalIdTaken');
    eq(dup.borrowerId, first.id, 'the problem names the existing borrower');
    ctx.borrower1 = first;
  });

  await s.proof(7, 'No loan permission (Cook, HR) → 403 on /borrowers and /loans/products', async () => {
    for (const [who, token] of [['cook', f.tokens.cook], ['hr', f.tokens.hr]]) {
      await expectError('GET', '/api/finance/borrowers', token, undefined, 403);
      await expectError('GET', '/api/finance/loans/products', token, undefined, 403);
      log(`  ${who}: 403 on both`);
    }
  });

  await s.proof(8, 'Loans officer: account lookup shows only loan-fund accounts it has FundAccess to; /api/finance/accounts → 403', async () => {
    const officer = fin.users.loansofficer;
    ctx.account = await loanAccount(f, fm, { label: 'خزينة L10', fund: 200000 });
    await setFundAccess(admin, FUND.loan(), officer.id, false);
    const none = await api('GET', '/api/finance/loans/lookups/accounts', fin.tokens.loansofficer);
    eq(none.length, 0, 'no FundAccess → no accounts');
    await setFundAccess(admin, FUND.loan(), officer.id, true);
    const list = await api('GET', '/api/finance/loans/lookups/accounts', fin.tokens.loansofficer);
    ok(list.some((a) => a.id === ctx.account), 'the loan-fund account is offered');
    const funds = new Set(list.map((a) => sql1(`select "FundId" from fin."FinancialAccounts" where "Id"='${a.id}'`)));
    eq([...funds].join(','), FUND.loan(), 'every offered account is a loan-fund account');
    await expectError('GET', '/api/finance/accounts', fin.tokens.loansofficer, undefined, 403);
    log(`fin10 8: ${list.length} loan-fund account(s) offered`);
  });

  // ---------------- L3: the lifecycle ----------------
  await s.proof(0, 'Lock order (plan §6): check-readiness-lock.mjs passes; a copy with the loan lock moved before the sponsorship lock fails', async () => {
    const ok0 = spawnSync(process.execPath, [join(REPO, 'scripts', 'kproof', 'check-readiness-lock.mjs')], { encoding: 'utf8' });
    log(`fin10 0: ${ok0.stdout.trim().split('\n').pop()}`);
    eq(ok0.status, 0, 'lock-order check exit');
    const tmp = mkdtempSync(join(tmpdir(), 'kproof-lock-'));
    try {
      const src = join(REPO, 'src', 'Modules', 'Finance', 'Finance.Application', 'Features', 'Transactions', 'TransactionApproval.cs');
      const swapped = readFileSync(src, 'utf8').replace('SponsorshipLedger.LockAsync(', '__S__').replace('LoanLedger.LockAsync(', 'SponsorshipLedger.LockAsync(').replace('__S__', 'LoanLedger.LockAsync(');
      writeFileSync(join(tmp, 'TransactionApproval.cs'), swapped);
      const bad = spawnSync(process.execPath, [join(REPO, 'scripts', 'kproof', 'check-readiness-lock.mjs'), `--finance-root=${tmp}`], { encoding: 'utf8' });
      log(`  positive control: exit ${bad.status} «${bad.stderr.trim().split('\n')[0]}»`);
      eq(bad.status, 1, 'the swapped copy fails');
    } finally {
      rmSync(tmp, { recursive: true, force: true });
    }
  });

  const acc = fin.tokens.accountant;
  await s.proof(12, 'Payout approved (10,000 product): 12 installments, the last 833.37; ledger −10,000; balance and loan checks 0 rows', async () => {
    const loan = await registerLoan(acc, { borrowerId: ctx.borrower1.id, productId: ctx.product10, projectId: ctx.setup.project, registrationDate: today() });
    eq(loanRow(loan).status, LOAN.Draft, 'registered Draft');
    eq(sql1(`select "IsLocked" from fin."LoanProducts" where "Id"='${ctx.product10}'`), 't', 'the product is locked by its first loan');
    const before = Number(sql1(`select "Balance" from fin."FinancialAccounts" where "Id"='${ctx.account}'`));
    const r = await api('POST', `/api/finance/loans/${loan}/payout`, acc, { accountId: ctx.account, date: null, method: null, reference: null }, [201]);
    eq(loanRow(loan).status, LOAN.PayoutPending, 'PayoutPending');
    await approve(fm, r.transactionId);
    eq(loanRow(loan).status, LOAN.Active, 'Active');
    const rows = sql(`select "SeqNo" || ' ' || "DueDate" || ' ' || "Amount" from fin."LoanInstallments" where "LoanId"='${loan}' order by "SeqNo"`).split('\n');
    log(`fin10 12: ${rows.length} installments; first «${rows[0]}», last «${rows.at(-1)}»`);
    eq(rows.length, 12, 'installments');
    ok(rows.at(-1).endsWith(' 833.37'), 'the last is 833.37');
    eq(sql1(`select "Amount" from fin."MoneyLedger" where "TransactionId"='${r.transactionId}'`), '-10000.00', 'ledger row');
    eq(Number(sql1(`select "Balance" from fin."FinancialAccounts" where "Id"='${ctx.account}'`)), before - 10000, 'balance moved by −10,000');
    assertLoanConsistent('fin10 12');
    ctx.loanA = loan;
  });

  await s.proof(9, 'A second loan while the first is Active → AwaitingApproval (concurrent); its payout → 409 Loan.NeedsManagerApproval', async () => {
    const loan = await registerLoan(fm, { borrowerId: ctx.borrower1.id, productId: ctx.product12, projectId: ctx.setup.project });
    eq(loanRow(loan).status, LOAN.AwaitingApproval, 'AwaitingApproval');
    eq(sql1(`select "IsConcurrent" from fin."Loans" where "Id"='${loan}'`), 't', 'IsConcurrent');
    await expectError('POST', `/api/finance/loans/${loan}/payout`, acc, { accountId: ctx.account, date: null, method: null, reference: null }, 409, 'Loan.NeedsManagerApproval');
    ctx.loanB = loan;
  });

  await s.proof(10, 'With RequireDifferentApprover on, the creator approves → 409 Loan.SelfApproval; another manager → Draft (setting restored)', async () => {
    const was = sql1(`select "Value" from fin."Settings" where "Key"='Finance.RequireDifferentApprover'`);
    await setSetting(admin, 'Finance.RequireDifferentApprover', 'true');
    try {
      await expectError('POST', `/api/finance/loans/${ctx.loanB}/approve`, fm, undefined, 409, 'Loan.SelfApproval');
      await api('POST', `/api/finance/loans/${ctx.loanB}/approve`, admin, undefined, [204]);
      eq(loanRow(ctx.loanB).status, LOAN.Draft, 'Draft after another manager approved');
    } finally {
      await setSetting(admin, 'Finance.RequireDifferentApprover', was);
    }
  });

  await s.proof(11, 'Payout from a General-fund account → 409 Loan.AccountNotInLoanFund', async () => {
    const general = await createAccount(fm, { nameAr: `KPROOF-خزينة عامة L10 ${f.tag}`, fundId: FUND.general(), opening: 0 });
    await expectError('POST', `/api/finance/loans/${ctx.loanB}/payout`, acc, { accountId: general, date: null, method: null, reference: null }, 409, 'Loan.AccountNotInLoanFund');
    eq(loanRow(ctx.loanB).status, LOAN.Draft, 'still Draft');
  });

  await s.proof(13, 'Payout rejected → the loan is Draft again (no payout link) and can be paid out again', async () => {
    const r = await api('POST', `/api/finance/loans/${ctx.loanB}/payout`, acc, { accountId: ctx.account, date: null, method: null, reference: null }, [201]);
    eq(loanRow(ctx.loanB).status, LOAN.PayoutPending, 'PayoutPending');
    await api('POST', `/api/finance/transactions/${r.transactionId}/reject`, fm, { reason: 'KPROOF reject' }, [204]);
    const row = loanRow(ctx.loanB);
    log(`fin10 13: after reject status ${row.status}, payout «${row.payout ?? ''}»`);
    eq(row.status, LOAN.Draft, 'Draft');
    eq(row.payout, null, 'payout link cleared');
    const again = await api('POST', `/api/finance/loans/${ctx.loanB}/payout`, acc, { accountId: ctx.account, date: null, method: null, reference: null }, [201]);
    eq(loanRow(ctx.loanB).payout, again.transactionId, 'paid out again');
    ctx.payoutB = again.transactionId;
  });

  await s.proof(14, 'Cancel a PayoutPending loan → the loan Cancelled AND its payout document Cancelled (one transaction)', async () => {
    await api('POST', `/api/finance/loans/${ctx.loanB}/cancel`, acc, { reason: 'KPROOF cancel' }, [204]);
    const loanStatus = loanRow(ctx.loanB).status;
    const docStatus = sql1(`select "Status" from fin."FinancialTransactions" where "Id"='${ctx.payoutB}'`);
    log(`fin10 14: loan status ${loanStatus}, payout document status ${docStatus}`);
    eq(loanStatus, LOAN.Cancelled, 'loan Cancelled');
    eq(docStatus, '5', 'document Cancelled');
    assertLoanConsistent('fin10 14');
  });

  await s.proof(15, 'A product used by a loan → update 409 Loan.ProductLocked', async () => {
    await expectError('PUT', `/api/finance/loans/products/${ctx.product10}`, fm, { nameAr: `KPROOF-نوع 10000 ${f.tag}`, amount: 11000, discountRate: 0, months: 12, notes: null }, 409, 'Loan.ProductLocked');
  });

  return s.results;
}
