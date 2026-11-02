// FINANCE rev. 2 L4 (docs/FINANCE-R2-PLAN.md §3.2, §3.7; review R4, R9): collections, the sheet reads, the dashboard and
// the loan-fund summary. The LoanMath proof (1) seeds the prototype's 10 loans through the API (approving every collection
// in date order, so the allocation order matches the sheet) and compares GET /loans cell by cell with the independent JS
// mirror (loanmath.mjs) - anchored first to the literal §3.2 table - and with the literal table itself while today's
// expected row equals it. Users: kproof.financemanager (setup, approvals, AllFunds), kproof.accountant (loans, collections),
// kproof.loansofficer (FundAccess proof). Every money proof ends with fin_balance_check.sql AND fin_loan_check.sql.
import { api, dayOffset, eq, log, ok, request, sql, sql1, suite, today } from './lib.mjs';
import { apiLogCount, approve, assertLoanConsistent, expectError, financeFixture, FUND, reverse, setFundAccess, sqlScript } from './finlib.mjs';
import { checkAgainstTable, LOANS, row, TABLE_3_2, TABLE_COLUMNS, TYPES } from './loanmath.mjs';
import { borrower, collect, loanAccount, LOAN, loanRow, product, registerLoan } from './loanlib.mjs';

const grantsOf = () => Number(sql1(`select coalesce(sum(l."DiscountAmount"),0) from fin."Loans" l join fin."FinancialTransactions" t on t."Id" = l."PayoutTransactionId"
  where t."Status" = 3 and t."ReversedByTransactionId" is null and t."Date" between '2025-09-01' and current_date`));

