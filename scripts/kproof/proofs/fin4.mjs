// FINANCE F4 (docs/FINANCE-EXEC-PLAN.md §6): transfers (all four kinds, inter-fund) and their reversal. R1 (no partial post
// when the source is short and the destination's id sorts first) and R10 (A→B and B→A approved concurrently: both 200 and
// zero 40P01 in the API log). Non-admin users; the kitchen accountant gets a per-user Transactions.Approve grant here so it
// is a Kitchen-fund-only APPROVER for the "both funds in scope" proof (logged in again after the grant, N2).
// Every money proof ends with fin_balance_check.sql.
import { api, eq, log, ok, request, sql, sql1, suite, today, userToken } from './lib.mjs';
import {
  apiLogCount, approve, assertBalanced, balanceOf, concurrently, createAccount, expectError, expense, financeFixture, FUND, grantPermission,
  income, ledgerRows, reverse, submit, txn,
} from './finlib.mjs';

export default async function fin4(f) {
  const s = suite('fin4');
  const { admin } = f.tokens;
  const fin = await financeFixture(f, { scoped: true });
  const acc = fin.tokens.accountant;
  const fm = fin.tokens.financemanager;
  await grantPermission(admin, fin.users.kitchenaccountant, 'Finance.Transactions.Approve');
  const kacc = await userToken(admin, fin.users.kitchenaccountant);
  const GEN = FUND.general();
  const KIT = FUND.kitchen();
  let n = 0;
  const account = (fundId = GEN, type = 'Cash') => createAccount(fm, { nameAr: `KPROOF-F4 ${f.tag}-${++n}`, fundId, type });
  const fund = async (accountId, amount, token = acc) => {
    const i = await income(token, { accountId, amount });
    await submit(token, i);
    await approve(fm, i);
    return i;
  };
  const transfer = async (token, fromAccountId, toAccountId, amount, expected = [201]) =>
    (await api('POST', '/api/finance/transfers', token, { date: today(), amount, fromAccountId, toAccountId, paymentMethod: null, reference: null, notes: 'KPROOF' }, expected))?.id;

  await s.proof(1, 'All four kinds (Cash→Bank, Bank→Cash, Bank→Bank, Cash→Cash): TRF_, TransferOut + TransferIn, balances move exactly', async () => {
    const cash1 = await account(GEN, 'Cash');
    const cash2 = await account(GEN, 'Cash');
    const bank1 = await account(GEN, 'Bank');
    const bank2 = await account(GEN, 'Bank');
    await fund(cash1, 1000);
    const legs = [[cash1, bank1, 400], [bank1, cash2, 100], [bank1, bank2, 150], [cash2, cash1, 60]];
    for (const [from, to, amount] of legs) {
      const t = await transfer(acc, from, to, amount);
      await submit(acc, t);
      await approve(fm, t);
      eq(sql(`select "EntryType" || ' ' || "Amount" from fin."MoneyLedger" where "TransactionId" = '${t}' order by "EntryType"`), `4 -${amount}.00\n5 ${amount}.00`, 'TransferOut + TransferIn');
    }
    const d = await txn(acc, (await api('GET', `/api/finance/transactions?type=Transfer&accountId=${bank2}`, acc)).items[0].id);
    ok(/^TRF_\d{6}$/.test(d.number) && d.isInterFund === false && d.categoryId === null, 'numbered, same fund, no category');
    eq([balanceOf(cash1), balanceOf(bank1), balanceOf(cash2), balanceOf(bank2)].join(','), '660,150,40,150', 'balances');
    log(`fin4 1: cash1 660, bank1 150, cash2 40, bank2 150`);
    assertBalanced('fin4 1');
  });

  await s.proof(2, 'Transfers are never income or expense (FR-21): the Income/Expense ledger totals of an account count only incomes and expenses', async () => {
    const a = await account();
    const b = await account();
    await fund(a, 500);
    const e = await expense(acc, { accountId: a, amount: 70 });
    await submit(acc, e);
    await approve(fm, e);
    const t = await transfer(acc, a, b, 200);
    await submit(acc, t);
    await approve(fm, t);
    const byType = sql(`select "EntryType" || ':' || sum("Amount") from fin."MoneyLedger" where "AccountId" = '${a}' group by "EntryType" order by 1`);
    log(`fin4 2: account ${a} ledger by type: ${byType.replace(/\n/g, ' ')}`);
    eq(byType, '2:500.00\n3:-70.00\n4:-200.00', 'Income 500, Expense -70, TransferOut -200');
    eq(sql1(`select coalesce(sum("Amount"), 0) from fin."MoneyLedger" where "AccountId" = '${a}' and "EntryType" in (2, 3)`), '430.00', 'income − expense excludes the transfer');
    eq(balanceOf(a), 230, 'balance still counts it');
    eq(sql1(`select count(*) from fin."MoneyLedger" where "TransactionId" = '${t}' and "CategoryId" is not null`), '0', 'no category on a transfer');
    assertBalanced('fin4 2');
  });

  await s.proof(3, 'A transfer to the same account: 400 Finance.SameAccount; a draft transfer can be edited, not to the same account', async () => {
    const a = await account();
    const b = await account();
    await expectError('POST', '/api/finance/transfers', acc, { date: today(), amount: 1, fromAccountId: a, toAccountId: a, paymentMethod: null, reference: null, notes: null }, 400, 'Finance.SameAccount');
    const t = await transfer(acc, a, b, 5);
    const edit = { date: today(), amount: 6, accountId: null, categoryId: null, paymentMethod: null, sourceSupplierId: null, sourceText: null,
      payeeSupplierId: null, payeeBeneficiaryId: null, payeeText: null, reference: null, notes: null, kitchenId: null, seasonId: null };
    await api('PUT', `/api/finance/transactions/${t}`, acc, { ...edit, fromAccountId: b, toAccountId: a }, [204]);
    eq(sql1(`select "FromAccountId" || ' ' || "Amount" from fin."FinancialTransactions" where "Id" = '${t}'`), `${b} 6.00`, 'edited');
    await expectError('PUT', `/api/finance/transactions/${t}`, acc, { ...edit, fromAccountId: b, toAccountId: b }, 400, 'Finance.SameAccount');
  });

  await s.proof(4, 'R1: A→B with A short and B.Id < A.Id → 409 InsufficientBalance; B unchanged; no partial post', async () => {
    let a = await account();
    let b = await account();
    if (sql1(`select '${b}'::uuid < '${a}'::uuid`) !== 't') [a, b] = [b, a]; // B's id must sort first (its credit would run first in id order)
    eq(sql1(`select '${b}'::uuid < '${a}'::uuid`), 't', 'B.Id < A.Id');
    await fund(a, 60);
    const i40 = await fund(a, 40);
    await fund(b, 5);
    const t = await transfer(acc, a, b, 100);
    await submit(acc, t); // 100 ≤ 100 − 0
    const rev = await reverse(acc, i40); // R3 path: lowers A to 60 after the submit
    await approve(fm, rev);
    eq(balanceOf(a), 60, 'A is now short');
    await expectError('POST', `/api/finance/transactions/${t}/approve`, fm, undefined, 409, 'Finance.InsufficientBalance');
    eq(balanceOf(b), 5, 'B unchanged');
    eq(balanceOf(a), 60, 'A unchanged');
    eq(ledgerRows(t), 0, 'no ledger row');
    eq(sql1(`select "Status" from fin."FinancialTransactions" where "Id" = '${t}'`), '2', 'still pending');
    assertBalanced('fin4 4');
  });

  await s.proof(5, 'R10: A→B and B→A approved concurrently (5 pairs) → every approval 200, zero 40P01 in the API log', async () => {
    const before = apiLogCount('40P01');
    const c = await account();
    const d = await account();
    await fund(c, 500);
    await fund(d, 500);
    const pairs = [];
    for (let k = 0; k < 5; k++) {
      const t1 = await transfer(acc, c, d, 10);
      const t2 = await transfer(acc, d, c, 10);
      await submit(acc, t1);
      await submit(acc, t2);
      pairs.push([t1, t2]);
    }
    const statuses = [];
    for (const [t1, t2] of pairs) {
      const [r1, r2] = await concurrently(
        () => request('POST', `/api/finance/transactions/${t1}/approve`, { token: fm }),
        () => request('POST', `/api/finance/transactions/${t2}/approve`, { token: fm }));
      statuses.push(r1.status, r2.status);
    }
    const after = apiLogCount('40P01');
    log(`fin4 5: statuses ${statuses.join(',')}; 40P01 in the API log: ${before} before, ${after} after`);
    ok(statuses.every((x) => x === 200), 'every approval 200');
    eq(after - before, 0, 'no deadlock');
    eq([balanceOf(c), balanceOf(d)].join(','), '500,500', 'balances back where they started');
    assertBalanced('fin4 5');
  });

  await s.proof(6, 'Transfer reversal restores both balances exactly; twice 409; a reversal of it 409; reversing a spent transfer 409', async () => {
    const a = await account();
    const b = await account();
    await fund(a, 300);
    const t = await transfer(acc, a, b, 120);
    await submit(acc, t);
    await approve(fm, t);
    const rev = await reverse(acc, t);
    await expectError('POST', `/api/finance/transactions/${t}/reverse`, acc, { reason: 'again' }, 409, 'Finance.AlreadyReversed');
    await approve(fm, rev);
    eq([balanceOf(a), balanceOf(b)].join(','), '300,0', 'restored');
    eq(sql(`select "EntryType" || ' ' || "Amount" from fin."MoneyLedger" where "TransactionId" = '${rev}' order by "Amount"`), '9 -120.00\n8 120.00', 'ReversalOut on B, ReversalIn on A');
    await expectError('POST', `/api/finance/transactions/${rev}/reverse`, acc, { reason: 'x' }, 409, 'Finance.CannotReverseReversal');
    await expectError('POST', `/api/finance/transactions/${t}/reverse`, acc, { reason: 'third' }, 409, 'Finance.AlreadyReversed');

    const t2 = await transfer(acc, a, b, 100);
    await submit(acc, t2);
    await approve(fm, t2);
    const spend = await expense(acc, { accountId: b, amount: 100 });
    await submit(acc, spend);
    await approve(fm, spend);
    const rev2 = await reverse(acc, t2);
    await expectError('POST', `/api/finance/transactions/${rev2}/approve`, fm, undefined, 409, 'Finance.InsufficientBalance');
    eq([balanceOf(a), balanceOf(b)].join(','), '200,0', 'nothing posted');
    assertBalanced('fin4 6');
  });

  await s.proof(7, 'Inter-fund transfer (General → Kitchen): flagged, visible from the Kitchen side; a Kitchen-only approver gets 404; a Kitchen→Kitchen one it approves', async () => {
    const g = await account(GEN);
    const k1 = await account(KIT);
    const k2 = await account(KIT);
    await fund(g, 1000);
    const t = await transfer(fm, g, k1, 400);
    const d = await txn(fm, t);
    ok(d.isInterFund && d.fundId === GEN && d.toFundId === KIT, 'inter-fund, source General, destination Kitchen');
    await submit(fm, t);
    const seen = await api('GET', `/api/finance/transactions?type=Transfer&status=PendingApproval&size=200`, kacc);
    ok(seen.items.some((x) => x.id === t), 'the kitchen approver sees it (destination side)');
    await expectError('POST', `/api/finance/transactions/${t}/approve`, kacc, undefined, 404, 'Finance.TransactionNotFound');
    await approve(fm, t);
    eq(balanceOf(k1), 400, 'the kitchen cash box got the money');
    const inside = await transfer(kacc, k1, k2, 150);
    await submit(kacc, inside);
    await approve(kacc, inside); // O3 default: its creator holds Approve and both funds are in its scope
    eq([balanceOf(k1), balanceOf(k2)].join(','), '250,150', 'Kitchen → Kitchen approved by the kitchen approver');
    assertBalanced('fin4 7');
  });

  return s.results;
}
