// association_docs#131 (stories 9 and 17, and the owner's follow-up): any fund but «صندوق الخير العام» stops at zero, with the
// documents that wait on it left as Drafts once the caller confirms; and a waiting document moves to another running fund, alone
// or with others.
//
//   0  setup: three funds with an account each
//   1  stopping with documents waiting: 409 with how many; confirmed, it stops, and nothing on it posts until it runs again
//   2  the kitchen's and the loans' funds stop too, at zero; a collection is refused meanwhile, and the loans' pages still read
//   3  one document moved: its account goes, its category only when it does not fit, everything else stays; it posts on the new fund
//   4  several: what must keep its fund, is posted, or is not there is left with its reason, and the rest move
//   5  all that wait on a stopped fund move in one press; the reason the stop left on a system Draft goes with it
//   6  who: the creator, a holder of Funds.Manage for any Draft, never outside the caller's funds; and the press itself is checked
//   7  a move and a post of the same Draft at once: one of the two, never half; two presses in opposite order never deadlock
//   8  a kitchen cost's Draft that was moved stays there when the cost is edited, and follows the line when the line itself moves
// Every step that posts ends with the balance, loan and party checks at 0 rows.
import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { api, dayOffset, eq, fail, ok, REPO, sql, sql1, suite, today, userToken, waitFor } from './lib.mjs';
import {
  apiLogCount, assertLoanConsistent, balanceOf, categoryId, createAccount, expectError, expense, financeFixture, FUND, income, ledgerRows,
  reverse, sqlScript, submit, txn,
} from './finlib.mjs';
import { borrower, loanAccount, product, registerLoan, setup } from './loanlib.mjs';
import { attempt, newUser } from './rvlib.mjs';

const T = '/api/finance/transactions';
const MOVE = `${T}/change-fund`;
const PARTY_CHECK = readFileSync(join(REPO, 'scripts', 'kproof', 'sql', 'fin_party_check.sql'), 'utf8');

