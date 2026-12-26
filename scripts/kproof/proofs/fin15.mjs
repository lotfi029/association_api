// FINANCE R2-FIX-1 (docs/FINANCE-R2-FIX1-PROMPT.md, docs/FINANCE-R2-IMPLEMENTATION-REVIEW.md I-1…I-6, the owner's corrections
// B1-B6 / S1-S5): opening loans, the re-pack after un-allocation, the entry places, the pending-collection guard of a payout
// reversal, the coverage wording, and the reads the web needs (A-1…A-5). Every proof attempts the forbidden thing and logs
// the status, the code and the psql read-back. Users: kproof.financemanager (setup, approvals, Loans.Setup, Entries.Free,
// AllFunds), kproof.accountant (collections, no approve permission), kproof.loansofficer (403s), the admin (a second approver).
// Every money proof ends with fin_balance_check.sql AND fin_loan_check.sql (0 rows).
// R2-FIX-2 (F-1, F-2, F-3, F-4, F-5): proof 8 now answers Loan.ReverseWriteOffFirst; proofs 18-22 are the R2-FIX-2 ones.
import { api, dayOffset, eq, log, ok, request, sql, sql1, suite, today, REPO } from './lib.mjs';
import { apiLogCount, approve, assertLoanConsistent, balanceOf, categoryId, createAccount, expectError, expense, financeFixture, FUND, reverse, setSetting, submit } from './finlib.mjs';
import { compute, LOANS, row, TABLE_3_2, TABLE_COLUMNS } from './loanmath.mjs';
import { borrower, collect, loanAccount, LOAN, loanRow, payout, product, registerLoan, setup } from './loanlib.mjs';
import { join } from 'node:path';
import { execFileSync } from 'node:child_process';
import { readFileSync } from 'node:fs';

const L = '/api/finance/loans';
const ledgerCount = () => Number(sql1('select count(*) from fin."MoneyLedger"'));
const allocations = (loan, where = 'true') => Number(sql1(`select count(*) from fin."LoanAllocations" where "LoanId"='${loan}' and ${where}`));
const installments = (loan) => Number(sql1(`select count(*) from fin."LoanInstallments" where "LoanId"='${loan}'`));
const layout = (loan) => sql(`select i."SeqNo" || ':' || coalesce(a."TransactionId"::text, 'opening') || ':' || a."Amount"
  from fin."LoanAllocations" a join fin."LoanInstallments" i on i."Id" = a."InstallmentId"
  where a."LoanId"='${loan}' and not a."IsReversed" order by i."SeqNo", a."TransactionId" nulls first`).split('\n').filter(Boolean);
const figuresOf = async (token, loan) => (await api('GET', `${L}/${loan}`, token)).loan.figures;
const cells = (no, d) => [no, d.loan.installmentAmount, d.loan.netDue, d.loan.figures.collected, d.loan.figures.remaining, d.loan.figures.paidCount,
  d.loan.figures.dueToDate, d.loan.figures.late, d.loan.figures.requiredThisMonth, d.loan.figures.amountThisMonth, d.loan.figures.paidThisMonth,
  d.loan.figures.firstUnpaid, d.loan.figures.displayStatus];

