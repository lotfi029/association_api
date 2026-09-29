// FINANCE F7 (docs/FINANCE-EXEC-PLAN.md §6): reconciliation (FR-38..40, D-FIN-18, O3, O7, O8, N3, N4, S1). A cash count
// with no difference (no adjustment) and with one (reason required; the approval posts a «فروق تسوية» adjustment and the
// balance equals the count); self-approval under both settings; a stale snapshot (409, return to draft, re-submit); a bank
// reconciliation with cleared items and outstanding rows; clearing a row twice (409) and again after a cancel; the period
// lock (a transaction dated on or before the date 409, its reversal dated today allowed, plus the adjustment reversal
// deferred from F4); one open reconciliation per account; N4; and the S1 race. Every money proof ends with both SQL checks.
// Non-admin users: kproof.accountant (prepares), kproof.financemanager (approves), kproof.kitchenaccountant (scope).
import { api, dayOffset, eq, log, ok, request, sql1, suite, today } from './lib.mjs';
import {
  apiLogCount, approve, assertConsistent, balanceOf, concurrently, createAccount, expectError, expense, financeFixture, FUND, income,
  reverse, setSetting, submit,
} from './finlib.mjs';

export default async function fin7(f) {
  const s = suite('fin7');
  const { admin } = f.tokens;
  const fin = await financeFixture(f, { scoped: true });
  const acc = fin.tokens.accountant;
  const fm = fin.tokens.financemanager;
  const kacc = fin.tokens.kitchenaccountant;
  const GEN = FUND.general();
  let n = 0;
  const cashBox = async (opening, date = dayOffset(-10)) =>
    createAccount(fm, { nameAr: `KPROOF-F7 خزينة ${f.tag}-${++n}`, fundId: GEN, opening, date });
  const bank = async (opening, date = dayOffset(-10)) =>
    createAccount(fm, { nameAr: `KPROOF-F7 بنك ${f.tag}-${++n}`, type: 'Bank', fundId: GEN, opening, date, bankName: 'KPROOF Bank', accountNumber: `KP-${f.tag}-${n}` });
  const R = '/api/finance/reconciliations';
  const create = async (token, accountId, kind, asOfDate, expected = [201]) =>
    (await api('POST', R, token, { accountId, kind, asOfDate, notes: `KPROOF ${f.tag}` }, expected))?.id;
  const count = (id, lines, token = acc, expected = [204]) =>
    api('PUT', `${R}/${id}/cash-count`, token, { lines: lines.map(([denomination, c]) => ({ denomination, count: c })) }, expected);
  const statement = (id, statementBalance) => api('PUT', `${R}/${id}/statement-balance`, acc, { statementBalance }, [204]);
  const clear = (id, ledgerEntryIds, expected = [204]) => api('PUT', `${R}/${id}/cleared-items`, acc, { ledgerEntryIds }, expected);
  const submitR = (id, reason = null, token = acc, expected = [204]) => api('POST', `${R}/${id}/submit`, token, { reason }, expected);
  const approveR = (id, token = fm, expected = [200]) => api('POST', `${R}/${id}/approve`, token, undefined, expected);
  const detail = (id) => api('GET', `${R}/${id}`, acc);
  const ledgerOf = (transactionId) => sql1(`select string_agg("EntryType" || ':' || "Amount", ',') from fin."MoneyLedger" where "TransactionId" = '${transactionId}'`);
  const approved = async (fn) => { const id = await fn(); await submit(acc, id); await approve(fm, id); return id; };

  let adjustmentId;
  let cashB;
  await s.proof(1, 'Cash count: difference 0 → Approved with no adjustment; difference −20 without a reason → 400, with one → adjustment «فروق تسوية», Balance = counted', async () => {
    const cashA = await cashBox(500);
    const r1 = await create(acc, cashA, 'CashCount', dayOffset(-1));
    await count(r1, [[200, 2], [50, 2]]);
    await submitR(r1);
    const a1 = await approveR(r1);
    log(`  approve ${JSON.stringify(a1)}`);
    ok(a1.difference === 0 && a1.adjustmentTransactionId === null, 'no adjustment for a zero difference');
    eq(sql1(`select "Status" from fin."Reconciliations" where "Id" = '${r1}'`), '3', 'Approved');

    cashB = await cashBox(500);
    const r2 = await create(acc, cashB, 'CashCount', dayOffset(-1));
    await count(r2, [[200, 2], [50, 1], [20, 1], [10, 1]]);
    const d = await detail(r2);
    log(`  preview: system ${d.previewSystemBalance}, counted ${d.countedBalance}, difference ${d.previewDifference}`);
    await expectError('POST', `${R}/${r2}/submit`, acc, { reason: null }, 400, 'Reconciliation.ReasonRequired');
    await submitR(r2, 'KPROOF: نقص عشرين جنيهًا');
    const a2 = await approveR(r2);
    adjustmentId = a2.adjustmentTransactionId;
    log(`  approve ${JSON.stringify(a2)}`);
    log(`  adjustment: ${sql1(`select t."Number" || ' | ' || t."Status" || ' | ' || t."Amount" || ' | sign ' || t."AdjustmentSign" || ' | ' || c."Code" || ' | ' || t."Date" from fin."FinancialTransactions" t join fin."TransactionCategories" c on c."Id" = t."CategoryId" where t."Id" = '${adjustmentId}'`)} ; ledger ${ledgerOf(adjustmentId)}`);
    eq(balanceOf(cashB), 480, 'Balance = counted');
    assertConsistent('after the cash counts');
  });

  await s.proof(2, 'O3 self-approval: the preparer approves own reconciliation - 200 by default, 409 Reconciliation.SelfApproval with the setting on', async () => {
    const box = await cashBox(100);
    const r1 = await create(fm, box, 'CashCount', dayOffset(-2));
    await count(r1, [[100, 1]], fm);
    await submitR(r1, null, fm);
    await setSetting(admin, 'Finance.RequireDifferentApprover', 'true');
    try {
      await expectError('POST', `${R}/${r1}/approve`, fm, undefined, 409, 'Reconciliation.SelfApproval');
    } finally {
      await setSetting(admin, 'Finance.RequireDifferentApprover', 'false');
    }
    await approveR(r1, fm);
    log('  own approval with the setting off -> 200');
  });

  await s.proof(3, 'O7 stale snapshot: an income dated before the as-of date approved after submit → approve 409 SnapshotChanged; return to draft, re-count, re-submit → 200', async () => {
    const box = await cashBox(300);
    const r = await create(acc, box, 'CashCount', dayOffset(-1));
    await count(r, [[100, 3]]);
    await submitR(r);
    await approved(() => income(acc, { accountId: box, amount: 50, date: dayOffset(-3) }));
    await expectError('POST', `${R}/${r}/approve`, fm, undefined, 409, 'Reconciliation.SnapshotChanged');
    eq(sql1(`select "Status" from fin."Reconciliations" where "Id" = '${r}'`), '2', 'still PendingApproval (the failed approve rolled back)');
    await api('POST', `${R}/${r}/return-to-draft`, acc, undefined, [204]);
    await count(r, [[100, 3], [50, 1]]);
    await submitR(r);
    await approveR(r);
    eq(balanceOf(box), 350, 'balance after the re-count');
  });

  let bankA;
  let incomeRow;
  let bankIncome;
  await s.proof(4, 'Bank statement: candidates, one cleared, the other outstanding; difference 0; a row cleared twice → 409; after a cancel it can be cleared again', async () => {
    bankA = await bank(1000);
    bankIncome = await approved(() => income(acc, { accountId: bankA, amount: 300, date: dayOffset(-8), method: 'BankTransfer' }));
    const bankExpense = await approved(() => expense(acc, { accountId: bankA, amount: 100, date: dayOffset(-6), method: 'BankTransfer' }));
    const r = await create(acc, bankA, 'BankStatement', dayOffset(-3));
    const candidates = await api('GET', `${R}/${r}/candidates`, acc);
    log(`  candidates: ${candidates.map((c) => `${c.transactionNumber} ${c.amount}`).join(', ')} (Opening excluded)`);
    eq(candidates.length, 2, 'two candidates');
    incomeRow = candidates.find((c) => c.transactionId === bankIncome).ledgerEntryId;
    const expenseRow = candidates.find((c) => c.transactionId === bankExpense).ledgerEntryId;
    await clear(r, [incomeRow]);
    await statement(r, 1300);
    const d = await detail(r);
    log(`  preview: system ${d.previewSystemBalance}, outstanding in ${d.previewOutstandingIn}, out ${d.previewOutstandingOut}, difference ${d.previewDifference}`);
    eq(d.previewDifference, 0, 'statement 1300 = 1200 − 0 + 100');
    await submitR(r);
    const a = await approveR(r);
    ok(a.adjustmentTransactionId === null, 'no adjustment');

    const r2 = await create(acc, bankA, 'BankStatement', dayOffset(-1));
    await expectError('PUT', `${R}/${r2}/cleared-items`, acc, { ledgerEntryIds: [incomeRow] }, 409, 'Reconciliation.ItemAlreadyCleared');
    log('  (the income row, cleared by the approved reconciliation, cleared a second time -> 409)');
    await expectError('POST', R, acc, { accountId: bankA, kind: 'BankStatement', asOfDate: today(), notes: null }, 409, 'Reconciliation.OpenExists');
    await clear(r2, [expenseRow]);
    const r3 = await create(acc, await bank(0), 'BankStatement', today());
    await expectError('PUT', `${R}/${r3}/cleared-items`, acc, { ledgerEntryIds: [expenseRow] }, 409, 'Reconciliation.ItemNotCandidate');
    await api('POST', `${R}/${r2}/cancel`, acc, { reason: 'KPROOF' }, [204]);
    eq(sql1(`select count(*) from fin."ReconciliationItems" where "ReconciliationId" = '${r2}'`), '0', 'O8: the cancelled reconciliation\'s items are deleted');
    const r4 = await create(acc, bankA, 'BankStatement', dayOffset(-1));
    await clear(r4, [expenseRow]);
    log('  the expense row cleared again after the cancel -> 204');
    // "cleared twice" as the PK sees it: r4 holds the row; a direct second clearing from another account's reconciliation is
    // a non-candidate (above), and a same-account second reconciliation cannot be open at the same time (OpenExists).
    const dup = await request('PUT', `${R}/${r4}/cleared-items`, { token: acc, body: { ledgerEntryIds: [expenseRow, expenseRow] } });
    eq(dup.status, 204, 'the same row twice in one request is one item');
    await api('POST', `${R}/${r4}/cancel`, acc, { reason: 'KPROOF' }, [204]);
    await api('POST', `${R}/${r3}/cancel`, acc, { reason: 'KPROOF' }, [204]);
  });

  await s.proof(5, 'A row an approved reconciliation cleared is no longer offered as a candidate', async () => {
    const r = await create(acc, bankA, 'BankStatement', dayOffset(-1));
    const candidates = await api('GET', `${R}/${r}/candidates`, acc);
    log(`  candidates now: ${candidates.map((c) => `${c.transactionNumber} ${c.amount}`).join(', ')}`);
    ok(!candidates.some((c) => c.ledgerEntryId === incomeRow), 'the approved-cleared row is not listed');
    await api('POST', `${R}/${r}/cancel`, acc, { reason: 'KPROOF' }, [204]);
  });

  await s.proof(6, 'Period lock (D-FIN-18): a transaction dated on or before the reconciled date → 409 Finance.PeriodReconciled; its reversal (today) 200; the adjustment\'s reversal 200 (F4 deferral)', async () => {
    const late = await expense(acc, { accountId: bankA, amount: 10, date: dayOffset(-4), method: 'BankTransfer' });
    await submit(acc, late);
    await expectError('POST', `/api/finance/transactions/${late}/approve`, fm, undefined, 409, 'Finance.PeriodReconciled');
    const rev = await reverse(acc, bankIncome);
    await approve(fm, rev);
    log(`  reversal of the -8 income, dated today: approved; ledger ${ledgerOf(rev)}`);
    const revAdj = await reverse(acc, adjustmentId);
    await approve(fm, revAdj);
    log(`  reversal of the reconciliation adjustment: approved; ledger ${ledgerOf(revAdj)}`);
    eq(balanceOf(cashB), 500, 'the adjustment reversed');
    await expectError('POST', `/api/finance/transactions/${adjustmentId}/reverse`, acc, { reason: 'twice' }, 409, 'Finance.AlreadyReversed');
    assertConsistent('after the period lock');
  });

  await s.proof(7, 'N4 and kinds: as-of tomorrow → 400; a cash count on a bank account → 409 KindMismatch; an as-of before the last approved one → 409; an unknown denomination → 400', async () => {
    const box = await cashBox(100);
    await expectError('POST', R, acc, { accountId: box, kind: 'CashCount', asOfDate: dayOffset(1), notes: null }, 400, 'Reconciliation.AsOfInFuture');
    await expectError('POST', R, acc, { accountId: bankA, kind: 'CashCount', asOfDate: today(), notes: null }, 409, 'Reconciliation.KindMismatch');
    await expectError('POST', R, acc, { accountId: bankA, kind: 'BankStatement', asOfDate: dayOffset(-5), notes: null }, 409, 'Reconciliation.BeforeLastReconciled');
    const r = await create(acc, box, 'CashCount', today());
    await expectError('PUT', `${R}/${r}/cash-count`, acc, { lines: [{ denomination: 3, count: 1 }] }, 400, 'Reconciliation.DenominationUnknown');
    await api('POST', `${R}/${r}/cancel`, acc, { reason: 'KPROOF' }, [204]);
  });

  await s.proof(8, 'Permissions and scope: the accountant cannot approve (403); the kitchen-only accountant gets 404 on a General reconciliation; the cook 403', async () => {
    const box = await cashBox(50);
    const r = await create(acc, box, 'CashCount', today());
    await count(r, [[50, 1]]);
    await submitR(r);
    eq((await request('POST', `${R}/${r}/approve`, { token: acc })).status, 403, 'accountant approve');
    await expectError('GET', `${R}/${r}`, kacc, undefined, 404, 'Reconciliation.NotFound');
    eq((await request('GET', R, { token: f.tokens.cook })).status, 403, 'cook list');
    const list = await api('GET', `${R}?accountId=${box}`, kacc);
    eq(list.totalCount, 0, 'kitchen-only accountant sees no General reconciliation');
    await approveR(r);
  });

  await s.proof(9, 'S1 race: a transaction dated before D and the reconciliation at D approved concurrently are never both 200', async () => {
    const results = [];
    for (let i = 0; i < 3; i++) {
      const box = await cashBox(1000);
      const e = await expense(acc, { accountId: box, amount: 100, date: dayOffset(-2) });
      await submit(acc, e);
      const r = await create(acc, box, 'CashCount', dayOffset(-1));
      await count(r, [[200, 5]]);
      await submitR(r);
      const before = apiLogCount('40P01');
      const [a, b] = await concurrently(
        () => request('POST', `/api/finance/transactions/${e}/approve`, { token: fm }),
        () => request('POST', `${R}/${r}/approve`, { token: fm }));
      const line = `txn ${a.status} ${a.data?.title ?? ''} ; reconciliation ${b.status} ${b.data?.title ?? ''} ; 40P01 +${apiLogCount('40P01') - before}`;
      log(`  ${line}`);
      results.push(line);
      ok(!(a.status === 200 && b.status === 200), 'never both 200');
      ok(a.status === 200 || b.status === 200, 'one of them wins');
      const expected = a.status === 200 ? 900 : 1000;
      eq(balanceOf(box), expected, 'balance matches the winner');
    }
    assertConsistent('after the S1 race');
  });

  return s.results;
}
