// RVP1 («عكس» in one step, ticket 148): POST /api/finance/transactions/{id}/reverse with `post: true` makes the reversal and posts
// it in one transaction, or changes nothing; GET /api/finance/transactions/{id} says in `reverseBlocked` why «عكس» would refuse.
// Each run makes its own KPROOF data.
//
//   0  setup: a General and a Kitchen cash account; a person who may reverse but not post
//   1  one step: an income, an expense, a transfer and a count difference - posted, dated today, the balances back
//   2  a starting balance is no document (its ledger row names none), so it has nothing to reverse
//   3  a second reversal and a reversal of a reversal are refused, with and without `post`, by the reason `reverseBlocked` gives
//   4  a loan payout is refused while a collection stands; then the collection and the payout, each in one step; the same for a
//      loan that never had a collection
//   5  a collection of a written-off loan is refused
//   6  refused at the posting (the income was spent; the account is closed): no Draft, nothing marked, and it works later
//   7  without Transactions.Submit `post` is 403 and makes nothing; without `post` (or with false) a Draft as before, which `post`
//      then refuses and its own submit posts; no reason is 400
//   8  two one-step reversals at once: one reversal, the other 409, the money moves once
//   9  an expense made from a need: a refused posting leaves the need as it was; the one step moves it to «معكوس»
//  10  reverseBlocked is null on a Draft and on a cancelled document
//  11  a transfer seen from one fund only: the read and the command refuse alike and name nothing
// Every money proof ends with the balance and party checks (and the loan check for 4 and 5): 0 rows each.
import { API_URL } from '../../lib/ams-client.mjs';
import { api, eq, familyBody, familyHead, ok, request, sql1, suite, today, dayOffset, userToken, waitFor } from './lib.mjs';
import {
  assertLoanConsistent, balanceOf, categoryId, concurrently, createAccount, expectError, expense, financeFixture, FUND, grantPermission, income,
  ledgerRows, reverse, submit, txn, fundOf, feedNeeds, fundTransfer,
} from './finlib.mjs';
import { borrower, collect, LOAN, loanAccount, loanRow, payout, product, registerLoan, setup } from './loanlib.mjs';
import { assertParty } from './pty.mjs';
import { newUser } from './rvlib.mjs';

const T = '/api/finance/transactions';
const ARABIC = /[\u0600-\u06FF]/;
const APPLIANCES = '0f1c0205-0000-7000-8000-000003000000'; // a need category root that is not health data (nwf)