export default async function fin15(f) {
  const s = suite('fin15');
  const { admin } = f.tokens;
  const fin = await financeFixture(f, { loans: true });
  const fm = fin.tokens.financemanager;
  const acc = fin.tokens.accountant;
  const day = today();
  const ctx = {};

  const opening = (o) => ({
    borrowerId: o.borrowerId, newBorrower: null, productId: o.productId ?? ctx.t1, projectId: o.projectId ?? ctx.base.project,
    registrationDate: o.registrationDate ?? '2026-03-15', executionDateOverride: o.executionDateOverride ?? '2026-03-15', guarantor: null,
    notes: 'KPROOF opening', collectedToDate: o.collected, asOfDate: o.asOf ?? day,
  });
  const openingLoan = async (o, expected = [201]) => (await api('POST', `${L}/opening`, fm, opening(o), expected))?.id;
  const newBorrower = async (name) => (await borrower(f, acc, { center: ctx.base.center, village: ctx.base.village, name })).id;
  const position = async (asOf) => api('GET', `/api/finance/reports/position?asOf=${asOf}`, fm);
  const summary = async () => api('GET', `${L}/fund-summary`, fm);
  const loanFundRow = (p) => p.funds.find((x) => x.fundId === FUND.loan()) ?? { loans: 0, openingLoans: 0, net: 0 };
  async function requestWriteOff(token, loanId, expected = [201]) {
    const form = new FormData();
    form.append('reason', 'KPROOF إعفاء');
    const res = await fetch(`${process.env.AMS_API_URL ?? 'http://localhost:5280'}/api/finance/loans/${loanId}/write-off`, {
      method: 'POST', headers: { authorization: `Bearer ${token}`, accept: 'application/json' }, body: form });
    const data = JSON.parse((await res.text()) || 'null');
    log(`  POST ${L}/${loanId}/write-off -> ${res.status} ${data?.title ?? ''}`);
    if (!expected.includes(res.status)) throw new Error(`write-off request -> ${res.status} ${data?.title ?? ''} ${data?.detail ?? ''}`);
    return data.id;
  }

  await s.proof(0, 'Setup: center/village/project, the §3.2 T1 product (12,000 · 10 % · 12), a funded loan-fund account', async () => {
    ctx.base = await setup(f, fm, 'F15');
    ctx.t1 = await product(f, fm, { name: 'T1 فتح', amount: 12000, rate: 0.1, months: 12 });
    ctx.account = await loanAccount(f, fm, { label: 'خزينة F15', fund: 200000, date: '2026-01-01' });
    log(`fin15 0: product ${ctx.t1}, account ${ctx.account}`);
  });

  // ---------------- I-1 opening loans ----------------
  await s.proof(1, 'I-1a: §3.2 loan 1 entered as an opening loan (exec 2026-03-15, collected 3,600, as of today) → figures = §3.2 row 1; no MoneyLedger row; B2 reports +7,200; loan check 0', async () => {
    ctx.posBefore = await position(day);
    ctx.posJune = await position('2026-06-30');
    ctx.sumBefore = await summary();
    const ledgerBefore = ledgerCount();
    ctx.b1 = await newBorrower('قائم 1');
    ctx.o1 = await openingLoan({ borrowerId: ctx.b1, collected: 3600 });
    const ledgerAfter = ledgerCount();
    log(`fin15 1: psql MoneyLedger rows ${ledgerBefore} → ${ledgerAfter}`);
    eq(ledgerAfter, ledgerBefore, 'no MoneyLedger row');
    const r = loanRow(ctx.o1);
    eq(r.status, LOAN.Active, 'Active');
    eq(r.payout, null, 'no payout document');
    eq(r.collected, 3600, 'CollectedAmount');
    eq(sql1(`select "IsOpeningBalance" || ' ' || "OpeningAsOfDate" from fin."Loans" where "Id"='${ctx.o1}'`), `true ${day}`, 'psql IsOpeningBalance + OpeningAsOfDate');
    eq(allocations(ctx.o1, '"IsOpening" and "TransactionId" is null and not "IsReversed"'), 4, 'four opening allocations, no document');
    eq(installments(ctx.o1), 12, 'schedule of 12');
    const d = await api('GET', `${L}/${ctx.o1}`, fm);
    const grace = Number(sql1(`select "Value" from fin."Settings" where "Key"='Finance.Loans.LateGraceDays'`));
    const got = cells(1, d);
    const expected = row(LOANS[0], day, grace);
    log(`fin15 1: API ${JSON.stringify(got)}\n  mirror ${JSON.stringify(expected)}\n  §3.2 row 1 (2026-10-04) ${JSON.stringify(TABLE_3_2[0])}`);
    expected.forEach((cell, i) => eq(got[i], cell, `${TABLE_COLUMNS[i]} (API vs mirror)`));
    if (JSON.stringify(expected) === JSON.stringify(TABLE_3_2[0])) TABLE_3_2[0].forEach((cell, i) => eq(got[i], cell, `${TABLE_COLUMNS[i]} (API vs literal §3.2)`));
    // S3: the statement's opening line and total.
    const st = await api('GET', `${L}/${ctx.o1}/statement`, fm);
    log(`fin15 1: statement openingCollected ${st.openingCollected}, openingAsOfDate ${st.openingAsOfDate}, line «${st.openingLine}», payments ${st.payments.length}`);
    eq(st.openingCollected, 3600, 'openingCollected');
    eq(st.openingAsOfDate, day, 'openingAsOfDate');
    ok(st.openingLine === `محصّل قبل البدء — 3600 حتى ${day.split('-').reverse().join('/')}`, 'statement line «محصّل قبل البدء — 3600 حتى dd/MM/yyyy» (BS-A6)');
    eq(st.openingCollected + st.payments.filter((p) => p.documentStatus === 'Approved' && !p.reversed).reduce((a, p) => a + p.amount, 0), 3600, 'statement total = 3,600');
    // B2 / B3: the position report and the fund summary.
    const posAfter = await position(day);
    const sumAfter = await summary();
    const posJuneAfter = await position('2026-06-30');
    const b = loanFundRow(ctx.posBefore);
    const a = loanFundRow(posAfter);
    log(`fin15 1: position (today) loan fund loans ${b.loans} → ${a.loans}, openingLoans ${b.openingLoans} → ${a.openingLoans}, net ${b.net} → ${a.net}; totals loans ${ctx.posBefore.loans} → ${posAfter.loans}, net ${ctx.posBefore.net} → ${posAfter.net}`);
    log(`fin15 1: fund summary outstanding ${ctx.sumBefore.outstandingWithBorrowers} → ${sumAfter.outstandingWithBorrowers}, openingLoans ${ctx.sumBefore.openingLoans} → ${sumAfter.openingLoans}, closing cash ${ctx.sumBefore.closingCash} → ${sumAfter.closingCash}`);
    eq(Math.round((a.loans - b.loans) * 100) / 100, 7200, 'position loans + (NetDue − 3,600)');
    eq(Math.round((a.openingLoans - b.openingLoans) * 100) / 100, 7200, 'position «قروض قائمة عند البدء» + 7,200');
    eq(Math.round((posAfter.net - ctx.posBefore.net) * 100) / 100, 7200, 'position net + 7,200');
    for (const p of [posAfter]) {
      eq(Math.round((p.cash + p.loans + p.owedToUs - p.weOwe - p.net) * 100), 0, 'position totals tie (RAP: net = cash + loans + owedToUs − weOwe)');
      eq(Math.round((p.funds.reduce((x, r2) => x + r2.loans, 0) - p.loans) * 100), 0, 'Σ fund loans = total loans');
    }
    eq(Math.round((sumAfter.outstandingWithBorrowers - ctx.sumBefore.outstandingWithBorrowers) * 100) / 100, 7200, 'fund summary outstanding + 7,200');
    eq(Math.round((sumAfter.openingLoans - ctx.sumBefore.openingLoans) * 100) / 100, 7200, 'fund summary openingLoans + 7,200');
    eq(sumAfter.closingCash, ctx.sumBefore.closingCash, 'cash unchanged (no money moved)');
    eq(Math.round((sumAfter.openingCash + sumAfter.donations + sumAfter.collections + sumAfter.otherIncome - sumAfter.payouts - sumAfter.otherExpenses
      + sumAfter.transfersAndAdjustments + sumAfter.reversals - sumAfter.closingCash) * 100), 0, 'fund summary cash identity ties');
    log(`fin15 1: B3 as of 2026-06-30: loans ${loanFundRow(ctx.posJune).loans} → ${loanFundRow(posJuneAfter).loans}, openingLoans ${loanFundRow(posJuneAfter).openingLoans}`);
    eq(loanFundRow(posJuneAfter).loans, loanFundRow(ctx.posJune).loans, 'as of 2026-06-30 the opening loan is excluded');
    assertLoanConsistent('fin15 1');
  });

  await s.proof(2, 'I-1b: a document collection of 900 → Q = 5; then cancel → 409 Loan.OpeningLocked; PUT opening → 409 Loan.OpeningLocked; collected = NetDue → 400; as-of in the future → 400', async () => {
    ctx.c1 = await collect(acc, fm, ctx.o1, ctx.account, 900);
    const fg = await figuresOf(fm, ctx.o1);
    log(`fin15 2: after the 900 collection Q ${fg.paidCount}, S ${fg.collected}, T ${fg.remaining}; psql live allocations ${layout(ctx.o1).join(' ')}`);
    eq(fg.paidCount, 5, 'Q = 5');
    await expectError('POST', `${L}/${ctx.o1}/cancel`, fm, { reason: 'KPROOF' }, 409, 'Loan.OpeningLocked');
    await expectError('PUT', `${L}/${ctx.o1}/opening`, fm, {
      projectId: ctx.base.project, registrationDate: '2026-03-15', executionDateOverride: '2026-03-15', guarantor: null, notes: null, collectedToDate: 2700, asOfDate: day,
    }, 409, 'Loan.OpeningLocked');
    eq(loanRow(ctx.o1).collected, 4500, 'nothing changed (4,500 collected)');
    const b = await newBorrower('قائم مرفوض');
    await expectError('POST', `${L}/opening`, fm, opening({ borrowerId: b, collected: 10800 }), 400, 'Loan.OpeningAmountInvalid');
    await expectError('POST', `${L}/opening`, fm, opening({ borrowerId: b, collected: 900, asOf: '2099-01-01' }), 400, 'Finance.FutureDate');
    await expectError('POST', `${L}/opening`, fm, opening({ borrowerId: b, collected: 900, asOf: '2026-03-01' }), 400, 'Loan.OpeningDateInvalid');
    await expectError('POST', `${L}/opening`, acc, opening({ borrowerId: b, collected: 900 }), 403);
    assertLoanConsistent('fin15 2');
  });

  await s.proof(3, 'I-1c + B5: an opening loan with a pending write-off → PUT 409 and cancel 409 (Loan.OpeningLocked); write-off cancelled → PUT re-lays; cancel → 0 installments, 0 allocations, Cancelled', async () => {
    const b = await newBorrower('قائم 3');
    const loan = await openingLoan({ borrowerId: b, collected: 1800 });
    const wo = await requestWriteOff(fm, loan);
    eq(sql1(`select "Status" from fin."SimpleEntries" where "Id"='${wo}'`), '2', 'the write-off is Pending');
    const body = { projectId: ctx.base.project, registrationDate: '2026-03-15', executionDateOverride: '2026-03-15', guarantor: null, notes: 'KPROOF edit', collectedToDate: 2700, asOfDate: day };
    await expectError('PUT', `${L}/${loan}/opening`, fm, body, 409, 'Loan.OpeningLocked');
    await expectError('POST', `${L}/${loan}/cancel`, fm, { reason: 'KPROOF' }, 409, 'Loan.OpeningLocked');
    await api('POST', `/api/finance/entries/${wo}/cancel`, fm, undefined, [204]);
    await api('PUT', `${L}/${loan}/opening`, fm, body, [204]);
    log(`fin15 3: after the edit collected ${loanRow(loan).collected}; live ${layout(loan).join(' ')}`);
    eq(loanRow(loan).collected, 2700, 'collected re-set to 2,700');
    eq(allocations(loan, 'not "IsReversed"'), 3, 'three opening allocations re-laid');
    assertLoanConsistent('fin15 3 edit');
    await api('POST', `${L}/${loan}/cancel`, fm, { reason: 'KPROOF أدخل خطأ' }, [204]);
    const r = loanRow(loan);
    log(`fin15 3: cancelled → status ${r.status}, collected ${r.collected}; psql installments ${installments(loan)}, allocations ${allocations(loan)}`);
    eq(r.status, LOAN.Cancelled, 'Cancelled');
    eq(r.collected, 0, 'collected 0');
    eq(installments(loan), 0, '0 installments');
    eq(allocations(loan), 0, '0 allocations');
    assertLoanConsistent('fin15 3');
  });

  await s.proof(4, 'I-1d + B1: an opening loan for a borrower with a live loan → AwaitingApproval (schedule laid) → approve → Active; another rejected (cancel) → 0 installments, 0 allocations', async () => {
    const loan = await openingLoan({ borrowerId: ctx.b1, collected: 900 });
    let r = loanRow(loan);
    log(`fin15 4: concurrent opening → status ${r.status}, collected ${r.collected}, installments ${installments(loan)}, allocations ${allocations(loan)}`);
    eq(r.status, LOAN.AwaitingApproval, 'AwaitingApproval');
    const d = await api('GET', `${L}/${loan}`, fm);
    eq(d.loan.isOpeningBalance, true, 'isOpeningBalance on the list item');
    await expectError('PUT', `${L}/${loan}`, fm, { projectId: ctx.base.project, registrationDate: '2026-03-15', executionDateOverride: '2026-04-15', guarantor: null, notes: null },
      409, 'Loan.InvalidTransition');
    assertLoanConsistent('fin15 4 awaiting');
    await api('POST', `${L}/${loan}/approve`, admin, undefined, [204]);
    r = loanRow(loan);
    eq(r.status, LOAN.Active, 'approved straight to Active');
    eq(r.payout, null, 'still no payout');
    const rejected = await openingLoan({ borrowerId: ctx.b1, collected: 1800 });
    eq(loanRow(rejected).status, LOAN.AwaitingApproval, 'AwaitingApproval');
    await api('POST', `${L}/${rejected}/cancel`, fm, { reason: 'KPROOF مرفوض' }, [204]);
    log(`fin15 4: B1 reject (POST /cancel on AwaitingApproval) → status ${loanRow(rejected).status}, installments ${installments(rejected)}, allocations ${allocations(rejected)}, collected ${loanRow(rejected).collected}`);
    eq(loanRow(rejected).status, LOAN.Cancelled, 'Cancelled');
    eq(installments(rejected), 0, '0 installments');
    eq(allocations(rejected), 0, '0 allocations');
    eq(loanRow(rejected).collected, 0, 'collected 0');
    assertLoanConsistent('fin15 4');
  });

  // ---------------- I-2 re-pack ----------------
  await s.proof(5, 'I-2: C1 then C2 (900 each) approved → reverse C1 → installment 1 paid by C2, installment 2 open, Q = 1, figures per §3.1; A-3 + statement show C2 on installment 1 (B6)', async () => {
    const b = await newBorrower('إعادة ترتيب');
    const loan = await registerLoan(acc, { borrowerId: b, productId: ctx.t1, projectId: ctx.base.project });
    await payout(acc, fm, loan, ctx.account);
    const c1 = await collect(acc, fm, loan, ctx.account, 900);
    const c2 = await collect(acc, fm, loan, ctx.account, 900);
    log(`fin15 5: before ${layout(loan).join(' ')}`);
    const rev = await reverse(fm, c1);
    await approve(fm, rev);
    const live = layout(loan);
    log(`fin15 5: after reversing C1 ${live.join(' ')}`);
    eq(live.length, 1, 'one live allocation');
    eq(live[0], `1:${c2}:900.00`, 'installment 1 paid by C2');
    eq(sql1(`select "PaidAmount" from fin."LoanInstallments" where "LoanId"='${loan}' and "SeqNo"=2`), '0.00', 'installment 2 open');
    eq(allocations(loan, `"IsReversed" and "ReversedByTransactionId"='${rev}'`), 2, 'C1 row and C2\'s old row reversed by the collection reversal');
    const d = await api('GET', `${L}/${loan}`, fm);
    const grace = Number(sql1(`select "Value" from fin."Settings" where "Key"='Finance.Loans.LateGraceDays'`));
    const m = compute({ p: d.loan.executionDate, m: 12, value: 12000, rate: 0.1, collected: 900, paidThisMonth: 900, status: 'Active' }, day, grace);
    log(`fin15 5: figures Q ${d.loan.figures.paidCount} S ${d.loan.figures.collected} T ${d.loan.figures.remaining} AA ${d.loan.figures.firstUnpaid} status ${d.loan.figures.displayStatus}; mirror Q ${m.q} S ${m.s} T ${m.t} AA ${m.aa} ${m.status}`);
    eq(d.loan.figures.paidCount, 1, 'Q = 1');
    eq(d.loan.figures.paidCount, m.q, 'Q (mirror)');
    eq(d.loan.figures.remaining, m.t, 'T (mirror)');
    eq(d.loan.figures.firstUnpaid, m.aa, 'AA (mirror)');
    eq(d.loan.figures.displayStatus, m.status, 'status (mirror)');
    const page = await api('GET', `${L}/collections?search=${encodeURIComponent(d.loan.number)}&pageSize=10`, fm);
    const rowC2 = page.items.find((x) => x.transactionId === c2);
    const rowC1 = page.items.find((x) => x.transactionId === c1);
    log(`fin15 5: A-3 C2 installmentNo ${rowC2?.installmentNo}, C1 installmentNo ${rowC1?.installmentNo} reversed ${rowC1?.reversed}`);
    eq(rowC2.installmentNo, 1, 'A-3: C2 on installment 1');
    eq(rowC1.installmentNo, null, 'A-3: C1 has no live allocation');
    eq(rowC1.reversed, true, 'A-3: C1 reversed');
    const st = await api('GET', `${L}/${loan}/statement`, fm);
    eq(st.payments.find((p) => p.transactionId === c2).installmentNo, 1, 'statement: C2 against installment 1');
    assertLoanConsistent('fin15 5');
  });

  await s.proof(6, 'S4a: opening 3,600 + C1 900 + C2 900, reverse C1 → the opening rows stay on 1-4, C2 moves to 5; every re-packed row (opening included) reversed by the reversal', async () => {
    const b = await newBorrower('قائم إعادة');
    const loan = await openingLoan({ borrowerId: b, collected: 3600 });
    const c1 = await collect(acc, fm, loan, ctx.account, 900);
    const c2 = await collect(acc, fm, loan, ctx.account, 900);
    log(`fin15 6: before ${layout(loan).join(' ')}`);
    const rev = await reverse(fm, c1);
    await approve(fm, rev);
    const live = layout(loan);
    log(`fin15 6: after ${live.join(' ')}`);
    eq(live.join(' '), `1:opening:900.00 2:opening:900.00 3:opening:900.00 4:opening:900.00 5:${c2}:900.00`, 'opening first, C2 on installment 5');
    eq(allocations(loan, `"IsOpening" and "IsReversed" and "ReversedByTransactionId"='${rev}'`), 4, 'the four old opening rows reversed by the reversal');
    eq((await figuresOf(fm, loan)).paidCount, 5, 'Q = 5');
    assertLoanConsistent('fin15 6');
  });

  await s.proof(7, 'S4b: reversing the NEWEST collection → the layout is unchanged; no row is written (psql allocation count before/after)', async () => {
    const b = await newBorrower('أحدث');
    const loan = await registerLoan(acc, { borrowerId: b, productId: ctx.t1, projectId: ctx.base.project });
    await payout(acc, fm, loan, ctx.account);
    await collect(acc, fm, loan, ctx.account, 900);
    const c2 = await collect(acc, fm, loan, ctx.account, 900);
    const before = allocations(loan);
    const liveBefore = layout(loan);
    const rev = await reverse(fm, c2);
    await approve(fm, rev);
    const after = allocations(loan);
    log(`fin15 7: allocation rows ${before} → ${after}; live ${liveBefore.join(' ')} → ${layout(loan).join(' ')}`);
    eq(after, before, 'no row inserted');
    eq(allocations(loan, `"IsReversed" and "ReversedByTransactionId"='${rev}'`), 1, 'only C2\'s own row reversed');
    eq(layout(loan).join(' '), liveBefore[0], 'C1 stays on installment 1');
    assertLoanConsistent('fin15 7');
  });

  await s.proof(8, 'S5 + R2-FIX-2 F-3: reversing a collection of a WRITTEN-OFF loan → 409 Loan.ReverseWriteOffFirst (reverse the write-off first)', async () => {
    const b = await newBorrower('معفى');
    const loan = await openingLoan({ borrowerId: b, collected: 3600 });
    const c = await collect(acc, fm, loan, ctx.account, 900);
    const wo = await requestWriteOff(fm, loan);
    await api('POST', `/api/finance/entries/${wo}/approve`, admin, undefined, [204]);
    eq(loanRow(loan).status, LOAN.WrittenOff, 'WrittenOff');
    const body = await expectError('POST', `/api/finance/transactions/${c}/reverse`, fm, { reason: 'KPROOF' }, 409, 'Loan.ReverseWriteOffFirst');
    ok(body.detail.includes('اعكس الإعفاء أولًا'), 'the Arabic text names the order');
    eq(sql1(`select count(*) from fin."FinancialTransactions" where "ReversesTransactionId"='${c}'`), '0', 'psql: no reversal saved');
    assertLoanConsistent('fin15 8');
  });

  // ---------------- I-3 entry places ----------------
  await s.proof(9, 'I-3: E4 with ToPlace Assets → 400 Entry.SystemPlaceNotAllowed (ar «قرض قائم» / en «existing loan»); E6 with FromPlace Loans → 400; dev rows listed (ids only)', async () => {
    const rows = sql(`select "Id" from fin."SimpleEntries" where ("FromPlace" in (5, 6) or "ToPlace" in (5, 6)) and "LoanId" is null`);
    log(`fin15 9: psql entries with a user-chosen Assets/Loans place (not a loan write-off): ${rows ? rows.split('\n').join(', ') : 'none'} (no data changed)`);
    const entry = (o) => ({
      template: o.template, date: day, amount: 500, fundId: FUND.general(), fromPlace: o.from, toPlace: o.to, fromCategoryId: null, toCategoryId: null,
      partySupplierId: null, partyText: 'KPROOF', relatedTransactionId: null, sourceEntryId: null, description: 'KPROOF', reason: 'KPROOF', reference: null,
    });
    const ar = await expectError('POST', '/api/finance/entries', fm, entry({ template: 'Opening', from: 'Opening', to: 'Assets' }), 400, 'Entry.SystemPlaceNotAllowed');
    ok(String(ar.detail).includes('قرض قائم'), `ar detail names «قرض قائم» (${ar.detail})`);
    const res = await fetch(`${process.env.AMS_API_URL ?? 'http://localhost:5280'}/api/finance/entries`, {
      method: 'POST', headers: { authorization: `Bearer ${fm}`, accept: 'application/json', 'accept-language': 'en', 'content-type': 'application/json; charset=utf-8' },
      body: JSON.stringify(entry({ template: 'Opening', from: 'Opening', to: 'Loans' })) });
    const en = await res.json();
    log(`  POST /api/finance/entries (en) -> ${res.status} ${en.title} «${en.detail}»`);
    eq(res.status, 400, 'en status');
    ok(String(en.detail).includes('existing loan'), 'en detail names “existing loan” (RAP: the opening-asset hint is gone)');
    await expectError('POST', '/api/finance/entries', fm, entry({ template: 'Free', from: 'Loans', to: 'Opening' }), 400, 'Entry.SystemPlaceNotAllowed');
  });

  // ---------------- I-4 ----------------
  await s.proof(10, 'I-4: a pending collection + reverse the payout → 409 Loan.HasPendingCollections (create); a reversal created first then a collection → approve 409; cancel the collection → reverse OK', async () => {
    const b = await newBorrower('عكس الصرف');
    const loan = await registerLoan(acc, { borrowerId: b, productId: ctx.t1, projectId: ctx.base.project });
    const po = await payout(acc, fm, loan, ctx.account);
    const pending = (await api('POST', `${L}/${loan}/collections`, acc, { date: day, amount: 900, accountId: ctx.account, method: null, notes: null }, [201])).transactionId;
    await expectError('POST', `/api/finance/transactions/${po}/reverse`, fm, { reason: 'KPROOF' }, 409, 'Loan.HasPendingCollections');
    await api('POST', `/api/finance/transactions/${pending}/cancel`, fm, { reason: 'KPROOF' }, [204]);
    const rev = await reverse(fm, po);
    const pending2 = (await api('POST', `${L}/${loan}/collections`, acc, { date: day, amount: 900, accountId: ctx.account, method: null, notes: null }, [201])).transactionId;
    await expectError('POST', `/api/finance/transactions/${rev}/approve`, fm, undefined, 409, 'Loan.HasPendingCollections');
    eq(sql1(`select "Status" from fin."FinancialTransactions" where "Id"='${rev}'`), '2', 'the reversal stays PendingApproval');
    await api('POST', `/api/finance/transactions/${pending2}/cancel`, fm, { reason: 'KPROOF' }, [204]);
    await approve(fm, rev);
    log(`fin15 10: after cancelling the collection, the payout reversal approved → loan status ${loanRow(loan).status}`);
    eq(loanRow(loan).status, LOAN.Cancelled, 'Cancelled');
    assertLoanConsistent('fin15 10');
  });

  // ---------------- I-5 ----------------
  await s.proof(11, 'I-5: installment 5 with 300 paid, collect 600 → «يغطي باقي القسط 5 (600)», PaidBefore 300; 300 of a fresh one → «300 من القسط 6»', async () => {
    const b = await newBorrower('باقي القسط');
    const loan = await openingLoan({ borrowerId: b, collected: 3900 });
    const pv = await api('GET', `${L}/${loan}/collections/preview?amount=600&date=${day}`, acc);
    log(`fin15 11: preview 600 → «${pv.sentence}» ${JSON.stringify(pv.coverage)}`);
    eq(pv.sentence, 'يغطي باقي القسط 5 (600)', 'sentence');
    eq(pv.coverage[0].paidBefore, 300, 'PaidBefore');
    const pv2 = await api('GET', `${L}/${loan}/collections/preview?amount=900&date=${day}`, acc);
    log(`fin15 11: preview 900 → «${pv2.sentence}»`);
    eq(pv2.sentence, 'يغطي باقي القسط 5 (600) و 300 من القسط 6', 'sentence with a partial next installment');
    ctx.i5 = loan;
  });

  // ---------------- A-1, A-2 ----------------
  await s.proof(12, 'A-1: the approvals list shows a pending collection with its loan number and borrower; command count of a page with a loan document = without + 1', async () => {
    ctx.pendingAcc = (await api('POST', `${L}/${ctx.i5}/collections`, acc, { date: day, amount: 600, accountId: ctx.account, method: null, notes: 'KPROOF A-1' }, [201])).transactionId;
    // The route's page-size parameter is `size` (default 50) and the queue is oldest first: read the LAST page of 200, where
    // this run's newest pending document is (BS-A4: `pageSize` was ignored, which only showed once dev held 50 pending).
    const first = await api('GET', '/api/finance/approvals?page=1&size=200', fm);
    const list = first.totalCount > 200 ? await api('GET', `/api/finance/approvals?page=${Math.ceil(first.totalCount / 200)}&size=200`, fm) : first;
    const row1 = list.items.find((x) => x.id === ctx.pendingAcc);
    const d = await api('GET', `/api/finance/transactions/${ctx.pendingAcc}`, fm);
    log(`fin15 12: approvals row loanId ${row1?.loanId} loanNumber ${row1?.loanNumber} borrower «${row1?.borrowerName}»; detail ${d.loanNumber} «${d.borrowerName}»`);
    ok(row1 && row1.loanId === ctx.i5 && /^LN_/.test(row1.loanNumber) && row1.borrowerName.includes('KPROOF-باقي القسط'), 'approvals row carries the loan');
    eq(d.loanNumber, row1.loanNumber, 'detail loan number');
    const number = d.number;
    const count = async (path) => {
      const n = [];
      for (let i = 0; i < 3; i += 1) {
        // the cloud API logs each command twice (Serilog + the console provider); count the Serilog line only
        const before = apiLogCount('INF] Executed DbCommand');
        await api('GET', path, fm);
        await new Promise((r) => setTimeout(r, 300));
        n.push(apiLogCount('INF] Executed DbCommand') - before);
      }
      return Math.min(...n);
    };
    const withLoan = await count(`/api/finance/transactions?page=1&pageSize=1&search=${encodeURIComponent(number)}`);
    // the same page shape without a loan: this run's donation into the loan account (an Income too, same account and fund)
    const plain = sql1(`select "Number" from fin."FinancialTransactions" where "AccountId"='${ctx.account}' and "Type"=1 and "LoanId" is null order by "CreatedAtUtc" limit 1`);
    const withoutLoan = await count(`/api/finance/transactions?page=1&pageSize=1&search=${encodeURIComponent(plain)}`);
    log(`fin15 12: commands per register page of one Income (auth baseline included): ${number} with a loan ${withLoan}, ${plain} without ${withoutLoan}`);
    ok(withLoan - withoutLoan <= 1, 'one extra command at most');
  });

  await s.proof(13, 'A-2: FinanceManager → every section; Accountant 403; LoansOfficer 403; own items canApprove false with RequireDifferentApprover on; /count = actionable rows', async () => {
    // one item per section: a pending payout, a pending collection by the FM (own) and one by the accountant, a reviewed
    // collection (1,200 on a 900 installment), a concurrent loan, a pending write-off (requested by the FM)
    const b = await newBorrower('تنتظر');
    const loan = await registerLoan(acc, { borrowerId: b, productId: ctx.t1, projectId: ctx.base.project });
    ctx.pendingPayout = await payout(acc, fm, loan, ctx.account, { approveIt: false });
    ctx.ownCollection = (await api('POST', `${L}/${ctx.o1}/collections`, fm, { date: day, amount: 900, accountId: ctx.account, method: null, notes: 'KPROOF own' }, [201])).transactionId;
    const reviewedLoan = await openingLoan({ borrowerId: await newBorrower('مراجعة'), collected: 900 });
    ctx.reviewDoc = await collect(acc, fm, reviewedLoan, ctx.account, 1200);
    const concurrentLoan = await registerLoan(acc, { borrowerId: ctx.b1, productId: ctx.t1, projectId: ctx.base.project });
    ctx.writeOffLoan = await openingLoan({ borrowerId: await newBorrower('إعفاء معلق'), collected: 1800 });
    ctx.writeOff = await requestWriteOff(fm, ctx.writeOffLoan);
    const w = await api('GET', `${L}/pending`, fm);
    log(`fin15 13: FM sections payouts ${w.payouts?.length}, collections ${w.collections?.length}, reviewed ${w.reviewed?.length}, concurrentLoans ${w.concurrentLoans?.length}, writeOffs ${w.writeOffs?.length}; count ${w.count}`);
    for (const k of ['payouts', 'collections', 'reviewed', 'concurrentLoans', 'writeOffs']) ok(Array.isArray(w[k]), `${k} present`);
    ok(w.payouts.some((p) => p.transactionId === ctx.pendingPayout), 'the pending payout');
    const mine = w.collections.find((c) => c.transactionId === ctx.ownCollection);
    const theirs = w.collections.find((c) => c.transactionId === ctx.pendingAcc);
    ok(mine && theirs, 'both pending collections');
    // S1: the two pending collections of ctx.i5 / ctx.o1 - the A-1 one on ctx.i5 (600 → «باقي القسط 5 (600)»)
    log(`fin15 13: S1 sentences «${theirs.sentence}» (other pending ${theirs.otherPendingOnLoan}), own «${mine.sentence}»`);
    eq(theirs.sentence, 'يغطي باقي القسط 5 (600)', 'S1 sentence');
    ok(w.reviewed.some((r) => r.transactionId === ctx.reviewDoc), 'the reviewed collection');
    const cl = w.concurrentLoans.find((c) => c.loanId === concurrentLoan);
    ok(cl && cl.otherLoans.some((o) => o.loanId === ctx.o1), 'the concurrent loan with the borrower\'s other loans');
    const wo = w.writeOffs.find((x) => x.entryId === ctx.writeOff);
    log(`fin15 13: write-off remainingNow ${wo.remainingNow} amount ${wo.amount} stale ${wo.stale} canApprove ${wo.canApprove}`);
    eq(wo.canApprove, false, 'own write-off: never approvable by its requester');
    eq((await api('GET', `${L}/pending/count`, fm)).count, w.count, '/count = count');
    await setSetting(admin, 'Finance.RequireDifferentApprover', 'true');
    try {
      const w2 = await api('GET', `${L}/pending`, fm);
      const mine2 = w2.collections.find((c) => c.transactionId === ctx.ownCollection);
      const theirs2 = w2.collections.find((c) => c.transactionId === ctx.pendingAcc);
      log(`fin15 13: with RequireDifferentApprover on: own canApprove ${mine2.canApprove}, accountant's ${theirs2.canApprove}; count ${w.count} → ${w2.count}`);
      eq(mine2.canApprove, false, 'own collection canApprove false');
      eq(theirs2.canApprove, true, 'someone else\'s canApprove true');
      const actionable = ['payouts', 'collections', 'concurrentLoans', 'writeOffs'].reduce((a, k) => a + w2[k].filter((x) => x.canApprove).length, 0) + w2.reviewed.length;
      eq(w2.count, actionable, 'count = actionable rows only');
      eq((await api('GET', `${L}/pending/count`, fm)).count, w2.count, '/count with the setting on');
    } finally {
      await setSetting(admin, 'Finance.RequireDifferentApprover', 'false');
    }
    await expectError('GET', `${L}/pending`, acc, undefined, 403);
    await expectError('GET', `${L}/pending/count`, acc, undefined, 403);
    await expectError('GET', `${L}/pending`, fin.tokens.loansofficer, undefined, 403);
    // leave nothing pending behind
    await api('POST', `/api/finance/entries/${ctx.writeOff}/cancel`, fm, undefined, [204]);
    for (const id of [ctx.pendingPayout, ctx.ownCollection, ctx.pendingAcc]) await api('POST', `/api/finance/transactions/${id}/cancel`, fm, { reason: 'KPROOF' }, [204]);
    await api('POST', `/api/finance/loans/collections/${ctx.reviewDoc}/review`, fm, undefined, [204]);
    await api('POST', `${L}/${concurrentLoan}/cancel`, fm, { reason: 'KPROOF' }, [204]);
    assertLoanConsistent('fin15 13');
  });

  // ---------------- A-3 ----------------
  await s.proof(14, 'A-3: the collections register lists every loan collection (TotalCount = psql); needsReview=true → only flagged; paging over > 50 rows; a borrower\'s collections found by name', async () => {
    // The step makes its own rows: the fin11 seed it used to lean on is retired (NOAPP), so a database without old seed
    // data had 12 collections. One KPROOF loan gets enough 100.00 collections to pass 50 rows (at least 2).
    const countSql = `select count(*) from fin."FinancialTransactions" where "LoanId" is not null and "Type" = 1`;
    const k = Math.max(2, 51 - Number(sql1(countSql)));
    const name = 'سجل التحصيل';
    const b = await newBorrower(name);
    const loan = await registerLoan(acc, { borrowerId: b, productId: ctx.t1, projectId: ctx.base.project });
    await payout(acc, fm, loan, ctx.account);
    // 100.00 is not the installment (1,100.00), so each collection comes flagged: mark it reviewed, as a finance manager
    // would, so the run leaves nothing in the review queue.
    for (let i = 0; i < k; i++) {
      const c = await collect(acc, fm, loan, ctx.account, 100);
      await api('POST', `${L}/collections/${c}/review`, fm, undefined, [204]);
    }
    log(`fin15 14: ${k} collections of 100.00 on loan ${loan}, each reviewed`);
    const all = await api('GET', `${L}/collections?page=1&pageSize=50`, fm);
    const psqlTotal = Number(sql1(countSql));
    log(`fin15 14: totalCount ${all.totalCount} (psql ${psqlTotal}); page 1 ${all.items.length} rows`);
    eq(all.totalCount, psqlTotal, 'TotalCount = psql');
    ok(all.totalCount > 50, 'more than 50 rows');
    const p2 = await api('GET', `${L}/collections?page=2&pageSize=50`, fm);
    ok(p2.items.length > 0 && p2.items.every((x) => !all.items.some((y) => y.transactionId === x.transactionId)), 'page 2 disjoint from page 1');
    const own = await api('GET', `${L}/collections?search=${encodeURIComponent(`KPROOF-${name} ${f.tag}`)}&page=1&pageSize=200`, fm);
    log(`fin15 14: the borrower's name search → ${own.totalCount} collections`);
    eq(own.totalCount, k, 'the borrower\'s collections, found by name');
    ok(own.items.every((x) => x.loanId === loan), 'only that borrower\'s loan');
    const flagged = await api('GET', `${L}/collections?needsReview=true&page=1&pageSize=200`, fm);
    const psqlFlagged = Number(sql1(`select count(*) from fin."FinancialTransactions" where "LoanId" is not null and "Type" = 1 and "NeedsReview"`));
    log(`fin15 14: needsReview=true → ${flagged.totalCount} (psql ${psqlFlagged})`);
    ok(flagged.items.every((x) => x.needsReview), 'only flagged rows');
    eq(flagged.totalCount, psqlFlagged, 'flagged total = psql');
    ok(all.items.every((x) => ['Ok', 'AmountDiffers'].includes(x.check)), 'check is a code (S2; R2-FIX-2 F-5: the preview\'s Ok / AmountDiffers)');
    const officer = await request('GET', `${L}/collections?page=1&pageSize=10`, { token: fin.tokens.loansofficer });
    log(`fin15 14: the loans officer (Loans.View) → ${officer.status}`);
    eq(officer.status, 200, 'Loans.View reads the register');
  });

  // RAP (2026-12): A-4 (asset purchase candidates, proof 15) and A-5 (payroll accounts, proof 16) were cut - fixed assets
  // and payroll posting left the app. Their numbers are not reused.

  // ---------------- I-6 ----------------
  await s.proof(17, 'I-6: the read-only residue SELECT runs; its output quoted', async () => {
    const out = execFileSync('psql', ['-h', 'localhost', '-p', '5544', '-U', 'postgres', '-d', process.env.AMS_KPROOF_DB || 'ams_modular', '-At', '-F', ' | ',
      '-v', 'ON_ERROR_STOP=1', '-f', join(REPO, 'scripts', 'kproof', 'sql', 'dev-r2-residue.sql')], { encoding: 'utf8' });
    log(`fin15 17: dev-r2-residue.sql →\n${out.trim() || '(0 rows)'}`);
  });

  // ---------------- R2-FIX-2 ----------------
  // RAP (2026-12): Finance.Assets.Manage left the gate with fixed assets, so the accountant (who held it for the asset
  // custodian picker) is now 403 like the loans officer; the finance manager (Accounts.Manage) still reads it.
  await s.proof(18, 'R2-FIX-2 F-1 + RAP: /lookups/employees - the finance manager (Accounts.Manage) 200; the accountant and the loans officer (neither of the two) 403', async () => {
    const r = await request('GET', '/api/finance/lookups/employees?take=5', { token: fm });
    log(`fin15 18: finance manager → ${r.status}, ${Array.isArray(r.data) ? r.data.length : '-'} rows`);
    eq(r.status, 200, 'the finance manager reads the employee picker');
    await expectError('GET', '/api/finance/lookups/employees?take=5', acc, undefined, 403);
    await expectError('GET', '/api/finance/lookups/employees?take=5', fin.tokens.loansofficer, undefined, 403);
  });

  await s.proof(19, 'R2-FIX-2 F-2 (record): an opening loan as of today; a collection dated today − 4 → 400 Loan.CollectionBeforeOpening (the as-of date in detail); dated today → 201', async () => {
    const b = await newBorrower('تحصيل قبل الإدخال');
    ctx.f2 = await openingLoan({ borrowerId: b, collected: 3600, asOf: day });
    const before = dayOffset(-4);
    log(`fin15 19: as-of ${day}, refused date ${before}, accepted date ${day}`);
    const body = await expectError('POST', `${L}/${ctx.f2}/collections`, acc, { date: before, amount: 900, accountId: ctx.account, method: null, notes: null }, 400, 'Loan.CollectionBeforeOpening');
    log(`fin15 19: detail «${body.detail}», args ${JSON.stringify(body.args)}`);
    ok(body.detail.includes(day.split('-').reverse().join('/')), 'the detail names the as-of date as dd/MM/yyyy (BS-A6)');
    eq(body.args?.[0], day, 'args keeps it ISO (BS-A6)');
    eq(sql1(`select count(*) from fin."FinancialTransactions" where "LoanId"='${ctx.f2}' and "Type" = 1`), '0', 'psql: nothing saved');
    const okDoc = await api('POST', `${L}/${ctx.f2}/collections`, acc, { date: day, amount: 900, accountId: ctx.account, method: null, notes: null }, [201, 200]);
    eq(sql1(`select count(*) from fin."FinancialTransactions" where "LoanId"='${ctx.f2}' and "Type" = 1`), '1', 'psql: one collection');
    await approve(fm, okDoc.transactionId);
    assertLoanConsistent('fin15 19');
  });

  await s.proof(20, 'R2-FIX-2 F-2 (preview): the same two dates → check Loan.CollectionBeforeOpening / Ok', async () => {
    const before = await api('GET', `${L}/${ctx.f2}/collections/preview?amount=900&date=${dayOffset(-4)}`, acc);
    const same = await api('GET', `${L}/${ctx.f2}/collections/preview?amount=900&date=${day}`, acc);
    log(`fin15 20: preview ${dayOffset(-4)} → ${before.check}; ${day} → ${same.check}`);
    eq(before.check, 'Loan.CollectionBeforeOpening', 'refused date');
    eq(same.check, 'Ok', 'as-of date');
  });

  await s.proof(21, 'R2-FIX-2 F-5: the collections register\'s check ∈ {Ok, AmountDiffers}; every needsReview row is AmountDiffers', async () => {
    const page = await api('GET', `${L}/collections?page=1&pageSize=200`, fm);
    const codes = [...new Set(page.items.map((x) => x.check))];
    const flagged = page.items.filter((x) => x.needsReview);
    log(`fin15 21: codes ${JSON.stringify(codes)}; needsReview rows ${flagged.length}, their codes ${JSON.stringify([...new Set(flagged.map((x) => x.check))])}`);
    ok(codes.every((c) => ['Ok', 'AmountDiffers'].includes(c)), 'one code set');
    ok(flagged.every((x) => x.check === 'AmountDiffers'), 'needsReview rows = AmountDiffers');
  });

  await s.proof(22, 'R2-FIX-2 F-4: the loan re-pack seeder\'s Information summary line in the API log (this boot)', async () => {
    const path = process.env.AMS_API_LOG;
    const text = path ? readFileSync(path, 'utf8') : '';
    const lines = text.split('\n').filter((l) => l.includes('Loan re-pack:'));
    log(`fin15 22: ${path} →\n${lines.join('\n') || '(no re-pack line)'}`);
    ok(lines.length > 0, 'the seeder logged its pass');
  });

  // ---------------- LPR (2026-12): the payout reversal keeps the schedule ----------------
  await s.proof(23, 'LPR: payout + 2 collections → reverse the payout 409 Loan.HasCollections; reverse both collections → the payout reversal posts, Cancelled, the 12 installments and every allocation row kept; the reads show no schedule; the same with no collection at all', async () => {
    const paid = (loan) => sql1(`select coalesce(sum("PaidAmount"), 0)::numeric(18,2) from fin."LoanInstallments" where "LoanId"='${loan}'`);
    const allocationRows = (loan) => sql(`select "Id" || ' ' || "InstallmentId" || ' ' || "Amount" || ' ' || "ReversedByTransactionId"
      from fin."LoanAllocations" where "LoanId"='${loan}' order by "Id"`);
    const cancelled = async (loan, payments) => {
      const r = loanRow(loan);
      log(`fin15 23: status ${r.status}, collected ${r.collected}; psql installments ${installments(loan)} (paid ${paid(loan)}), allocations ${allocations(loan)}, live ${allocations(loan, 'not "IsReversed"')}`);
      eq(r.status, LOAN.Cancelled, 'Cancelled');
      eq(r.collected, 0, 'collected 0');
      eq(installments(loan), 12, 'the 12 installments are kept');
      eq(paid(loan), '0.00', 'nothing paid on them');
      eq(allocations(loan, 'not "IsReversed"'), 0, 'no live allocation');
      const d = await api('GET', `${L}/${loan}`, fm);
      eq(d.schedule.length, 0, 'a cancelled loan shows no schedule');
      eq(d.payments.filter((p) => p.reversed).length, payments, 'its payments are listed, reversed');
      eq(d.loan.figures.displayStatus, 'Cancelled', 'displayStatus');
      const pv = await api('GET', `${L}/${loan}/collections/preview?amount=900&date=${day}`, acc);
      eq(pv.check, 'Loan.NotActive', 'preview check');
      eq(pv.coverage.length, 0, 'preview covers nothing');
    };
    const start = balanceOf(ctx.account);

    const loan = await registerLoan(acc, { borrowerId: await newBorrower('عكس بعد التحصيل'), productId: ctx.t1, projectId: ctx.base.project });
    const po = await payout(acc, fm, loan, ctx.account);
    const c1 = await collect(acc, fm, loan, ctx.account, 900);
    const c2 = await collect(acc, fm, loan, ctx.account, 900);
    await expectError('POST', `/api/finance/transactions/${po}/reverse`, fm, { reason: 'KPROOF' }, 409, 'Loan.HasCollections');
    await submit(fm, await reverse(fm, c1)); // C2 is re-packed onto installment 1, so it leaves reversed rows on both
    await submit(fm, await reverse(fm, c2));
    const before = allocationRows(loan);
    eq(before.split('\n').length, 3, 'reversed allocation rows: C1, C2, C2 re-packed');
    await submit(fm, await reverse(fm, po));
    await cancelled(loan, 2);
    eq(allocationRows(loan), before, 'the payout reversal changed no allocation row');
    eq(balanceOf(ctx.account), start, 'the account is back to its balance before the loan');
    assertLoanConsistent('fin15 23 (collections reversed)');

    const loan2 = await registerLoan(acc, { borrowerId: await newBorrower('عكس بلا تحصيل'), productId: ctx.t1, projectId: ctx.base.project });
    const po2 = await payout(acc, fm, loan2, ctx.account);
    await submit(fm, await reverse(fm, po2));
    await cancelled(loan2, 0);
    eq(balanceOf(ctx.account), start, 'the account is back again');
    assertLoanConsistent('fin15 23 (no collection)');
  });

  return s.results;
}