export default async function fin11(f) {
  const s = suite('fin11');
  const { admin } = f.tokens;
  const fin = await financeFixture(f, { loans: true });
  const fm = fin.tokens.financemanager;
  const acc = fin.tokens.accountant;
  const ctx = {};
  const day = today();

  // ---------------- the §3.2 seed ----------------
  await s.proof(1, 'LoanMath: the 10 prototype loans through the API = the JS mirror cell by cell (anchored to the literal §3.2 table)', async () => {
    const anchor = checkAgainstTable();
    eq(anchor.length, 0, `mirror vs the literal §3.2 table at 2026-10-04 (${anchor.join('; ')})`);
    ctx.grantsBefore = grantsOf();
    ctx.account = await loanAccount(f, fm, { label: 'خزينة §3.2', fund: 300000, date: '2025-09-01' });
    const centers = {};
    const villages = {};
    for (const [center, vs] of Object.entries({ 'إبشواي': ['قصر الباسل', 'أبو دنقاش', 'الشواشنة'], 'يوسف الصديق': ['النزلة', 'قوته'], 'طامية': ['المظاطلي', 'قصر رشوان'] })) {
      centers[center] = (await api('POST', '/api/finance/loans/centers', fm, { nameAr: `KPROOF-${center} ${f.tag}` })).id;
      for (const v of vs) villages[v] = (await api('POST', '/api/finance/loans/villages', fm, { centerId: centers[center], nameAr: `KPROOF-${v} ${f.tag}` })).id;
    }
    const projects = {};
    for (const p of ['بقالة', 'ماشية', 'خياطة', 'دواجن', 'عربة خضار']) projects[p] = (await api('POST', '/api/finance/loans/projects', fm, { nameAr: `KPROOF-${p} ${f.tag}` })).id;
    const products = {};
    for (const [key, t] of Object.entries(TYPES)) products[key] = await product(f, fm, { name: `${t.name} §3.2`, amount: t.value, rate: t.rate, months: t.m });
    ctx.centers = centers;
    ctx.loans = {};
    for (const l of LOANS) {
      const b = await borrower(f, acc, { center: centers[l.c], village: villages[l.v], name: `مستفيد ${l.no}`, phone: `0100000${String(l.no).padStart(4, '0')}` });
      const p = l.ov ?? l.reg;
      const id = await registerLoan(acc, { borrowerId: b.id, productId: products[l.t], projectId: projects[l.pj], registrationDate: l.reg, executionDateOverride: p });
      const r = await api('POST', `/api/finance/loans/${id}/payout`, acc, { accountId: ctx.account, date: p < day ? p : day, method: null, reference: null }, [201]);
      await approve(fm, r.transactionId);
      for (const [date, amount] of [...l.pay].filter(([d]) => d <= day).sort(([a], [b2]) => a.localeCompare(b2))) {
        await collect(acc, fm, id, ctx.account, amount, { date });
      }
      ctx.loans[l.no] = id;
    }
    assertLoanConsistent('fin11 1 seed');
    const list = await api('GET', `/api/finance/loans?search=${encodeURIComponent(f.tag)}&productId=${products.T1}`, fm);
    ok(list.length === 5, `T1 filter: 5 loans (${list.length})`);
    const all = await api('GET', `/api/finance/loans?search=${encodeURIComponent(f.tag)}`, fm);
    const byId = Object.fromEntries(all.map((x) => [x.id, x]));
    const grace = Number(sql1(`select "Value" from fin."Settings" where "Key"='Finance.Loans.LateGraceDays'`));
    const literalToday = LOANS.every((l, i) => JSON.stringify(row(l, day, grace)) === JSON.stringify(TABLE_3_2[i]));
    const lines = [];
    for (const l of LOANS) {
      const api_ = byId[ctx.loans[l.no]];
      const fg = api_.figures;
      const got = [l.no, api_.installmentAmount, api_.netDue, fg.collected, fg.remaining, fg.paidCount, fg.dueToDate, fg.late, fg.requiredThisMonth,
        fg.amountThisMonth, fg.paidThisMonth, fg.firstUnpaid, fg.displayStatus];
      const expected = row(l, day, grace);
      expected.forEach((cell, i) => eq(got[i], cell, `loan ${l.no} ${TABLE_COLUMNS[i]} (API vs mirror)`));
      if (literalToday) TABLE_3_2[l.no - 1].forEach((cell, i) => eq(got[i], cell, `loan ${l.no} ${TABLE_COLUMNS[i]} (API vs literal §3.2)`));
      lines.push(`| ${got.join(' | ')} |`);
    }
    log(`fin11 1: today ${day}, g ${grace}; API = mirror${literalToday ? ' = the literal §3.2 table' : ' (the literal table is for 2026-10-04)'}`);
    log(`| # | N | O | S | T | Q | V | W | X | Y | Z | AA | status |\n${lines.join('\n')}`);
  });

  await s.proof(8, 'Grace 5 (or k+1 when the due day is 5 days back) → 0 changes the statuses exactly as the formula says (the 10 loans = the mirror at g=0); a loan dated from the run date, its first installment due 2-4 days ago, reads V 0 / W 0 / Regular at that grace and V 1 / W 1 / Late at grace 0 (literals); restored', async () => {
    const was = (await api('GET', '/api/finance/loans/settings', fm));
    // KXF-3 (F7): the flip is proved on a loan seeded from the RUN date, so the expected figures are literals that hold on
    // any day (the §3.2 loans flip on different loans on different days - that part stays a mirror comparison). Executed
    // one month before (today − k): its first installment fell due k days ago, k ≥ 2 stepped up until the day is ≤ 28
    // (no EDATE clamp) - so k is 2..5. A loan is late once due + grace ≤ today, so the «Regular» grace must be above k:
    // grace 5, or k + 1 on the days k reaches 5 (the 2nd after a 31-day month - this proof used to fail there).
    let k = 2;
    while (Number(dayOffset(-k).slice(8, 10)) > 28) k += 1;
    const due = dayOffset(-k);
    const regularGrace = Math.max(5, k + 1);
    const [dy, dm] = [Number(due.slice(0, 4)), Number(due.slice(5, 7))];
    const executed = `${dm === 1 ? dy - 1 : dy}-${String(dm === 1 ? 12 : dm - 1).padStart(2, '0')}-${due.slice(8, 10)}`;
    const center = (await api('POST', '/api/finance/loans/centers', fm, { nameAr: `KPROOF-مركز F7 ${f.tag}` })).id;
    const village = (await api('POST', '/api/finance/loans/villages', fm, { centerId: center, nameAr: `KPROOF-قرية F7 ${f.tag}` })).id;
    const project = (await api('POST', '/api/finance/loans/projects', fm, { nameAr: `KPROOF-مشروع F7 ${f.tag}` })).id;
    const prod = await product(f, fm, { name: 'F7 بتاريخ التشغيل', amount: 1200, rate: 0, months: 12 });
    const b = await borrower(f, acc, { center, village, name: 'مستفيد F7' });
    const dated = await registerLoan(acc, { borrowerId: b.id, productId: prod, projectId: project, registrationDate: executed, executionDateOverride: executed });
    // Its own loan-fund account, so proof 11's §3.2 account totals are not touched.
    const ownAccount = await loanAccount(f, fm, { label: 'خزينة F7', fund: 2000, date: executed });
    const payout = await api('POST', `/api/finance/loans/${dated}/payout`, acc, { accountId: ownAccount, date: executed, method: null, reference: null }, [201]);
    await approve(fm, payout.transactionId);
    const datedFigures = async () => (await api('GET', `/api/finance/loans?search=${encodeURIComponent(`مستفيد F7 ${f.tag}`)}`, fm)).find((x) => x.id === dated).figures;
    await api('PUT', '/api/finance/loans/settings', fm, { daysToExecution: was.daysToExecution, lateGraceDays: regularGrace }, [204]);
    const g5 = await datedFigures();
    log(`fin11 8 F7: executed ${executed}, first due ${due} (${k} days ago); grace ${regularGrace} → V ${g5.dueToDate}, W ${g5.late}, ${g5.displayStatus}`);
    eq([g5.dueToDate, g5.late, g5.displayStatus].join(' | '), '0 | 0 | Regular', `the dated loan at grace ${regularGrace}`);
    await api('PUT', '/api/finance/loans/settings', fm, { daysToExecution: was.daysToExecution, lateGraceDays: 0 }, [204]);
    try {
      const g0 = await datedFigures();
      log(`fin11 8 F7: grace 0 → V ${g0.dueToDate}, W ${g0.late}, ${g0.displayStatus}`);
      eq([g0.dueToDate, g0.late, g0.displayStatus].join(' | '), '1 | 1 | Late', 'the dated loan at grace 0');
      const all = await api('GET', `/api/finance/loans?search=${encodeURIComponent(f.tag)}`, fm);
      const byId = Object.fromEntries(all.map((x) => [x.id, x]));
      const changed = [];
      for (const l of LOANS) {
        const fg = byId[ctx.loans[l.no]].figures;
        const exp0 = row(l, day, 0);
        const exp5 = row(l, day, 5);
        eq(fg.late, exp0[7], `loan ${l.no} W at g=0`);
        eq(fg.dueToDate, exp0[6], `loan ${l.no} V at g=0`);
        eq(fg.displayStatus, exp0[12], `loan ${l.no} status at g=0`);
        if (exp0[12] !== exp5[12] || exp0[7] !== exp5[7]) changed.push(`loan ${l.no}: V ${exp5[6]}→${exp0[6]}, W ${exp5[7]}→${exp0[7]}, ${exp5[12]}→${exp0[12]}`);
      }
      // Which §3.2 loan flips depends on the day (loan 3 on 2026-10-04/05) - logged, not asserted (F7).
      log(`fin11 8: g=0 changes among the §3.2 loans today: ${changed.join('; ') || 'none'}`);
    } finally {
      await api('PUT', '/api/finance/loans/settings', fm, { daysToExecution: was.daysToExecution, lateGraceDays: was.lateGraceDays }, [204]);
    }
  });

  await s.proof(9, 'Dashboard with center إبشواي → 4 borrowers / 16,200 collected (the prototype figures); command count recorded', async () => {
    const d = await api('GET', `/api/finance/loans/dashboard?centerId=${ctx.centers['إبشواي']}`, fm);
    log(`fin11 9: overall ${JSON.stringify(d.overall)}; month ${JSON.stringify(d.month)}; statuses ${JSON.stringify(d.statusCounts)}`);
    eq(d.overall.borrowers, 4, 'borrowers');
    eq(d.overall.collected, 16200, 'collected');
    eq(d.byCenter.length, 1, 'one center block');
    const counts = [];
    for (let i = 0; i < 3; i += 1) {
      const before = apiLogCount('Executed DbCommand');
      await api('GET', `/api/finance/loans/dashboard?centerId=${ctx.centers['إبشواي']}`, fm);
      counts.push(apiLogCount('Executed DbCommand') - before);
    }
    log(`  command count per dashboard call (auth/session baseline included): ${counts.join(', ')} → min ${Math.min(...counts)}`);
    ctx.dashboardCommands = Math.min(...counts);
  });

  await s.proof(11, 'R9 fund summary for the §3.2 account (2025-09-01 → today): opening + donations + collections − payouts = closing = Σ ledger; grants delta 9,000', async () => {
    const r = await api('GET', `/api/finance/loans/fund-summary?from=2025-09-01&to=${day}&accountId=${ctx.account}`, fm);
    log(`fin11 11: ${JSON.stringify({ opening: r.openingCash, donations: r.donations, collections: r.collections, payouts: r.payouts, other: [r.otherIncome, r.otherExpenses, r.transfersAndAdjustments, r.reversals], closing: r.closingCash, grants: r.grants })}`);
    eq(r.openingCash + r.donations + r.collections - r.payouts, r.closingCash, 'opening + donations + collections − payouts = closing');
    for (const k of ['otherIncome', 'otherExpenses', 'transfersAndAdjustments', 'reversals']) eq(r[k], 0, k);
    const ledger = Number(sql1(`select coalesce(sum("Amount"),0) from fin."MoneyLedger" where "AccountId"='${ctx.account}' and "Date" <= '${day}'`));
    log(`  psql: Σ MoneyLedger(account) ≤ ${day} = ${ledger}`);
    eq(r.closingCash, ledger, 'closing = Σ ledger');
    eq(r.donations, 300000, 'donations');
    eq(r.collections, 49450, 'collections (Σ S of the 10 loans)');
    eq(r.payouts, 140000, 'payouts (5 × 12,000 + 3 × 20,000 + 2 × 10,000)');
    const delta = grantsOf() - ctx.grantsBefore;
    log(`  grants: fund-wide ${r.grants}; this run's delta ${delta}`);
    eq(delta, 9000, 'grants delta (T1 ×5 × 1,200 + T2 ×3 × 1,000 + T3 ×2 × 0)');
  });

  // ---------------- collections ----------------
  await s.proof(2, '1,200 on a 900 installment → NeedsReview «المبلغ يختلف عن القسط» + coverage «القسط 5 كاملًا و 300 من القسط 6»; the review clears it', async () => {
    const loan = ctx.loans[1];
    const pv = await api('GET', `/api/finance/loans/${loan}/collections/preview?amount=1200&date=${day}`, acc);
    log(`fin11 2: preview ${JSON.stringify({ scheduled: pv.scheduledInstallment, next: pv.nextInstallmentNo, sentence: pv.sentence, left: pv.installmentsLeftAfter, after: pv.remainingAfter, check: pv.check })}`);
    ok(pv.sentence.includes('القسط 5 كاملًا و 300 من القسط 6'), 'coverage sentence');
    eq(pv.check, 'AmountDiffers', 'check');
    const r = await api('POST', `/api/finance/loans/${loan}/collections`, acc, { date: day, amount: 1200, accountId: ctx.account, method: null, notes: 'KPROOF' }, [201]);
    eq(r.needsReview, true, 'needsReview');
    eq(sql1(`select "NeedsReview" || ' ' || "NeedsReviewReason" from fin."FinancialTransactions" where "Id"='${r.transactionId}'`), 'true المبلغ يختلف عن القسط', 'psql flag');
    await api('POST', `/api/finance/loans/collections/${r.transactionId}/review`, fm, undefined, [204]);
    eq(sql1(`select "NeedsReview" from fin."FinancialTransactions" where "Id"='${r.transactionId}'`), 'f', 'cleared');
    await api('POST', `/api/finance/transactions/${r.transactionId}/cancel`, fm, { reason: 'KPROOF' }, [204]);
  });

  await s.proof(3, 'An amount above the remaining → 409 Loan.Overpaid with the remaining in detail', async () => {
    const body = await expectError('POST', `/api/finance/loans/${ctx.loans[1]}/collections`, acc, { date: day, amount: 7200.01, accountId: ctx.account, method: null, notes: null }, 409, 'Loan.Overpaid');
    ok(String(body.detail).includes('7200.00'), `detail names the remaining (${body.detail})`);
  });

  await s.proof(4, 'Pending 900 + a new 9,000 on T = 9,500 → 409 Loan.Overpaid (the pending one counted: 8,600 left)', async () => {
    const loan = ctx.loans[3];
    eq(loanRow(loan).collected, 9500, 'loan 3 S = 9,500 (T = 9,500)');
    const pending = (await api('POST', `/api/finance/loans/${loan}/collections`, acc, { date: day, amount: 900, accountId: ctx.account, method: null, notes: null }, [201])).transactionId;
    const body = await expectError('POST', `/api/finance/loans/${loan}/collections`, acc, { date: day, amount: 9000, accountId: ctx.account, method: null, notes: null }, 409, 'Loan.Overpaid');
    ok(String(body.detail).includes('8600.00'), `detail = 9,500 − 900 (${body.detail})`);
    await api('POST', `/api/finance/transactions/${pending}/cancel`, fm, { reason: 'KPROOF' }, [204]);
  });

  // ---------------- a second account for the money-moving proofs (the §3.2 account stays as R9 measured it) ----------------
  await s.proof(5, 'R4: two pending collections that together exceed T, approved concurrently → exactly one 200, one 409 Loan.Overpaid; CHECKs + checks 0; 0 deadlocks', async () => {
    ctx.account2 = await loanAccount(f, fm, { label: 'خزينة R4', fund: 100000 });
    const p = await product(f, fm, { name: 'R4 12000', amount: 12000, rate: 0.1, months: 12 });
    const st = (await api('GET', `/api/finance/loans/lookups/villages`, fm)).find((v) => v.centerId === ctx.centers['طامية']);
    const b = await borrower(f, acc, { center: ctx.centers['طامية'], village: st.id, name: 'R4' });
    const proj = (await api('GET', '/api/finance/loans/lookups/projects', fm))[0].id;
    const loan = await registerLoan(acc, { borrowerId: b.id, productId: p, projectId: proj });
    const po = await api('POST', `/api/finance/loans/${loan}/payout`, acc, { accountId: ctx.account2, date: null, method: null, reference: null }, [201]);
    await approve(fm, po.transactionId);
    // T = 10,800. Try a create race first (two creates of 6,000 at once); if they serialise, clone the pending row (R4).
    let ids = [];
    const forceClone = process.env.KPROOF_FORCE_R4_CLONE === '1'; // exercises the R4 fixture path on demand
    if (forceClone) ids = [(await api('POST', `/api/finance/loans/${loan}/collections`, acc, { date: day, amount: 6000, accountId: ctx.account2, method: null, notes: 'KPROOF R4' }, [201])).transactionId];
    for (let attempt = 1; !forceClone && attempt <= 5 && ids.length < 2; attempt += 1) {
      const rs = await Promise.all([1, 2].map(() => request('POST', `/api/finance/loans/${loan}/collections`, { token: acc, body: { date: day, amount: 6000, accountId: ctx.account2, method: null, notes: 'KPROOF R4' } })));
      ids = [...ids, ...rs.filter((r) => r.status === 201).map((r) => r.data.transactionId)];
      log(`  create race attempt ${attempt}: ${rs.map((r) => r.status).join(', ')}`);
      if (ids.length >= 2) break;
    }
    if (ids.length < 2) {
      // R4 test-only fixture (the RV N2 poison-row class): a second pending collection cloned in psql from the first.
      const clone = sqlScript(`
DO $clone$
DECLARE cols text; vals text; newid uuid := gen_random_uuid(); n bigint := nextval('fin.inc_number_seq');
BEGIN
  SELECT string_agg(format('%I', column_name), ',' ORDER BY ordinal_position),
         string_agg(CASE column_name WHEN 'Id' THEN quote_literal(newid) || '::uuid' WHEN 'Number' THEN quote_literal('INC_' || lpad(n::text, 6, '0'))
                    ELSE format('%I', column_name) END, ',' ORDER BY ordinal_position)
    INTO cols, vals
    FROM information_schema.columns WHERE table_schema = 'fin' AND table_name = 'FinancialTransactions';
  EXECUTE format('INSERT INTO fin."FinancialTransactions" (%s) SELECT %s FROM fin."FinancialTransactions" WHERE "Id" = %L', cols, vals, '${ids[0]}');
END $clone$;
SELECT "Id" FROM fin."FinancialTransactions" WHERE "LoanId" = '${loan}' AND "Status" = 2 AND "Id" <> '${ids[0]}';`);
      ids.push(clone.split('\n').pop().trim());
      log(`  the creates serialised → R4 fixture: cloned pending collection ${ids[1]} (test-only, psql)`);
    }
    const deadlocks = apiLogCount('40P01');
    const rs = await Promise.all(ids.slice(0, 2).map((id) => request('POST', `/api/finance/transactions/${id}/approve`, { token: fm })));
    const statuses = rs.map((r) => `${r.status} ${r.data?.title ?? ''}`.trim());
    log(`fin11 5: concurrent approvals → ${statuses.join(' | ')}; detail «${rs.find((r) => r.status === 409)?.data?.detail ?? ''}»`);
    eq(rs.filter((r) => r.status === 200).length, 1, 'exactly one 200');
    eq(rs.filter((r) => r.status === 409 && r.data?.title === 'Loan.Overpaid').length, 1, 'exactly one 409 Loan.Overpaid');
    eq(apiLogCount('40P01') - deadlocks, 0, '40P01 in the API log');
    eq(sql1(`select count(*) from fin."LoanInstallments" where "LoanId"='${loan}' and ("PaidAmount" < 0 or "PaidAmount" > "Amount")`), '0', 'installment CHECK holds');
    eq(Number(sql1(`select "CollectedAmount" from fin."Loans" where "Id"='${loan}'`)), 6000, 'collected = the one approved');
    assertLoanConsistent('fin11 5');
    const leftover = ids.find((id, i) => rs[i].status === 409);
    await api('POST', `/api/finance/transactions/${leftover}/cancel`, fm, { reason: 'KPROOF R4 leftover' }, [204]);
    eq(sql1(`select "Status" from fin."FinancialTransactions" where "Id"='${leftover}'`), '5', 'leftover cancelled through the API');
    ctx.r4 = { loan, product: p, borrower: b, project: proj };
  });

  await s.proof(6, 'Reverse a collection on a Paid loan → Active again, installments restored', async () => {
    const { loan } = ctx.r4;
    const last = await collect(acc, fm, loan, ctx.account2, 4800);
    eq(loanRow(loan).status, LOAN.Paid, 'Paid at T = 0');
    const rev = await reverse(fm, last);
    await approve(fm, rev);
    const row6 = loanRow(loan);
    const paid = sql(`select "SeqNo" || ':' || "PaidAmount" from fin."LoanInstallments" where "LoanId"='${loan}' order by "SeqNo"`).split('\n');
    log(`fin11 6: after the reversal status ${row6.status}, collected ${row6.collected}; installments ${paid.join(' ')}`);
    eq(row6.status, LOAN.Active, 'Active');
    eq(row6.collected, 6000, 'collected back to 6,000');
    eq(sql1(`select count(*) from fin."LoanAllocations" where "TransactionId"='${last}' and not "IsReversed"`), '0', 'its allocations reversed');
    assertLoanConsistent('fin11 6');
  });

  await s.proof(7, 'Reversing the payout with live collections → 409 Loan.HasCollections (at create, and at approval of a reversal created earlier - it stays Pending)', async () => {
    const { loan } = ctx.r4;
    const payout = sql1(`select "PayoutTransactionId" from fin."Loans" where "Id"='${loan}'`);
    await expectError('POST', `/api/finance/transactions/${payout}/reverse`, fm, { reason: 'KPROOF' }, 409, 'Loan.HasCollections');
    // a payout reversal created BEFORE any collection, then a collection approved, then the reversal approved
    const b2 = await borrower(f, acc, { center: ctx.centers['طامية'], village: (await api('GET', '/api/finance/loans/lookups/villages', fm)).find((v) => v.centerId === ctx.centers['طامية']).id, name: 'R7' });
    const loan2 = await registerLoan(acc, { borrowerId: b2.id, productId: ctx.r4.product, projectId: ctx.r4.project });
    const po = await api('POST', `/api/finance/loans/${loan2}/payout`, acc, { accountId: ctx.account2, date: null, method: null, reference: null }, [201]);
    await approve(fm, po.transactionId);
    const rev = await reverse(fm, po.transactionId);
    await collect(acc, fm, loan2, ctx.account2, 900);
    await expectError('POST', `/api/finance/transactions/${rev}/approve`, fm, undefined, 409, 'Loan.HasCollections');
    eq(sql1(`select "Status" from fin."FinancialTransactions" where "Id"='${rev}'`), '2', 'the reversal stays PendingApproval');
    await api('POST', `/api/finance/transactions/${rev}/cancel`, fm, { reason: 'KPROOF' }, [204]);
    assertLoanConsistent('fin11 7');
  });

  await s.proof(10, 'Loans officer: without FundAccess → 404 on a loan; with it → 200; POST /transactions/{id}/approve → 403', async () => {
    const officer = fin.users.loansofficer;
    const loan = ctx.loans[2];
    await setFundAccess(admin, FUND.loan(), officer.id, false);
    await expectError('GET', `/api/finance/loans/${loan}`, fin.tokens.loansofficer, undefined, 404, 'Loan.NotFound');
    await setFundAccess(admin, FUND.loan(), officer.id, true);
    const d = await api('GET', `/api/finance/loans/${loan}`, fin.tokens.loansofficer);
    eq(d.loan.id, loan, '200 with FundAccess');
    const anyDoc = sql1(`select "Id" from fin."FinancialTransactions" where "LoanId"='${loan}' limit 1`);
    await expectError('POST', `/api/finance/transactions/${anyDoc}/approve`, fin.tokens.loansofficer, undefined, 403);
  });

  await s.proof(12, 'Statement and borrower: schedule states, payments in collection order with their check, contacts; a borrower with no loan is «بدون تمويل»; CSV export', async () => {
    const loan = ctx.loans[3];
    await api('POST', `/api/finance/loans/${loan}/contacts`, acc, { reason: 'DueThisMonth', outcome: 'Promised', followUpOn: day, note: 'KPROOF' }, [201]);
    const st = await api('GET', `/api/finance/loans/${loan}/statement`, acc);
    log(`fin11 12: schedule ${st.schedule.length}, payments ${st.payments.length} (indexes ${st.payments.map((p) => p.index).join(',')}), contacts ${st.contacts.length}`);
    eq(st.schedule.length, 20, 'schedule');
    eq(st.payments.filter((p) => p.documentStatus === 'Approved').length, 10, 'approved payments');
    eq(st.contacts.length, 1, 'contacts');
    await expectError('PUT', `/api/finance/loans/${loan}`, acc, { projectId: st.loan.projectId, registrationDate: st.loan.registrationDate, executionDateOverride: null, guarantor: null, notes: null }, 409, 'Loan.InvalidTransition');
    const lone = await borrower(f, acc, { center: ctx.centers['طامية'], village: (await api('GET', '/api/finance/loans/lookups/villages', fm)).find((v) => v.centerId === ctx.centers['طامية']).id, name: 'بدون' });
    eq((await api('GET', `/api/finance/borrowers/${lone.id}`, acc)).status, 'NoFunding', 'NoFunding');
    const csv = await request('GET', `/api/finance/loans?search=${encodeURIComponent(f.tag)}&format=csv`, { token: fm });
    eq(csv.status, 200, 'CSV export');
    ok(String(csv.data).includes('رقم القرض') && String(csv.data).includes('متأخر'), 'CSV has Arabic headers and labels');
    await expectError('GET', `/api/finance/loans?format=csv`, fin.tokens.loansofficer, undefined, 403, 'Report.ExportNotPermitted');
  });

  return s.results;
}