export default async function rvp1(f) {
  const s = suite('rvp1');
  const { admin } = f.tokens;
  const { tag } = f;
  const note = `KPROOF-RVP1 ${tag}`;
  const fin = await financeFixture(f, { scoped: true });
  const fm = fin.tokens.financemanager;
  const ka = fin.tokens.kitchenaccountant;
  const GEN = FUND.general();
  const KIT = FUND.kitchen();
  const ctx = {};

  const reversalsOf = (id) => Number(sql1(`select count(*) from fin."FinancialTransactions" where "ReversesTransactionId" = '${id}'`));
  const markedBy = (id) => sql1(`select coalesce("ReversedByTransactionId"::text, '') from fin."FinancialTransactions" where "Id" = '${id}'`);
  const blockOf = async (id, token = admin) => (await txn(token, id)).reverseBlocked;
  /** The document can't be reversed: the read says `code`, and the command answers the same code and sentence, with and without
   * `post`, and makes nothing. */
  const refused = async (id, code, what) => {
    const block = await blockOf(id);
    eq(block?.code, code, `${what}: reverseBlocked`);
    ok(ARABIC.test(block.message), `${what}: an Arabic reason (${block.message})`);
    const before = reversalsOf(id);
    for (const post of [true, undefined]) {
      const body = await expectError('POST', `${T}/${id}/reverse`, admin, { reason: note, post }, 409, code);
      eq(body.detail, block.message, `${what}: the same sentence (post: ${post})`);
    }
    eq(reversalsOf(id), before, `${what}: no new reversal`);
  };
  /** Reverses a posted document in one step and checks both sides of it (`cancelled` = its cancelled Draft reversals). Returns
   * the reversal's id. */
  const reversed = async (id, what, cancelled = 0) => {
    eq(await blockOf(id), null, `${what}: nothing blocks it`);
    const reversal = (await api('POST', `${T}/${id}/reverse`, admin, { reason: note, post: true }, [201])).id;
    const r = await txn(admin, reversal);
    eq([r.type, r.status, r.date, r.reversesTransactionId, r.reversalReason].join(' | '),
      ['Reversal', 'Approved', today(), id, note].join(' | '), `${what}: the reversal`);
    ok(ledgerRows(reversal) > 0, `${what}: its ledger rows`);
    eq((await txn(admin, id)).reversedByTransactionId, reversal, `${what}: the original names it`);
    eq(reversalsOf(id), cancelled + 1, `${what}: one new reversal`);
    return reversal;
  };
  const postedIncome = async (accountId, amount) => {
    const id = await income(admin, { accountId, amount, notes: note });
    await submit(admin, id);
    return id;
  };
  const transfer = async (amount) => {
    const { id } = await api('POST', '/api/finance/transfers', admin, {
      date: today(), amount, fundId: GEN, fromAccountId: ctx.cash, toAccountId: ctx.kitchenCash, paymentMethod: null, reference: null, notes: note }, [201]);
    await submit(admin, id);
    return id;
  };
  const setActive = (accountId, isActive) => api('POST', `/api/finance/accounts/${accountId}/status`, admin, { isActive });

  await s.proof(0, 'setup: a General and a Kitchen cash account; a person who may reverse but not post', async () => {
    ctx.cash = await createAccount(fm, { nameAr: `KPROOF-RVP1 خزينة ${tag}`, fundId: GEN, opening: 1000 });
    ctx.kitchenCash = await createAccount(fm, { nameAr: `KPROOF-RVP1 خزينة المطبخ ${tag}`, fundId: KIT, opening: 1000 });
    const half = await newUser(admin, 'rvp1half');
    for (const p of ['Finance.Transactions.View', 'Finance.Transactions.Reverse', 'Finance.Funds.AllFunds']) await grantPermission(admin, half, p);
    ctx.half = await userToken(admin, half);
  });

  await s.proof(1, 'one step: an income, an expense, a transfer and a count difference are reversed and posted; the balances are back', async () => {
    const both = () => `${balanceOf(ctx.cash)} ${balanceOf(ctx.kitchenCash)}`;
    ctx.income = await postedIncome(ctx.cash, 40);
    const spent = await expense(admin, { accountId: ctx.cash, amount: 15, notes: note });
    await submit(admin, spent);
    const moved = await transfer(25);
    eq(both(), '1000 1025', 'the three are posted');
    ctx.incomeReversal = await reversed(ctx.income, 'income');
    await reversed(spent, 'expense');
    await reversed(moved, 'transfer');
    eq(both(), '1000 1000', 'both balances are back');

    // A count that finds 100 of 120: the reconciliation posts its own difference. The account is used for nothing else.
    const counted = await createAccount(fm, { nameAr: `KPROOF-RVP1 جرد ${tag}`, fundId: GEN, opening: 120, date: dayOffset(-2) });
    const R = '/api/finance/reconciliations';
    const r = (await api('POST', R, fm, { accountId: counted, kind: 'CashCount', asOfDate: dayOffset(-1), notes: note })).id;
    await api('PUT', `${R}/${r}/cash-count`, fm, { lines: [{ denomination: 100, count: 1 }] }, [204]);
    await api('POST', `${R}/${r}/submit`, fm, { reason: note }, [200, 204]);
    eq(balanceOf(counted), 100, 'the difference is posted');
    const difference = sql1(`select "Id" from fin."FinancialTransactions" where "ReconciliationId" = '${r}'`);
    eq((await txn(admin, difference)).type, 'Adjustment', 'a count difference');
    await reversed(difference, 'count difference');
    eq(balanceOf(counted), 120, 'the difference is undone');
    assertParty('rvp1 1');
  });

  await s.proof(2, 'a starting balance is no document: its ledger row names none, so there is nothing to reverse', async () => {
    // LedgerEntryType.Opening = 1
    eq(sql1(`select count(*) || ' ' || count("TransactionId") || ' ' || sum("Amount")::int from fin."MoneyLedger"
      where "AccountId" = '${ctx.cash}' and "EntryType" = 1`), '1 0 1000', 'one row of 1000, no document');
  });

  await s.proof(3, 'a second reversal and a reversal of a reversal are refused, by the reason the read gives', async () => {
    await refused(ctx.income, 'Finance.AlreadyReversed', 'a reversed income');
    await refused(ctx.incomeReversal, 'Finance.CannotReverseReversal', 'a reversal');
    assertParty('rvp1 3');
  });

  await s.proof(4, 'a loan payout is refused while a collection stands; then the collection and the payout, each in one step', async () => {
    ctx.loanCash = await loanAccount(f, admin, { label: 'خزينة RVP1', fund: 3000 });
    const at = await setup(f, admin, 'RVP1');
    const productId = await product(f, admin, { name: 'قرض RVP1', amount: 1000, rate: 0, months: 10 });
    ctx.newLoan = async (name) => {
      const loan = await registerLoan(admin, { borrowerId: (await borrower(f, admin, { ...at, name })).id, productId, projectId: at.project });
      return { loan, paid: await payout(admin, admin, loan, ctx.loanCash) };
    };
    // Two loans: the reversed collection of the first leaves allocations that still name its installments.
    const { loan, paid } = await ctx.newLoan('مقترض RVP1');
    const { loan: unpaid, paid: paidOut } = await ctx.newLoan('مقترض RVP1 بلا سداد');
    const allocations = () => sql1(`select count(*) || ' ' || count(*) filter (where a."IsReversed") || ' ' || count(i."Id")
      from fin."LoanAllocations" a left join fin."LoanInstallments" i on i."Id" = a."InstallmentId" where a."LoanId" = '${loan}'`);
    const cancelled = async (id, what) => {
      eq(loanRow(id).status, LOAN.Cancelled, `${what}: the loan is cancelled`);
      eq(sql1(`select count(*) || ' ' || sum("PaidAmount")::int from fin."LoanInstallments" where "LoanId" = '${id}'`), '10 0',
        `${what}: its installments stay, unpaid`);
      eq((await api('GET', `/api/finance/loans/${id}`, admin)).schedule.length, 0, `${what}: the read shows no schedule`);
    };
    const collected = await collect(admin, admin, loan, ctx.loanCash, 100);
    await refused(paid, 'Loan.HasCollections', 'a payout with a collection');
    eq(loanRow(loan).status, LOAN.Active, 'the loan did not change');
    await reversed(collected, 'collection');
    eq(loanRow(loan).collected, 0, 'nothing is collected any more');
    eq(allocations(), '1 1 1', 'its one allocation is reversed');
    await reversed(paid, 'payout after its collection was reversed');
    await cancelled(loan, 'the collected loan');
    eq(allocations(), '1 1 1', 'the allocation is kept, with its installment');
    eq(balanceOf(ctx.loanCash), 2000, 'only the second loan is still out');
    await reversed(paidOut, 'payout with no collection');
    await cancelled(unpaid, 'the loan with no collection');
    eq(balanceOf(ctx.loanCash), 3000, 'all the money is back');
    assertLoanConsistent('rvp1 4');
    assertParty('rvp1 4');
  });

  await s.proof(5, 'a collection of a written-off loan is refused', async () => {
    const { loan } = await ctx.newLoan('مقترض معفى RVP1');
    const collected = await collect(admin, admin, loan, ctx.loanCash, 100);
    const form = new FormData();
    form.append('reason', note);
    const res = await fetch(`${API_URL}/api/finance/loans/${loan}/write-off`, { method: 'POST', headers: { Authorization: `Bearer ${admin}` }, body: form });
    eq(res.status, 201, 'the write-off');
    // Until the one-step write-off (association_docs#140) it is a Draft entry that has to be posted.
    if (loanRow(loan).status !== LOAN.WrittenOff) await api('POST', `/api/finance/entries/${(await res.json()).id}/submit`, admin, undefined, [204]);
    eq(loanRow(loan).status, LOAN.WrittenOff, 'written off');
    await refused(collected, 'Loan.ReverseWriteOffFirst', 'its collection');
    assertLoanConsistent('rvp1 5');
    assertParty('rvp1 5');
  });

  await s.proof(6, 'refused at the posting: no Draft is left, nothing is marked, and the same call works once the cause is gone', async () => {
    const purse = await createAccount(fm, { nameAr: `KPROOF-RVP1 محفظة ${tag}`, fundId: GEN });
    const got = await postedIncome(purse, 100);
    const spent = await expense(admin, { accountId: purse, amount: 100, notes: note });
    await submit(admin, spent);
    const state = () => `${balanceOf(purse)} ${sql1(`select count(*) from fin."TransactionStatusHistory" where "TransactionId" = '${got}'`)}`;
    const refusedAtPosting = async (code) => {
      const before = state();
      await expectError('POST', `${T}/${got}/reverse`, admin, { reason: note, post: true }, 409, code);
      eq(reversalsOf(got), 0, `${code}: no reversal, not even a Draft`);
      eq(markedBy(got), '', `${code}: the income is not marked`);
      eq(state(), before, `${code}: the balance and the trail`);
      eq(await blockOf(got), null, `${code}: the document itself is not used up`);
    };
    await refusedAtPosting('Finance.InsufficientBalance');
    await setActive(purse, false); // also refused while a Draft names the account, so this shows again that none is left
    await refusedAtPosting('Finance.AccountInactive');
    await setActive(purse, true);
    await reversed(spent, 'the expense');
    await reversed(got, 'the income, its money back');
    eq(balanceOf(purse), 0, 'the purse is empty again');
    assertParty('rvp1 6');
  });

  await s.proof(7, 'post needs Transactions.Submit (403, nothing made); without post, or with false, a Draft as before; no reason is 400', async () => {
    const id = await postedIncome(ctx.cash, 30);
    const before = balanceOf(ctx.cash);
    await expectError('POST', `${T}/${id}/reverse`, ctx.half, { reason: note, post: true }, 403, 'Finance.SubmitRequired');
    await expectError('POST', `${T}/${id}/reverse`, f.tokens.hr, { reason: note, post: true }, 403, null); // no Transactions.Reverse
    await expectError('POST', `${T}/${id}/reverse`, admin, { reason: ' ', post: true }, 400, null);
    eq(reversalsOf(id), 0, 'nothing made');

    const draft = await reverse(ctx.half, id, note); // the body an old web sends: no `post`
    eq((await txn(admin, draft)).status, 'Draft', 'a Draft');
    eq(balanceOf(ctx.cash), before, 'no money moved');
    await refused(id, 'Finance.AlreadyReversed', 'a reversal already waits');
    await submit(admin, draft);
    eq(balanceOf(ctx.cash), before - 30, 'posted by its own submit');
    eq(markedBy(id), draft, 'and the original is marked');

    const other = await postedIncome(ctx.cash, 20);
    const said = (await api('POST', `${T}/${other}/reverse`, admin, { reason: note, post: false }, [201])).id;
    eq((await txn(admin, said)).status, 'Draft', 'post: false is a Draft');
    await api('POST', `${T}/${said}/cancel`, admin, { reason: note }, [204]);
    await reversed(other, 'its cancelled Draft blocks nothing', 1);
    assertParty('rvp1 7');
  });

  await s.proof(8, 'two one-step reversals at once: one reversal, the other is refused, the money moves once', async () => {
    for (let i = 0; i < 5; i += 1) {
      const id = await postedIncome(ctx.cash, 10);
      const before = balanceOf(ctx.cash);
      const call = () => request('POST', `${T}/${id}/reverse`, { token: admin, body: { reason: note, post: true } });
      const answers = await concurrently(call, call);
      eq(answers.map((a) => a.status).sort().join(' '), '201 409', 'the two answers');
      eq(answers.find((a) => a.status === 409).data.title, 'Finance.AlreadyReversed', 'the refusal');
      eq(reversalsOf(id), 1, 'one reversal');
      eq(balanceOf(ctx.cash), before - 10, 'the money moved once');
    }
    assertParty('rvp1 8');
  });

  await s.proof(9, 'an expense from a need: a refused posting leaves the need Completed; the one step reverses it', async () => {
    const purse = await createAccount(fm, { nameAr: `KPROOF-RVP1 احتياج ${tag}`, fundId: GEN, opening: 30 });
    const category = sql1(`select c."Id" from ben."NeedCategories" c join ben."NeedCategories" p on p."Id" = c."ParentId"
      where c."IsSelectable" and c."IsActive" and (p."Id" = '${APPLIANCES}' or p."ParentId" = '${APPLIANCES}') order by c."Id" limit 1`);
    const caseType = sql1(`select "Id" from ben."CaseTypes" where "IsActive" order by "Id" limit 1`);
    const name = `KPROOF-RVP1 أسرة ${tag}`;
    const family = (await api('POST', '/api/families', admin, familyBody({ fullNameAr: name, caseTypeIds: [caseType], head: familyHead(name) }), [201])).id;
    const need = (await api('POST', `/api/families/${family}/needs`, admin, {
      beneficiaryId: null, categoryId: category, kind: 'Finance', itemId: null, quantity: null, warehouseId: null, receiverName: null,
      receiverNationalId: null, receiverPhone: null, periodType: null, amount: 30, accountId: purse, expenseCategoryId: categoryId('NEED-AID'),
      description: null, priority: null, neededBy: null, notes: null }, [201])).id;
    await feedNeeds(admin);
    const press = await api('POST', '/api/finance/expenses/from-needs', admin, { needIds: [need] }, [200]);
    eq(press.made.length, 1, `one expense (refused: ${JSON.stringify(press.refused)})`);
    const paid = press.made[0].id;
    const status = () => sql1(`select "Status" from ben."Needs" where "Id" = '${need}'`); // 2 Completed, 4 Reversed
    const becomes = (want, label) => waitFor(() => status() === want, label);
    const events = () => sql1(`select count(*) from shared.outbox_messages where type like '%NeedDocumentReversed%' and content::text like '%${paid}%'`);
    await becomes('2', 'the need is Completed');
    eq(balanceOf(purse), 0, 'paid');

    await setActive(purse, false);
    await expectError('POST', `${T}/${paid}/reverse`, admin, { reason: note, post: true }, 409, 'Finance.AccountInactive');
    eq(`${reversalsOf(paid)} ${status()} ${events()}`, '0 2 0', 'no Draft, the need as it was, no event');
    await setActive(purse, true);
    await reversed(paid, 'the need expense');
    await becomes('4', 'the need is reversed');
    eq(events(), '1', 'by one event');
    eq(balanceOf(purse), 30, 'the money is back');
    assertParty('rvp1 9');
  });

  await s.proof(10, 'reverseBlocked is null on a document that is not posted', async () => {
    const id = await income(admin, { accountId: ctx.cash, amount: 5, notes: note });
    const draft = await txn(admin, id);
    eq(`${draft.status} ${'reverseBlocked' in draft} ${draft.reverseBlocked}`, 'Draft true null', 'a Draft');
    await api('POST', `${T}/${id}/cancel`, admin, { reason: note }, [204]);
    const cancelled = await txn(admin, id);
    eq(`${cancelled.status} ${cancelled.reverseBlocked}`, 'Cancelled null', 'a cancelled document');
    await expectError('POST', `${T}/${id}/reverse`, admin, { reason: note, post: true }, 409, 'Finance.InvalidTransition');
  });

  await s.proof(11, 'a transfer seen from one fund only: the read and the command refuse alike and name nothing', async () => {
    const id = await fundTransfer(admin, { fundId: GEN, toFundId: FUND.kitchen(), accountId: ctx.cash, amount: 5, notes: note });
    await submit(admin, id);
    const block = await blockOf(id, ka);
    eq(Object.keys(block ?? {}).sort().join(' '), 'code message', 'a code and a sentence only');
    eq(block.code, 'Finance.TransactionNotFound', 'the read');
    const body = await expectError('POST', `${T}/${id}/reverse`, ka, { reason: note, post: true }, 404, 'Finance.TransactionNotFound');
    eq(body.detail, block.message, 'the same sentence');
    eq(await blockOf(id), null, 'who sees both funds may reverse it');
    const general = await postedIncome(ctx.cash, 5);
    await expectError('GET', `${T}/${general}`, ka, undefined, 404, 'Finance.TransactionNotFound');
    await expectError('POST', `${T}/${general}/reverse`, ka, { reason: note, post: true }, 404, 'Finance.TransactionNotFound');
    eq(reversalsOf(id) + reversalsOf(general), 0, 'nothing made');
    assertParty('rvp1 11');
  });

  return s.results;
}