export default async function cfd1(f) {
  const s = suite('cfd1');
  const { admin } = f.tokens;
  const { tag } = f;
  const fin = await financeFixture(f, { scoped: true, loans: true });
  const fm = fin.tokens.financemanager;
  const acc = fin.tokens.accountant;
  const general = FUND.general();
  const ctx = {};

  const checks = (label) => {
    assertLoanConsistent(label);
    eq(sqlScript(PARTY_CHECK), '', `${label}: fin_party_check.sql`);
  };
  const status = (fund, isActive, more = {}) => ['POST', `/api/finance/funds/${fund}/status`, fm, { isActive, ...more }];
  const fundOf = async (id) => (await api('GET', `/api/finance/funds/${id}`, fm));
  const move = (fundId, transactionIds, token = fm, expected = [200]) => api('POST', MOVE, token, { fundId, transactionIds }, expected);
  const why = (r) => Object.fromEntries(r.skipped.map((x) => [x.id, x.code]));
  const bill = (accountId, amount, more = {}) => expense(acc, { accountId, amount, notes: `KPROOF CFD ${tag}`, ...more });
  const newFund = async (letter) => (await api('POST', '/api/finance/funds', fm, { code: `CF${letter}${tag}`.slice(0, 20), nameAr: `KPROOF-صندوق CFD ${letter} ${tag}`, notes: null }, [201])).id;
  const cashOf = (label, fundId, opening = 0) => createAccount(fm, { nameAr: `KPROOF-خزينة CFD ${label} ${tag}`, fundId, opening, date: dayOffset(-20) });
  const transfer = async (fromAccountId, toAccountId, amount, token = fm) => (await api('POST', '/api/finance/transfers', token, {
    date: today(), amount, fromAccountId, toAccountId, paymentMethod: null, reference: null, notes: 'KPROOF' }, [201])).id;

  await s.proof(0, 'Setup: three funds with an account each, and one of the general fund', async () => {
    for (const x of ['A', 'B', 'C']) ctx[x] = await newFund(x);
    ctx.cashA = await cashOf('أ', ctx.A);
    ctx.cashB = await cashOf('ب', ctx.B, 1000);
    ctx.cashC = await cashOf('ج', ctx.C);
    ctx.cashG = await cashOf('عام', general, 1000);
  });

  await s.proof(1, 'Stopping with documents waiting: 409 with how many; confirmed it stops, and they post only after it runs again', async () => {
    const docs = [await income(acc, { accountId: ctx.cashA, amount: 5 }), await bill(ctx.cashA, 3), await transfer(ctx.cashB, ctx.cashA, 7)];
    const refused = await attempt(...status(ctx.A, false));
    const body = refused.data ?? {};
    eq(`${refused.status} ${body.title} ${body.waiting}`, '409 Finance.FundHasWaiting 3', 'how many wait');
    ok(body.detail.includes('3'), body.detail);
    eq((await fundOf(ctx.A)).isActive, true, 'still running');
    await api(...status(ctx.A, false, { confirmWaiting: true }), [204]);
    eq((await fundOf(ctx.A)).isActive, false, 'stopped');
    for (const id of docs) {
      eq((await txn(fm, id)).status, 'Draft', 'still a Draft');
      await expectError('POST', `${T}/${id}/submit`, fm, undefined, 409, 'Finance.FundInactive');
      eq(ledgerRows(id), 0, 'nothing posted');
    }
    await expectError('POST', '/api/finance/incomes', acc, { date: today(), amount: 1, accountId: ctx.cashA, categoryId: null, paymentMethod: null, sourceSupplierId: null, sourceText: null, reference: null, notes: null }, 409, 'Finance.FundInactive');
    await api(...status(ctx.A, true), [204]);
    for (const id of [docs[0], docs[2]]) await submit(fm, id);
    await expectError(...status(ctx.A, false, { confirmWaiting: true }), 409, 'Finance.FundNotEmpty'); // the confirmation covers the documents alone
    await submit(fm, docs[1]);
    eq(balanceOf(ctx.cashA), 9, '5 + 7 - 3');
    checks('cfd1 1');
  });

  await s.proof(2, 'The general fund never stops; the kitchen\'s and the loans\' do at zero, and run again', async () => {
    await expectError(...status(general, false, { confirmWaiting: true }), 409, 'Finance.SystemFund');
    const base = await setup(f, fm, 'CFD');
    const p = await product(f, fm, { name: 'CFD 100', amount: 100, rate: 0, months: 1 });
    const cash = await loanAccount(f, fm, { label: 'خزينة قروض CFD', fund: 500, date: dayOffset(-2) });
    const loan = await registerLoan(fm, { borrowerId: (await borrower(f, fm, { center: base.center, village: base.village, name: 'CFD' })).id, productId: p, projectId: base.project });
    await api('POST', `/api/finance/loans/${loan}/payout`, fm, { accountId: cash, date: null, method: null, reference: null }, [201]);
    ctx.base = { ...base, product: p, cash };
    for (const [name, fund] of [['loans', FUND.loan()], ['kitchen', FUND.kitchen()]]) {
      await expectErrorIfHeld(name, fund);
      const back = await drain(fund);
      eq((await fundOf(fund)).balance, 0, `${name}: at zero`);
      try {
        await api(...status(fund, false, { confirmWaiting: true }), [204]);
        eq((await fundOf(fund)).isActive, false, `${name}: stopped`);
        if (name === 'loans') {
          const collect = await attempt('POST', `/api/finance/loans/${loan}/collections`, fm, { date: today(), amount: 100, accountId: cash, method: null, notes: 'KPROOF' });
          eq(`${collect.status} ${collect.code}`, '409 Finance.FundInactive', `a collection on the stopped fund: ${JSON.stringify(collect.data)}`);
          for (const path of ['', '/dashboard', '/fund-summary', '/readiness', '/collections', `/${loan}`]) await api('GET', `/api/finance/loans${path}`, fm);
          eq((await api('GET', '/api/finance/loans/lookups/accounts', fm)).length, 0, 'no account to pay from');
        }
        for (const path of ['/api/finance/funds?includeInactive=true', '/api/finance/accounts', '/api/kitchen/production-lines']) await api('GET', path, admin);
      } finally {
        await api(...status(fund, true), [204]);
      }
      for (const [from, to, amount] of back) await submit(fm, await transfer(to, from, amount));
    }
    checks('cfd1 2');
  });

  async function expectErrorIfHeld(name, fund) {
    if ((await fundOf(fund)).balance !== 0) await expectError(...status(fund, false, { confirmWaiting: true }), 409, 'Finance.FundNotEmpty');
  }
  /** Moves the fund's money to B until the fund is at zero. Returns what was moved. */
  async function drain(fund) {
    const moved = [];
    let left = Number((await fundOf(fund)).balance);
    const accounts = sql(`select "Id" || ' ' || "Balance" from fin."FinancialAccounts" where "FundId" = '${fund}' and "IsActive" and "Balance" > 0 order by "Balance" desc`)
      .split('\n').filter(Boolean).map((l) => l.split(' '));
    for (const [id, balance] of accounts) {
      const amount = Math.min(left, Number(balance));
      if (left <= 0) break;
      const doc = await transfer(id, ctx.cashB, Math.round(amount * 100) / 100);
      const posted = await attempt('POST', `${T}/${doc}/submit`, fm);
      if (posted.status !== 204) { await api('POST', `${T}/${doc}/cancel`, fm, { reason: 'KPROOF' }, [204]); continue; }
      moved.push([id, ctx.cashB, Math.round(amount * 100) / 100]);
      left = Math.round((left - amount) * 100) / 100;
    }
    if (left !== 0) fail(`the fund still holds ${left}`);
    return moved;
  }

  await s.proof(3, 'One document moved: the account goes, the category only when it does not fit, the rest stays; it posts on the new fund', async () => {
    const id = (await api('POST', '/api/finance/expenses', acc, { date: today(), amount: 30, accountId: ctx.cashB, categoryId: categoryId('GENERAL-EXP'), paymentMethod: 'Cash',
      payeeSupplierId: null, payeeFamilyId: null, payeeText: 'KPROOF مورد', reference: 'R-1', notes: 'KPROOF' }, [201])).id;
    const before = await txn(fm, id);
    const r = await move(ctx.C, [id], acc);
    eq(`${r.moved} ${r.skipped.length}`, '1 0', 'moved');
    const after = await txn(fm, id);
    eq(`${after.status} ${after.fundId} ${after.accountId} ${after.categoryId} ${after.amount} ${after.payeeText} ${after.reference} ${after.date} ${after.createdBy}`,
      `Draft ${ctx.C} null ${before.categoryId} 30 KPROOF مورد R-1 ${before.date} ${before.createdBy}`, 'only the fund and the account changed');
    ok((await api('GET', `${T}/${id}/history`, fm)).length >= 2, 'the move is in its history');
    await expectError('POST', `${T}/${id}/submit`, fm, undefined, 409, 'Finance.AccountRequired');
    const source = ctx.cashC;
    await submit(fm, await income(fm, { accountId: source, amount: 50 }));
    await api('PUT', `${T}/${id}`, acc, { date: after.date, amount: 30, accountId: source, categoryId: after.categoryId, paymentMethod: 'Cash', payeeText: 'KPROOF مورد', reference: 'R-1', notes: after.notes }, [204]);
    await submit(fm, id);
    eq(balanceOf(source), 20, 'paid from the new fund');

    const donation = await income(acc, { accountId: ctx.base.cash, amount: 4, category: 'LOAN-DONATIONS' });
    eq((await move(general, [donation])).moved, 1, 'a donation to the loans moved to the general fund');
    eq((await txn(fm, donation)).categoryId, null, 'the loans\' own category does not fit it');
    checks('cfd1 3');
  });

  await s.proof(4, 'Several: each that must keep its fund, is posted, cancelled, already there or unknown is left with its reason; the rest move', async () => {
    const plain = [await bill(ctx.cashB, 1), await bill(ctx.cashB, 2), await income(acc, { accountId: ctx.cashB, amount: 3 })];
    const loan = await registerLoan(fm, { borrowerId: (await borrower(f, fm, { center: ctx.base.center, village: ctx.base.village, name: 'CFD 4' })).id, productId: ctx.base.product, projectId: ctx.base.project });
    const payout = (await api('POST', `/api/finance/loans/${loan}/payout`, fm, { accountId: ctx.base.cash, date: null, method: null, reference: null, asDraft: true }, [201])).transactionId;
    const inside = await transfer(ctx.cashB, ctx.cashC, 1);
    const entry = (await api('POST', '/api/finance/entries', fm, { template: 'OwedToUs', date: today(), amount: 40, fundId: ctx.B, fromPlace: null, toPlace: null, fromCategoryId: categoryId('DONATIONS'),
      toCategoryId: null, partySupplierId: null, partyText: `KPROOF CFD ${tag}`, relatedTransactionId: null, sourceEntryId: null, description: 'KPROOF', reason: null, reference: null }, [201])).id;
    await api('POST', `/api/finance/entries/${entry}/submit`, fm, undefined, [204]);
    const settles = (await api('POST', '/api/finance/incomes', fm, { date: today(), amount: 40, accountId: ctx.cashB, categoryId: null, paymentMethod: null, sourceSupplierId: null, sourceText: null, reference: null, notes: 'KPROOF', settlesEntryId: entry }, [201])).id;
    const sponsorship = await income(acc, { accountId: ctx.cashB, amount: 6 });
    // As the sponsorships' own handler makes it; the way there is not this proof's.
    sqlScript(`update fin."FinancialTransactions" set "SourceSponsorshipDocumentId" = gen_random_uuid(), "IsSystemGenerated" = true, "Source" = 4 where "Id" = '${sponsorship}';`);
    const posted = await income(fm, { accountId: ctx.cashB, amount: 8 });
    await submit(fm, posted);
    const undone = await reverse(fm, posted);
    const reversal = typeof undone === 'string' ? undone : undone.id;
    const cancelled = await bill(ctx.cashB, 9);
    await api('POST', `${T}/${cancelled}/cancel`, fm, { reason: 'KPROOF' }, [204]);
    const there = await bill(ctx.cashC, 1);
    const unknown = '00000000-0000-0000-0000-000000000001';
    const kept = { [payout]: 'Finance.FundFixedLoan', [inside]: 'Finance.FundFixedTransfer', [settles]: 'Finance.FundFixedSettlement', [sponsorship]: 'Finance.FundFixedSponsorship',
      [reversal]: 'Finance.FundFixedCorrection', [posted]: 'Finance.NotEditable', [cancelled]: 'Finance.NotEditable', [there]: 'Finance.FundUnchanged', [unknown]: 'Finance.TransactionNotFound' };
    const state = () => sql(`select "Id", "Status", "FundId", "AccountId", "FromAccountId", "CategoryId", "Amount" from fin."FinancialTransactions" where "Id" in (${Object.keys(kept).map((x) => `'${x}'`).join(',')}) order by 1`);
    const before = state();
    const r = await move(ctx.C, [...plain, ...Object.keys(kept), plain[0]]);
    eq(r.moved, 3, 'the plain ones moved, a repeated id once');
    const codes = why(r);
    for (const [id, code] of Object.entries(kept)) eq(codes[id], code, code);
    eq(Object.keys(codes).length, Object.keys(kept).length, 'one reason each');
    ok(r.skipped.every((x) => /[\u0600-\u06FF]/.test(x.detail) && (x.number || x.id === unknown)), 'each named, with an Arabic reason');
    eq(state(), before, 'what was left is as it was');
    for (const id of plain) eq((await txn(fm, id)).fundId, ctx.C, 'moved');
    checks('cfd1 4');
  });

  await s.proof(5, 'All that wait on a stopped fund move in one press; a system Draft loses the reason the stop left on it', async () => {
    const D = await newFund('D');
    const cash = await cashOf('د', D);
    const ids = [await income(acc, { accountId: cash, amount: 1 }), await income(fm, { accountId: cash, amount: 2 }), await income(fm, { accountId: cash, amount: 3 })];
    const other = await transfer(ctx.cashB, cash, 1);
    sqlScript(`update fin."FinancialTransactions" set "NeedsReview" = true, "NeedsReviewReason" = 'الصندوق غير نشط' where "Id" = '${ids[0]}';
      update fin."FinancialTransactions" set "NeedsReview" = true, "NeedsReviewReason" = 'سبب آخر؛ الصندوق غير نشط' where "Id" = '${ids[1]}';`);
    await api(...status(D, false, { confirmWaiting: true }), [204]);
    const r = await api('POST', MOVE, fm, { fundId: general, fromFundId: D }, [200]);
    eq(`${r.moved} ${JSON.stringify(why(r))}`, `3 ${JSON.stringify({ [other]: 'Finance.FundFixedTransfer' })}`, 'all but the transfer');
    eq((await fundOf(D)).waitingCount, 1, 'the transfer alone still waits there');
    const [a, b] = [await txn(fm, ids[0]), await txn(fm, ids[1])];
    eq(`${a.needsReview} ${a.needsReviewReason} | ${b.needsReview} ${b.needsReviewReason}`, 'false null | true سبب آخر', 'the reasons');
    await api('PUT', `${T}/${ids[1]}`, fm, { date: b.date, amount: 2, accountId: ctx.cashG, categoryId: b.categoryId, paymentMethod: null, sourceText: b.sourceText, notes: b.notes }, [204]);
    await submit(fm, ids[1]);
    eq(ledgerRows(ids[1]), 1, 'and it posts on the running fund');
    checks('cfd1 5');
  });

  await s.proof(6, 'Who may move it, and what the press itself must have', async () => {
    const mine = await bill(ctx.cashB, 1);
    const theirs = await expense(fm, { accountId: ctx.cashB, amount: 1 });
    const r = await move(ctx.C, [mine, theirs], acc);
    eq(`${r.moved} ${JSON.stringify(why(r))}`, `1 ${JSON.stringify({ [theirs]: 'Finance.NotCreator' })}`, 'the accountant: their own alone');
    eq((await move(ctx.B, [mine], fm)).moved, 1, 'a holder of Funds.Manage: another\'s too');

    const scoped = fin.tokens.kitchenaccountant;
    await expectError('POST', MOVE, scoped, { fundId: ctx.C, transactionIds: [mine] }, 404, 'Finance.FundNotFound');
    await expectError('POST', MOVE, scoped, { fundId: FUND.kitchen(), fromFundId: ctx.B }, 404, 'Finance.FundNotFound');
    const blind = await move(FUND.kitchen(), [mine], scoped);
    eq(`${blind.moved} ${blind.skipped[0].code} ${blind.skipped[0].number}`, '0 Finance.TransactionNotFound null', 'a document of a fund that is not theirs is not named');
    await expectError('POST', MOVE, f.tokens.cook, { fundId: ctx.C, transactionIds: [mine] }, 403);
    const reader = await newUser(admin, 'cfd1none');
    await expectError('POST', MOVE, await userToken(admin, reader), { fundId: ctx.C, transactionIds: [mine] }, 403);

    await expectError('POST', MOVE, fm, { fundId: ctx.C }, 400);
    await expectError('POST', MOVE, fm, { fundId: ctx.C, transactionIds: [] }, 400);
    await expectError('POST', MOVE, fm, { fundId: ctx.C, transactionIds: [mine], fromFundId: ctx.B }, 400);
    await expectError('POST', MOVE, fm, { fundId: ctx.C, transactionIds: Array.from({ length: 501 }, (_, i) => `00000000-0000-0000-0000-${String(i).padStart(12, '0')}`) }, 400);
    await expectError('POST', MOVE, fm, { fundId: '00000000-0000-0000-0000-000000000001', transactionIds: [mine] }, 404, 'Finance.FundNotFound');
    const E = await newFund('E');
    await api(...status(E, false), [204]);
    await expectError('POST', MOVE, fm, { fundId: E, transactionIds: [mine] }, 409, 'Finance.FundInactive');
    eq((await txn(fm, mine)).fundId, ctx.B, 'every refusal left it where it was');
  });

  await s.proof(7, 'A move and a post at once: one of the two; two presses over the same Drafts in opposite order never deadlock', async () => {
    const deadlocks = apiLogCount('40P01');
    const seen = { moved: 0, posted: 0 };
    for (let round = 0; round < 8; round++) {
      const id = await income(fm, { accountId: ctx.cashB, amount: 1 });
      const [m, p] = await Promise.all([attempt('POST', MOVE, fm, { fundId: ctx.C, transactionIds: [id] }), attempt('POST', `${T}/${id}/submit`, fm)]);
      const d = await txn(fm, id);
      if (p.status === 204) {
        eq(`${d.status} ${d.fundId} ${d.accountId} ${ledgerRows(id)}`, `Approved ${ctx.B} ${ctx.cashB} 1`, 'posted where it was');
        eq(m.data.moved, 0, 'and not moved');
        seen.posted++;
      } else {
        eq(`${p.status} ${p.code} ${d.status} ${d.fundId} ${d.accountId} ${ledgerRows(id)}`, `409 Finance.AccountRequired Draft ${ctx.C} null 0`, 'moved, and not posted');
        seen.moved++;
      }
    }
    const ids = [];
    for (let i = 0; i < 12; i++) ids.push(await income(fm, { accountId: ctx.cashB, amount: 1 }));
    const rounds = await Promise.all([[ctx.C, ids], [general, [...ids].reverse()], [ctx.B, ids], [ctx.C, [...ids].reverse()]].map(([fund, list]) => attempt('POST', MOVE, fm, { fundId: fund, transactionIds: list })));
    eq(rounds.map((x) => x.status).join(), '200,200,200,200', 'every press answers');
    eq(new Set(sql(`select "FundId" from fin."FinancialTransactions" where "Id" in (${ids.map((x) => `'${x}'`).join(',')})`).split('\n')).size, 1, 'the last press has them all');
    eq(apiLogCount('40P01') - deadlocks, 0, 'no 40P01 in the API log');
    ok(seen.moved + seen.posted === 8, JSON.stringify(seen));
    checks('cfd1 7');
  });

  await s.proof(8, 'A kitchen cost: its Draft moves; editing the cost keeps the chosen fund; moving the production line takes the Draft along', async () => {
    const made = await api('POST', '/api/inventory/warehouses', admin, { code: null, nameAr: `KPROOF-CFD مخزن مطبخ ${tag}`, warehouseType: 'Main', categoryId: '0193a000-0000-7000-8000-00000000c001',
      address: null, notes: 'KPROOF', fundId: ctx.B });
    const warehouse = made.id ?? made;
    await api('POST', '/api/kitchen/warehouses', admin, { warehouseId: warehouse, makeDefault: false });
    const meal = (await api('POST', '/api/kitchen/meals', admin, { nameAr: `KPROOF-CFD وجبة ${tag}`, categoryId: null, unitLabel: 'وجبة', shelfLife: 6, shelfLifeUnit: 'Hours', description: 'KPROOF' })).id;
    const version = (await api('POST', `/api/kitchen/meals/${meal}/recipe-versions`, admin, { nameAr: 'وصفة CFD', mode: 'PerMeal', yieldServings: 1, copyFromVersionId: null })).id;
    await api('POST', `/api/kitchen/recipe-versions/${version}/ingredients`, admin, { itemId: await f.product('CFD'), uomId: null, qty: 0.1, notes: null });
    await api('POST', `/api/kitchen/recipe-versions/${version}/activate`, admin, {});
    const line = await api('POST', '/api/kitchen/production-lines', admin, { mealId: meal, servings: 5, plannedDate: dayOffset(1), recipeVersionId: null, sponsorSupplierId: null,
      fundId: ctx.B, warehouseId: warehouse, nameAr: null, notes: 'KPROOF' }, [201]);
    const costs = `/api/kitchen/production-lines/${line.id}/other-costs`;
    const cost = (await api('POST', costs, admin, { nameAr: 'عمالة', unitAmount: 12, quantity: 1, note: 'KPROOF' }, [201])).id;
    const id = await waitFor(() => sql1(`select "Id" from fin."FinancialTransactions" where "SourceKitchenCostId" = '${cost}'`), 'the finance draft of the kitchen cost');
    eq((await move(ctx.C, [id])).moved, 1, 'moved');
    const at = () => sql1(`select "Amount" || ' ' || "FundId" from fin."FinancialTransactions" where "Id" = '${id}'`);
    await api('PUT', `${costs}/${cost}`, admin, { nameAr: 'عمالة', unitAmount: 20, quantity: 1, note: 'KPROOF' }, [200, 204]);
    await waitFor(() => at().startsWith('20.00'), 'the new amount');
    eq(at(), `20.00 ${ctx.C}`, 'the cost changed, the chosen fund stayed');
    await api('PUT', `/api/kitchen/production-lines/${line.id}`, admin, { servings: 5, plannedDate: dayOffset(1), recipeVersionId: null, fundId: general, warehouseId: warehouse, setSources: true }, [200, 204]);
    await waitFor(() => at().endsWith(general), 'the line\'s new fund');
  });

  return s.results;
}
