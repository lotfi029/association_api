// RV5 (API review): Finance reconciliation - FIN-F1, F2, F3, F4, F5. One case per finding: the bug refused or corrected, and
// the legitimate path still working. Fresh KPROOF accounts per run; the strict maker-checker setting is put back.

import { api, dayOffset, eq, log, ok, sql, sql1, suite, today } from './lib.mjs';
import {
  approve, assertConsistent, balanceOf, createAccount, expectError, expense, financeFixture, FUND, reverse, setSetting, submit,
} from './finlib.mjs';
import { refreshTokens } from './rvlib.mjs';

export default async function rv5(f) {
  const s = suite('rv5');
  const { admin } = await refreshTokens(f); // the fixture tokens are past their 15-minute life by now
  const fin = await financeFixture(f, { scoped: true });
  const acc = fin.tokens.accountant;
  const fm = fin.tokens.financemanager;
  const GEN = FUND.general();
  let n = 0;
  const R = '/api/finance/reconciliations';
  const bank = (opening, date = dayOffset(-10), fundId = GEN) =>
    createAccount(fm, { nameAr: `KPROOF-RV5 بنك ${f.tag}-${++n}`, type: 'Bank', fundId, opening, date, bankName: 'KPROOF Bank', accountNumber: `RV5-${f.tag}-${n}` });
  const cashBox = (opening, date = dayOffset(-10), fundId = GEN) => createAccount(fm, { nameAr: `KPROOF-RV5 خزينة ${f.tag}-${++n}`, fundId, opening, date });
  const create = async (token, accountId, kind, asOfDate) => (await api('POST', R, token, { accountId, kind, asOfDate, notes: `KPROOF RV5 ${f.tag}` }, [201])).id;

  await s.proof(1, 'FIN-F1 two bank reconciliations in a row: the second shows no stale difference', async () => {
    const b = await bank(1000);
    const r1 = await create(acc, b, 'BankStatement', dayOffset(-3));
    await api('PUT', `${R}/${r1}/statement-balance`, acc, { statementBalance: 900 }, [204]);
    await api('POST', `${R}/${r1}/submit`, acc, { reason: 'KPROOF RV5: رسوم بنكية' }, [204]);
    const a1 = await api('POST', `${R}/${r1}/approve`, fm, undefined, [200]);
    ok(a1.adjustmentTransactionId, 'the first reconciliation posted an adjustment');
    eq(balanceOf(b), 900, 'balance after the adjustment');
    eq(sql1(`select count(*) from fin."ReconciliationItems" i join fin."MoneyLedger" l on l."Id"=i."LedgerEntryId"
      where i."ReconciliationId"='${r1}' and l."TransactionId"='${a1.adjustmentTransactionId}'`), 1, 'the adjustment row is cleared by the reconciliation that made it');
    const r2 = await create(acc, b, 'BankStatement', dayOffset(-1));
    eq((await api('GET', `${R}/${r2}/candidates`, acc)).length, 0, 'the adjustment is not offered as a candidate');
    await api('PUT', `${R}/${r2}/statement-balance`, acc, { statementBalance: 900 }, [204]);
    const d = await api('GET', `${R}/${r2}`, acc);
    log(`  second: system ${d.previewSystemBalance}, outstanding in ${d.previewOutstandingIn}, out ${d.previewOutstandingOut}, difference ${d.previewDifference}`);
    eq(d.previewOutstandingOut, 0, 'no stale outstanding');
    eq(d.previewDifference, 0, 'no stale difference');
    await api('POST', `${R}/${r2}/submit`, acc, { reason: null }, [204]);
    const a2 = await api('POST', `${R}/${r2}/approve`, fm, undefined, [200]);
    ok(a2.adjustmentTransactionId === null, 'no second adjustment');
    eq(balanceOf(b), 900, 'the books did not drift');
    assertConsistent('after the two bank reconciliations');
  });

  const updateBody = (accountId, opening, openingDate) => {
    const row = sql1(`select "NameAr", "FundId" from fin."FinancialAccounts" where "Id"='${accountId}'`).split(' | ');
    return { nameAr: row[0], fundId: row[1], bankName: null, bankBranch: null, accountNumber: null, iban: null, custodianEmployeeId: null, openingBalance: opening, openingDate, notes: 'KPROOF RV5' };
  };

  await s.proof(2, 'FIN-F2 an opening-balance edit after an approved reconciliation gets 409; without one it still works', async () => {
    const box = await cashBox(1000);
    const r = await create(acc, box, 'CashCount', dayOffset(-2));
    await api('PUT', `${R}/${r}/cash-count`, acc, { lines: [{ denomination: 200, count: 5 }] }, [204]);
    await api('POST', `${R}/${r}/submit`, acc, { reason: null }, [204]);
    const a = await api('POST', `${R}/${r}/approve`, fm, undefined, [200]);
    ok(a.adjustmentTransactionId === null, 'counted = system, no adjustment (hasMovements stays false)');
    await expectError('PUT', `/api/finance/accounts/${box}`, fm, updateBody(box, 1500, dayOffset(-10)), 409, 'Finance.PeriodReconciled');
    eq(balanceOf(box), 1000, 'balance unchanged');
    const fresh = await cashBox(1000);
    await api('PUT', `/api/finance/accounts/${fresh}`, fm, updateBody(fresh, 1500, dayOffset(-10)), [204]);
    eq(balanceOf(fresh), 1500, 'an unreconciled account still takes the edit');
    assertConsistent('after the opening edits');
  });

  await s.proof(3, 'FIN-F3 strict maker-checker blocks the preparer even when someone else submitted; off by default', async () => {
    const box = await cashBox(100);
    const r = await create(fm, box, 'CashCount', dayOffset(-2)); // fm prepares (and can approve)
    await api('PUT', `${R}/${r}/cash-count`, fm, { lines: [{ denomination: 100, count: 1 }] }, [204]);
    await api('POST', `${R}/${r}/submit`, acc, { reason: null }, [204]); // the accountant submits
    await setSetting(admin, 'Finance.RequireDifferentApprover', 'true');
    try {
      await expectError('POST', `${R}/${r}/approve`, fm, undefined, 409, 'Reconciliation.SelfApproval');
    } finally {
      await setSetting(admin, 'Finance.RequireDifferentApprover', 'false');
    }
    eq(sql1(`select "Value" from fin."Settings" where "Key"='Finance.RequireDifferentApprover'`), 'false', 'setting restored');
    await api('POST', `${R}/${r}/approve`, fm, undefined, [200]); // setting off (default): allowed, as before
  });

  await s.proof(4, 'FIN-F4 the kitchen report shows a reversed kitchen expense as reversed', async () => {
    const KIT = FUND.kitchen();
    const box = await cashBox(500, dayOffset(-10), KIT);
    const from = dayOffset(-5);
    const to = today();
    const q = `/api/finance/reports/kitchen?from=${from}&to=${to}&kitchenId=${f.ids.kitchen}&seasonId=${f.ids.season}`;
    const before = await api('GET', q, fm);
    const e = await expense(acc, { accountId: box, amount: 70, date: dayOffset(-2), category: 'KITCHEN-PURCH', kitchenId: f.ids.kitchen, seasonId: f.ids.season });
    await submit(acc, e);
    await approve(fm, e);
    const rev = await reverse(acc, e, 'KPROOF RV5: خطأ');
    await approve(fm, rev);
    const after = await api('GET', q, fm);
    log(`  expense ${before.expense} -> ${after.expense}, reversed ${before.expenseReversed} -> ${after.expenseReversed}`);
    eq(after.expense - before.expense, 70, 'gross expense still counts the original (= fund statement)');
    eq(after.expenseReversed - before.expenseReversed, 70, 'the reversal is reported');
    assertConsistent('after the kitchen reversal');
  });

  await s.proof(5, 'FIN-F5 a document whose account changed fund cannot be approved (409); approved once the funds match', async () => {
    const box = await cashBox(300);
    const e = await expense(acc, { accountId: box, amount: 20, date: dayOffset(-1) });
    await submit(acc, e);
    // The race FIN-F5 closes: the account's fund changed while the draft existed. UpdateAccount now refuses that (the
    // draft references the account, under the account lock), so the interleaving is simulated on a KPROOF row.
    const kit = FUND.kitchen();
    sql(`update fin."FinancialAccounts" set "FundId"='${kit}' where "Id"='${box}'`);
    try {
      await expectError('POST', `/api/finance/transactions/${e}/approve`, fm, undefined, 409, 'Finance.AccountFundChanged');
    } finally {
      sql(`update fin."FinancialAccounts" set "FundId"='${GEN}' where "Id"='${box}'`);
    }
    await api('POST', `/api/finance/transactions/${e}/approve`, fm, undefined, [200]); // the fund matches again
    assertConsistent('after the fund re-check');
  });

  return s.results;
}
