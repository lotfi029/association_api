// FINANCE rev. 2 L5 (docs/FINANCE-R2-PLAN.md §3.3, §3.4; review R8): simple entries, open amounts and their settlements,
// and a loan's write-off. The money proofs run in a tagged Other fund made here (the dev General fund holds an approved
// reconciliation as of today, which the date-rule proof uses on purpose). Users: kproof.financemanager (Entries.Free,
// approvals), kproof.accountant (Entries.Create, no Free), the admin as a second approver. Every proof ends with
// fin_balance_check.sql AND fin_loan_check.sql, and no entry action ever writes MoneyLedger (proof 11).
import { api, eq, log, ok, sql1, suite, today } from './lib.mjs';
import { approve, assertLoanConsistent, categoryId, createAccount, expectError, financeFixture, FUND, reverse, setSetting, submit } from './finlib.mjs';
import { borrower, collect, loanAccount, LOAN, loanRow, product, registerLoan, setup } from './loanlib.mjs';

const ledgerCount = () => Number(sql1(`select count(*) from fin."MoneyLedger"`));

export default async function fin12(f) {
  const s = suite('fin12');
  const { admin } = f.tokens;
  const fin = await financeFixture(f, { loans: true });
  const fm = fin.tokens.financemanager;
  const acc = fin.tokens.accountant;
  const day = today();
  const ctx = {};

  const entry = (o) => ({
    template: o.template, date: o.date ?? day, amount: o.amount, fundId: o.fundId ?? ctx.fund, fromPlace: o.fromPlace ?? null, toPlace: o.toPlace ?? null,
    fromCategoryId: o.fromCategoryId ?? null, toCategoryId: o.toCategoryId ?? null, partySupplierId: o.partySupplierId ?? null, partyText: o.partyText ?? null,
    relatedTransactionId: o.relatedTransactionId ?? null, sourceEntryId: o.sourceEntryId ?? null, description: o.description ?? 'KPROOF', reason: o.reason ?? null,
    reference: o.reference ?? null,
  });
  const createEntry = async (token, o, expected = [201]) => (await api('POST', '/api/finance/entries', token, entry(o), expected))?.id;
  const openOf = (id) => Number(sql1(`select coalesce("OpenAmount", -1) from fin."SimpleEntries" where "Id"='${id}'`));
  const settle = async (entryId, amount, expected = [201]) => {
    const r = await api('POST', '/api/finance/expenses', acc, {
      date: day, amount, accountId: ctx.cash, categoryId: '00000000-0000-0000-0000-000000000000', paymentMethod: null, payeeSupplierId: null,
      payeeBeneficiaryId: null, payeeText: null, reference: null, notes: 'KPROOF settle', kitchenId: null, seasonId: null, productionOrderId: null, settlesEntryId: entryId,
    }, expected);
    return r?.id;
  };

  await s.proof(0, 'Setup: a tagged Other fund with a cash account (50,000), an expense category, a loan-fund account', async () => {
    ctx.fund = (await api('POST', '/api/finance/funds', fm, { code: `F12${f.tag}`.slice(0, 20), nameAr: `KPROOF-صندوق التسويات ${f.tag}`, nameEn: null, notes: null })).id;
    ctx.cash = await createAccount(fm, { nameAr: `KPROOF-خزينة التسويات ${f.tag}`, fundId: ctx.fund, opening: 50000 });
    ctx.newCategory = (await api('POST', '/api/finance/categories', fm, { code: `F12E${f.tag}`.slice(0, 30), nameAr: `KPROOF-كهرباء ومياه ${f.tag}`, nameEn: null, direction: 'Expense', appliesTo: 'AnyFund', parentId: null })).id;
    ctx.ledgerBefore = ledgerCount();
    log(`fin12 0: fund ${ctx.fund}, MoneyLedger rows before the entry proofs ${ctx.ledgerBefore}`);
  });

  await s.proof(1, 'E1 3,250 approved → open 3,250; settle 2,000 → 1,250; settle 1,500 → 409 Entry.OverSettled; reverse the 2,000 settlement → 3,250', async () => {
    const e1 = await createEntry(acc, { template: 'Bill', amount: 3250, toCategoryId: ctx.newCategory, partyText: `KPROOF-شركة الكهرباء ${f.tag}`, description: 'فاتورة كهرباء سبتمبر' });
    const preview = await api('POST', '/api/finance/entries/preview', acc, entry({ template: 'Bill', amount: 3250, toCategoryId: ctx.newCategory, partyText: 'شركة الكهرباء' }));
    log(`fin12 1: sentence «${preview.sentence}»`);
    ok(preview.sentence.includes('ستزيد مصروفات') && preview.sentence.includes('ستزيد المستحقات علينا لشركة الكهرباء') && preview.sentence.includes('لن تتغير أي خزينة أو بنك'), 'the SR-6.5 sentence');
    await api('POST', `/api/finance/entries/${e1}/submit`, acc, undefined, [204]);
    await api('POST', `/api/finance/entries/${e1}/approve`, fm, undefined, [204]);
    eq(openOf(e1), 3250, 'open after approval');
    const s1 = await settle(e1, 2000);
    eq(sql1(`select c."Code" from fin."FinancialTransactions" t join fin."TransactionCategories" c on c."Id"=t."CategoryId" where t."Id"='${s1}'`), 'SETTLE-PAY', 'forced category');
    await submit(acc, s1);
    await approve(fm, s1);
    eq(openOf(e1), 1250, 'open after settling 2,000');
    await expectError('POST', '/api/finance/expenses', acc, {
      date: day, amount: 1500, accountId: ctx.cash, categoryId: '00000000-0000-0000-0000-000000000000', paymentMethod: null, payeeSupplierId: null,
      payeeBeneficiaryId: null, payeeText: null, reference: null, notes: null, kitchenId: null, seasonId: null, productionOrderId: null, settlesEntryId: e1,
    }, 409, 'Entry.OverSettled');
    ctx.e1 = e1;
    ctx.s1 = s1;
  });

  await s.proof(2, 'Reverse E1 while a settlement is live → 409 Entry.HasSettlements; after reversing the settlement → open 3,250 and the reversal is allowed', async () => {
    await expectError('POST', `/api/finance/entries/${ctx.e1}/reverse`, acc, { reason: 'KPROOF' }, 409, 'Entry.HasSettlements');
    const rev = await reverse(fm, ctx.s1);
    await approve(admin, rev);
    eq(openOf(ctx.e1), 3250, 'open restored by the settlement reversal');
    const mirror = (await api('POST', `/api/finance/entries/${ctx.e1}/reverse`, acc, { reason: 'KPROOF' }, [201])).id;
    await api('POST', `/api/finance/entries/${mirror}/approve`, fm, undefined, [204]);
    eq(sql1(`select "Status" from fin."SimpleEntries" where "Id"='${ctx.e1}'`), '6', 'the original is Reversed');
  });

  await s.proof(3, 'E3: more than the original → 409 Entry.RetypeExceedsOriginal; on a loan collection (Kind 2) → 409 Finance.SystemCategory; on a sponsorship income → 409 Finance.CategoryReserved (R8)', async () => {
    const exp = (await api('POST', '/api/finance/expenses', acc, {
      date: day, amount: 1000, accountId: ctx.cash, categoryId: categoryId('GENERAL-EXP'), paymentMethod: null, payeeSupplierId: null, payeeBeneficiaryId: null,
      payeeText: 'KPROOF', reference: null, notes: null, kitchenId: null, seasonId: null, productionOrderId: null,
    }, [201])).id;
    await submit(acc, exp);
    await approve(fm, exp);
    await expectError('POST', '/api/finance/entries', acc, entry({ template: 'Retype', amount: 1500, relatedTransactionId: exp, toCategoryId: ctx.newCategory }), 409, 'Entry.RetypeExceedsOriginal');
    const ok3 = await createEntry(acc, { template: 'Retype', amount: 600, relatedTransactionId: exp, toCategoryId: ctx.newCategory });
    ok(ok3, 'a retype within the original is accepted');
    // a loan collection
    const st = await setup(f, fm, 'F12');
    const p = await product(f, fm, { name: 'F12 10000', amount: 10000, rate: 0, months: 12 });
    ctx.loanAccount = await loanAccount(f, fm, { label: 'خزينة F12', fund: 50000 });
    const b = await borrower(f, acc, st);
    const loan = await registerLoan(acc, { borrowerId: b.id, productId: p, projectId: st.project });
    const po = await api('POST', `/api/finance/loans/${loan}/payout`, acc, { accountId: ctx.loanAccount, date: null, method: null, reference: null }, [201]);
    await approve(fm, po.transactionId);
    const col = await collect(acc, fm, loan, ctx.loanAccount, 833.33);
    await expectError('POST', '/api/finance/entries', acc, entry({ template: 'Retype', amount: 100, relatedTransactionId: col, toCategoryId: categoryId('DONATIONS') }), 409, 'Finance.SystemCategory');
    ctx.loan = { id: loan, setup: st, product: p, borrower: b };
    // a sponsorship payment (category «كفالات», reserved)
    const donor = (await api('POST', '/api/suppliers', admin, { nameAr: `KPROOF-كافل F12 ${f.tag}`, nameEn: null, supplierType: 'DonorIndividual', phone: null, email: null, address: null, contactPerson: null, taxNumber: null, notes: 'KPROOF' })).id;
    const sp = (await api('POST', '/api/finance/sponsorships', acc, {
      sponsorSupplierId: donor, beneficiaryId: f.ids.beneficiary, fundId: ctx.fund, categoryId: null, amount: 500, preset: 'Monthly', intervalUnit: null,
      intervalCount: null, startDate: day, endDate: day, purpose: `KPROOF F12 ${f.tag}`, notes: null }, [201])).id;
    await api('POST', `/api/finance/sponsorships/${sp}/activate`, acc, undefined, [204]);
    const pay = (await api('POST', `/api/finance/sponsorships/${sp}/payments`, acc, { amount: 500, date: day, accountId: ctx.cash, paymentMethod: null, reference: null, notes: null }, [201])).id;
    await approve(fm, pay);
    await expectError('POST', '/api/finance/entries', acc, entry({ template: 'Retype', amount: 100, relatedTransactionId: pay, toCategoryId: categoryId('DONATIONS') }), 409, 'Finance.CategoryReserved');
  });

  await s.proof(13, 'R8: POST /expenses with LOAN-PAYOUT and no LoanId → 409 Finance.SystemCategory; POST /incomes with SETTLE-COLLECT and no SettlesEntryId → 409', async () => {
    await expectError('POST', '/api/finance/expenses', acc, {
      date: day, amount: 100, accountId: ctx.loanAccount, categoryId: categoryId('LOAN-PAYOUT'), paymentMethod: null, payeeSupplierId: null, payeeBeneficiaryId: null,
      payeeText: 'KPROOF', reference: null, notes: null, kitchenId: null, seasonId: null, productionOrderId: null,
    }, 409, 'Finance.SystemCategory');
    await expectError('POST', '/api/finance/incomes', acc, {
      date: day, amount: 100, accountId: ctx.cash, categoryId: categoryId('SETTLE-COLLECT'), paymentMethod: null, sourceSupplierId: null, sourceText: 'KPROOF',
      reference: null, notes: null, kitchenId: null, seasonId: null,
    }, 409, 'Finance.SystemCategory');
  });

  await s.proof(4, 'E4 while Finance.Entries.OpeningBalancesUntil is (none) → 409 Entry.OpeningClosed', async () => {
    const was = sql1(`select "Value" from fin."Settings" where "Key"='Finance.Entries.OpeningBalancesUntil'`);
    if (was !== '(none)') await setSetting(admin, 'Finance.Entries.OpeningBalancesUntil', '(none)');
    try {
      // R2-FIX-1 (I-3): Assets / Loans are refused as E4 places (fin15 9), so the closed-period proof uses OwedToUs.
      await expectError('POST', '/api/finance/entries', fm, entry({ template: 'Opening', amount: 500, fromPlace: 'Opening', toPlace: 'OwedToUs', partyText: 'KPROOF' }), 409, 'Entry.OpeningClosed');
    } finally {
      if (was !== '(none)') await setSetting(admin, 'Finance.Entries.OpeningBalancesUntil', was);
    }
  });

  await s.proof(5, 'E6 by the accountant (no Entries.Free) → 403 Entry.NotPermitted', async () => {
    await expectError('POST', '/api/finance/entries', acc, entry({ template: 'Free', amount: 100, fromPlace: 'Assets', toPlace: 'Opening', reason: 'KPROOF' }), 403, 'Entry.NotPermitted');
  });

  await s.proof(6, 'Self-approve with RequireDifferentApprover on → 409 Entry.SelfApproval; a loan write-off self-approved with the setting OFF → still 409 (A3)', async () => {
    const was = sql1(`select "Value" from fin."Settings" where "Key"='Finance.RequireDifferentApprover'`);
    await setSetting(admin, 'Finance.RequireDifferentApprover', 'true');
    try {
      const e = await createEntry(fm, { template: 'Bill', amount: 100, toCategoryId: ctx.newCategory, partyText: 'KPROOF' });
      await api('POST', `/api/finance/entries/${e}/submit`, fm, undefined, [204]);
      await expectError('POST', `/api/finance/entries/${e}/approve`, fm, undefined, 409, 'Entry.SelfApproval');
      await api('POST', `/api/finance/entries/${e}/cancel`, fm, undefined, [204]);
    } finally {
      await setSetting(admin, 'Finance.RequireDifferentApprover', 'false');
    }

    const wo = await requestWriteOff(fm, ctx.loan.id);
    await expectError('POST', `/api/finance/entries/${wo}/approve`, fm, undefined, 409, 'Entry.SelfApproval');
    await api('POST', `/api/finance/entries/${wo}/cancel`, fm, undefined, [204]);
    if (was !== 'false') await setSetting(admin, 'Finance.RequireDifferentApprover', was);
  });

  async function requestWriteOff(token, loanId, expected = [201]) {
    const form = new FormData();
    form.append('reason', 'KPROOF وفاة المستفيد');
    const res = await fetch(`${process.env.AMS_API_URL ?? 'http://localhost:5280'}/api/finance/loans/${loanId}/write-off`, {
      method: 'POST', headers: { authorization: `Bearer ${token}`, accept: 'application/json' }, body: form });
    const text = await res.text();
    let data;
    try { data = JSON.parse(text); } catch { data = text; }
    log(`  POST /api/finance/loans/${loanId}/write-off -> ${res.status} ${data?.title ?? ''}`);
    if (!expected.includes(res.status)) {
      if (expected.length) throw new Error(`write-off request -> ${res.status} ${data?.title ?? ''} ${data?.detail ?? ''}`);
      return { status: res.status, data };
    }
    return data.id;
  }

  await s.proof(7, 'Write-off with a pending collection → 409 Loan.HasPendingCollections', async () => {
    const pending = (await api('POST', `/api/finance/loans/${ctx.loan.id}/collections`, acc, { date: day, amount: 833.33, accountId: ctx.loanAccount, method: null, notes: null }, [201])).transactionId;
    try {
      // The finance manager holds Loans.WriteOff; the accountant does not (403, its own check below).
      const denied = await requestWriteOff(acc, ctx.loan.id, []);
      eq(denied.status, 403, 'the accountant (no Loans.WriteOff) is refused at the route');
      const r = await requestWriteOff(fm, ctx.loan.id, []);
      log(`fin12 7: write-off with a pending collection → ${r.status} ${r.data?.title} «${r.data?.detail}»`);
      eq(r.status, 409, 'status');
      eq(r.data.title, 'Loan.HasPendingCollections', 'code');
    } finally {
      await api('POST', `/api/finance/transactions/${pending}/cancel`, fm, { reason: 'KPROOF' }, [204]);
    }
  });

  await s.proof(9, 'A collection approved between the request and the approval → 409 Loan.WriteOffStale', async () => {
    const wo = await requestWriteOff(fm, ctx.loan.id);
    await collect(acc, fm, ctx.loan.id, ctx.loanAccount, 100);
    await expectError('POST', `/api/finance/entries/${wo}/approve`, admin, undefined, 409, 'Loan.WriteOffStale');
    await api('POST', `/api/finance/entries/${wo}/cancel`, fm, undefined, [204]);
  });

  await s.proof(8, 'Write-off approved → the loan WrittenOff, T 0, and what borrowers owe drops by exactly T', async () => {
    const before = (await api('GET', '/api/finance/loans/fund-summary', fm)).outstandingWithBorrowers;
    const t = Number(sql1(`select "NetDue" - "CollectedAmount" - "WrittenOffAmount" from fin."Loans" where "Id"='${ctx.loan.id}'`));
    const wo = await requestWriteOff(fm, ctx.loan.id);
    eq(Number(sql1(`select "Amount" from fin."SimpleEntries" where "Id"='${wo}'`)), t, 'the entry is for T');
    await api('POST', `/api/finance/entries/${wo}/approve`, admin, undefined, [204]);
    const row = loanRow(ctx.loan.id);
    const after = (await api('GET', '/api/finance/loans/fund-summary', fm)).outstandingWithBorrowers;
    const d = await api('GET', `/api/finance/loans/${ctx.loan.id}`, fm);
    log(`fin12 8: T ${t}; loan status ${row.status}, figures.remaining ${d.loan.figures.remaining}, display ${d.loan.figures.displayStatus}; outstanding ${before} → ${after}`);
    eq(row.status, LOAN.WrittenOff, 'WrittenOff');
    eq(d.loan.figures.remaining, 0, 'T = 0');
    eq(d.loan.figures.displayStatus, 'WrittenOff', 'معفى');
    eq(Math.round((before - after) * 100) / 100, t, 'outstanding drops by T');
    assertLoanConsistent('fin12 8');
    ctx.writeOff = wo;
    ctx.writeOffT = t;
  });

  await s.proof(12, 'Reversing the write-off → the loan Active again, T restored, what borrowers owe back up by T', async () => {
    const before = (await api('GET', '/api/finance/loans/fund-summary', fm)).outstandingWithBorrowers;
    const mirror = (await api('POST', `/api/finance/entries/${ctx.writeOff}/reverse`, fm, { reason: 'KPROOF' }, [201])).id;
    await api('POST', `/api/finance/entries/${mirror}/approve`, admin, undefined, [204]);
    const row = loanRow(ctx.loan.id);
    const after = (await api('GET', '/api/finance/loans/fund-summary', fm)).outstandingWithBorrowers;
    const written = Number(sql1(`select "WrittenOffAmount" from fin."Loans" where "Id"='${ctx.loan.id}'`));
    log(`fin12 12: loan status ${row.status}, WrittenOffAmount ${written}; outstanding ${before} → ${after}`);
    eq(row.status, LOAN.Active, 'Active again');
    eq(written, 0, 'WrittenOffAmount back to 0');
    eq(Math.round((after - before) * 100) / 100, ctx.writeOffT, 'outstanding back up by T');
    assertLoanConsistent('fin12 12');
  });

  await s.proof(10, 'An entry dated on/before the fund\'s latest approved reconciliation → 409 Finance.PeriodReconciled', async () => {
    const locked = sql1(`select max(r."AsOfDate") from fin."Reconciliations" r join fin."Funds" f on f."Id"=r."FundId" where f."Kind"=1 and r."Status"=3`);
    log(`fin12 10: the General fund's latest approved reconciliation is as of ${locked || '(none)'}`);
    ok(locked, 'the General fund has an approved reconciliation on the dev database');
    const e = await createEntry(acc, { template: 'Bill', amount: 50, toCategoryId: ctx.newCategory, partyText: 'KPROOF', fundId: FUND.general(), date: locked <= day ? locked : day });
    await expectError('POST', `/api/finance/entries/${e}/submit`, acc, undefined, 409, 'Finance.PeriodReconciled');
    await api('POST', `/api/finance/entries/${e}/cancel`, acc, undefined, [204]);
  });

  await s.proof(11, 'No MoneyLedger row is ever written by an entry (psql count across every entry action of this runner)', async () => {
    // Money documents of this runner that DID post: the opening (account), 2 settlements (+reversal), the retype source
    // expense, the loan account's donation, payout and 2 collections, the sponsorship payment. Entries add none.
    const expected = Number(sql1(`select count(*) from fin."MoneyLedger" l join fin."FinancialAccounts" a on a."Id"=l."AccountId" where a."Id" in ('${ctx.cash}','${ctx.loanAccount}')`));
    const total = ledgerCount();
    log(`fin12 11: MoneyLedger rows ${ctx.ledgerBefore} → ${total}; on this runner's two accounts ${expected}; entries on this runner's fund ${sql1(`select count(*) from fin."SimpleEntries" where "FundId" in ('${ctx.fund}','${FUND.loan()}')`)}`);
    eq(sql1(`select count(*) from fin."MoneyLedger" l where l."TransactionId" in (select "Id" from fin."SimpleEntries")`), '0', 'no ledger row points at an entry id');
    ok(total - ctx.ledgerBefore <= expected, 'every new ledger row belongs to a money document of this runner');
    assertLoanConsistent('fin12 11');
  });

  return s.results;
}
