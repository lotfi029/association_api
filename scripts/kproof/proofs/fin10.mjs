// FINANCE rev. 2 L2 + L3 (docs/FINANCE-R2-PLAN.md §3.1, §7): loan setup and the loan lifecycle. Every proof tries what the
// rule forbids and reads the database back. Users: kproof.financemanager (setup, approvals - holds AllFunds),
// kproof.accountant (Loans View/Manage/Collect), kproof.loansofficer (Loans View/Manage/Collect, no AllFunds: given
// FundAccess to the loan fund here), the fixture's Cook and HR users (no Finance permission).
import { api, eq, log, ok, sql1, suite } from './lib.mjs';
import { expectError, financeFixture, FUND, setFundAccess } from './finlib.mjs';
import { borrower, loanAccount, product, setup } from './loanlib.mjs';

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

  return s.results;
}
