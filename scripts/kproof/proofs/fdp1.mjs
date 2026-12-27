// FDP1 (association_docs#152): «الصناديق» and a page for each fund. What waits to post on a fund (waitingIn / waitingOut /
// waitingCount on GET /funds and /funds/{id}), its documents with what each did to it (GET /funds/{id}/documents), and when a
// fund stops. Proofs:
//   0  setup: funds A and B with starting balances, posted documents of every kind, a user limited to fund A
//   1  effects of the posted documents on each fund: income, expense, transfer inside and between funds, count differences
//   2  waiting, document by document: income, expense, transfer inside and between funds, no amount yet, PendingApproval
//   3  waiting reversals of every kind: the opposite of the original on each fund; their effect is null until they post
//   4  the reversals posted: nothing of them waits, each effect is the opposite of its original's
//   5  Σ effects + starting balances = the fund's balance, on A and on B; the list holds every document of the fund, in any status
//   6  the row's own fields: names, source, the other fund, a cancelled document
//   7  paging, the total, the order, the dates and the search
//   8  the user limited to A: fund B is 404, B is not named, the same figures; without the permission 403
//   9  stopping: a system fund, a fund with money, with a waiting document, with an amountless one, at zero; nothing posts on it after
//  10  the money checks
//
// A PendingApproval document is one left from before NOAPP: the API can't make one, so proof 2 turns a KPROOF Draft into one with an
// UPDATE, as it would have been, and posts it through the API afterwards. A document with no amount yet («بلا سعر») is an old one
// too, since a purchase receipt needs its prices now: the Draft of a receipt into a warehouse of fund A, its amount set to 0 the
// same way.
import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { API_URL } from '../../lib/ams-client.mjs';
import { api, dayOffset, eq, fail, log, ok, REPO, sql, sql1, suite, today, userToken, waitFor } from './lib.mjs';
import { assertBalanced, createAccount, expectError, expense, financeFixture, FUND, income, reverse, setFundAccess, sqlScript, submit, fundOf, fundTransfer, serveModule } from './finlib.mjs';
import { newUser } from './rvlib.mjs';

const R = '/api/finance/reconciliations';
const round = (x) => Math.round(Number(x) * 100) / 100;
const waits = (x) => `${round(x.waitingIn)} ${round(x.waitingOut)} ${x.waitingCount}`;

export default async function fdp1(f) {
  const s = suite('fdp1');
  const { admin, cook } = f.tokens;
  const { tag } = f;
  const fm = (await financeFixture(f)).tokens.financemanager;
  const ctx = {};
  const posted = new Map(); // document -> [name, effect on A, effect on B]; undefined = not a document of that fund
  const nameOf = (letter) => `KPROOF-صندوق FDP1 ${letter} ${tag}`;

  /** The documents of a fund and the total the header gives. */
  const documents = async (fund, query = '', token = fm) => {
    const res = await fetch(`${API_URL}/api/finance/funds/${fund}/documents${query}`, { headers: { Authorization: `Bearer ${token}` } });
    if (res.status !== 200) fail(`GET documents${query} -> ${res.status} ${await res.text()}`);
    return { rows: await res.json(), total: Number(res.headers.get('x-total-count')) };
  };
  const one = (fund, token = fm) => api('GET', `/api/finance/funds/${fund}`, token);
  const status = (fund, isActive) => ['POST', `/api/finance/funds/${fund}/status`, fm, { isActive }];

  const newFund = async (letter) => (await api('POST', '/api/finance/funds', fm,
    { code: `FDP${letter}${tag}`.slice(0, 20), nameAr: nameOf(letter), notes: null }, [201])).id;
  const account = (name, fundId, opening = 0, type = 'Cash') => createAccount(fm, {
    nameAr: `KPROOF-FDP1 ${name} ${tag}`, type, fundId, opening, date: dayOffset(-20), accountNumber: `FDP1-${tag}` });
  const take = (accountId, amount, day = -5, notes = 'KPROOF') => income(fm, { accountId, amount, date: dayOffset(day), notes });
  const spend = (accountId, amount, day = -5) => expense(fm, { accountId, amount, date: dayOffset(day) });
  const transfer = async (fromAccountId, toAccountId, amount, day = -5) => (await api('POST', '/api/finance/transfers', fm, {
    date: dayOffset(day), amount, fundId: fundOf(fromAccountId), fromAccountId, toAccountId, paymentMethod: null, reference: null, notes: 'KPROOF' }, [201])).id;
  const between = (fundId, toFundId, accountId, amount, day = -5) => fundTransfer(fm, { fundId, toFundId, accountId, amount, date: dayOffset(day) });
  const cancel = (id) => api('POST', `/api/finance/transactions/${id}/cancel`, fm, { reason: 'KPROOF' }, [204]);

  /** A cash count that differs: posts a «تسوية فرق» at once. Returns the adjustment's id. */
  const difference = async (accountId, lines) => {
    const r = (await api('POST', R, fm, { accountId, kind: 'CashCount', asOfDate: dayOffset(-10), notes: `KPROOF ${tag}` }, [201])).id;
    await api('PUT', `${R}/${r}/cash-count`, fm, { lines: lines.map(([denomination, count]) => ({ denomination, count })) }, [204]);
    await api('POST', `${R}/${r}/submit`, fm, { reason: 'KPROOF: فرق جرد', fundId: fundOf(accountId) }, [200, 204]);
    return sql1(`select "Id" from fin."FinancialTransactions" where "AccountId" = '${accountId}' and "Type" = 4`) || fail('no adjustment');
  };

  /** Every document of `expected` on both funds: there or not, and its effect. */
  const checkEffects = async (expected) => {
    for (const [letter, fund, at] of [['A', ctx.A, 1], ['B', ctx.B, 2]]) {
      const byId = new Map((await documents(fund)).rows.map((x) => [x.id, x]));
      for (const [id, e] of expected) {
        const row = byId.get(id);
        if (e[at] === undefined) ok(!row, `${e[0]} is not a document of ${letter}`);
        else {
          ok(row, `${e[0]} is a document of ${letter}`);
          eq(row.effect ?? null, e[at], `${e[0]}: its effect on ${letter}`);
        }
      }
    }
  };
  /** What waits on A and B, on the list and on the fund's own route. */
  const checkWaiting = async (what, a, b) => {
    const list = await api('GET', '/api/finance/funds', fm);
    for (const [letter, fund, expected] of [['A', ctx.A, a], ['B', ctx.B, b]]) {
      eq(waits(list.find((x) => x.id === fund)), expected, `${what}: waiting on ${letter} (list)`);
      eq(waits(await one(fund)), expected, `${what}: waiting on ${letter} (one fund)`);
    }
    log(`  ${what}: A ${a}, B ${b}`);
  };

  await s.proof(0, 'setup: funds A and B, posted documents of every kind, a user limited to A', async () => {
    ctx.A = await newFund('A');
    ctx.B = await newFund('B');
    ctx.cashA = await account('خزينة أ', ctx.A, 1000);
    ctx.bankA = await account('بنك أ', ctx.A, 500, 'Bank');
    ctx.cashB = await account('خزينة ب', ctx.B, 300);
    ctx.shortA = await account('خزينة عجز أ', ctx.A, 500);
    ctx.overA = await account('خزينة زيادة أ', ctx.A, 500);
    const post = async (name, id, a, b) => { await submit(fm, id); posted.set(id, [name, a, b]); return id; };
    ctx.income = await post('income', await take(ctx.cashA, 100, -5, `KPROOF بحث ${tag}`), 100);
    ctx.expense = await post('expense', await spend(ctx.cashA, 30, -4), -30);
    ctx.inside = await post('transfer inside A', await transfer(ctx.cashA, ctx.bankA, 20), 0);
    ctx.between = await post('transfer A to B', await between(ctx.A, ctx.B, ctx.cashA, 70), -70, 70);
    ctx.short = await difference(ctx.shortA, [[200, 2], [50, 1], [20, 1], [10, 1]]);
    posted.set(ctx.short, ['count 20 short', -20]);
    ctx.over = await difference(ctx.overA, [[200, 2], [100, 1], [20, 2]]);
    posted.set(ctx.over, ['count 40 over', 40]);

    ctx.user = await newUser(admin, 'fdp1scoped', ['FinanceManager']);
    await api('POST', `/api/employees/${ctx.user.id}/permissions/deny`, admin,
      { permission: 'Finance.Funds.AllFunds', reason: `KPROOF FDP1 ${tag}`, expiresAt: null }, [200, 204]);
    await setFundAccess(admin, ctx.A, ctx.user.id, true);
    ctx.limited = await userToken(admin, ctx.user); // the denied permission leaves the token on a new sign-in
  });

  await s.proof(1, 'The effect of each posted document on A and on B; a document of one fund is not in the other\'s list', async () => {
    await checkEffects(posted);
    await checkWaiting('nothing waits', '0 0 0', '0 0 0');
  });

  await s.proof(2, 'Waiting: income in, expense out, a transfer inside only counted, a transfer between funds out here and in there', async () => {
    const drafts = new Map();
    const add = async (name, id, a, b, waitsA, waitsB) => {
      drafts.set(id, [name, a, b]);
      await checkWaiting(name, waitsA, waitsB);
      return id;
    };
    const inc = await add('income 40', await take(ctx.cashA, 40), null, undefined, '40 0 1', '0 0 0');
    await add('expense 15', await spend(ctx.cashA, 15), null, undefined, '40 15 2', '0 0 0');
    await add('transfer inside A 25', await transfer(ctx.cashA, ctx.bankA, 25), null, undefined, '40 15 3', '0 0 0');
    await add('transfer A to B 60', await between(ctx.A, ctx.B, ctx.cashA, 60), null, null, '40 75 4', '60 0 1');
    await add('transfer B to A 5', await between(ctx.B, ctx.A, ctx.cashB, 5), null, null, '45 75 5', '60 5 2');

    const warehouse = (await api('POST', '/api/inventory/warehouses', admin, {
      code: null, nameAr: `KPROOF-مخزن FDP1 ${tag}`, warehouseType: 'Main', categoryId: '0193a000-0000-7000-8000-00000000c001',
      address: null, notes: 'KPROOF' })).id;
    const back = await serveModule(admin, ctx.A, 'Inventory');
    const receipt = await f.receipt(warehouse, [[await f.product('FDP1'), 7]]);
    ctx.noAmount = await waitFor(() => sql1(`select "Id" from fin."FinancialTransactions" where "SourceReceiptId" = '${receipt}'`), 'the draft of the receipt');
    await back();
    await checkWaiting('a purchase receipt of 7', '45 82 6', '60 5 2');
    sql(`update fin."FinancialTransactions" set "Amount" = 0 where "Id" = '${ctx.noAmount}'`);
    await add('no amount yet', ctx.noAmount, null, undefined, '45 75 6', '60 5 2');

    sql(`update fin."FinancialTransactions" set "Status" = 2, "SubmittedBy" = "CreatedBy", "SubmittedAtUtc" = now() where "Id" = '${inc}'`);
    await checkWaiting('the income PendingApproval', '45 75 6', '60 5 2');
    await checkEffects(drafts); // not posted: null on each fund it is on

    await submit(fm, inc);
    posted.set(inc, ['income 40', 40]);
    await checkWaiting('the income posted', '5 75 5', '60 5 2');
    for (const id of drafts.keys()) if (id !== inc) await cancel(id);
    await checkWaiting('the rest cancelled', '0 0 0', '0 0 0');
    drafts.delete(inc);
    await checkEffects(drafts); // cancelled documents stay in the list, with no effect
    await checkEffects(posted);
  });

  await s.proof(3, 'Waiting reversals: the opposite of each original, on each fund', async () => {
    ctx.reversals = new Map();
    let [inA, outA, countA, inB, outB, countB] = [0, 0, 0, 0, 0, 0];
    for (const id of [ctx.income, ctx.expense, ctx.inside, ctx.between, ctx.short, ctx.over]) {
      const [name, a, b] = posted.get(id);
      const rev = await reverse(fm, id);
      ctx.reversals.set(rev, [`reversal of ${name}`, a === 0 ? 0 : -a, b === undefined ? undefined : -b]);
      inA += Math.max(-a, 0);
      outA += Math.max(a, 0);
      countA += 1;
      if (b !== undefined) {
        inB += Math.max(-b, 0);
        outB += Math.max(b, 0);
        countB += 1;
      }
      await checkWaiting(`reversal of ${name}`, `${inA} ${outA} ${countA}`, `${inB} ${outB} ${countB}`);
    }
    eq(`${inA} ${outA} ${countA} / ${inB} ${outB} ${countB}`, '120 140 6 / 0 70 1', 'all of them');
    await checkEffects(new Map([...ctx.reversals].map(([id, [name, , b]]) => [id, [name, null, b === undefined ? undefined : null]])));
  });

  await s.proof(4, 'The reversals posted: nothing waits, each effect is the opposite of its original\'s, the original keeps its own', async () => {
    for (const [id, e] of ctx.reversals) {
      await submit(fm, id);
      posted.set(id, e);
    }
    await checkWaiting('all posted', '0 0 0', '0 0 0');
    await checkEffects(posted);
  });

  await s.proof(5, 'Σ effects + starting balances = the fund\'s balance; every document of the fund is in the list', async () => {
    for (const [letter, fund, balance] of [['A', ctx.A, 2540], ['B', ctx.B, 300]]) {
      const { rows, total } = await documents(fund);
      const starting = Number(sql1(`select coalesce(sum("Amount"), 0) from fin."MoneyLedger" where "FundId" = '${fund}' and "TransactionId" is null`));
      const effects = round(rows.reduce((n, x) => n + (x.effect ?? 0), 0));
      const summary = await one(fund);
      eq(round(starting + effects), summary.balance, `${letter}: starting balances + effects = the balance`);
      eq(summary.balance, balance, `${letter}: the balance`);
      eq(round(summary.cashBalance + summary.bankBalance), summary.balance, `${letter}: cash and bank`);
      const ids = sql(`select "Id" from fin."FinancialTransactions" where "FundId" = '${fund}' or "ToFundId" = '${fund}' order by "Id"`).split('\n').filter(Boolean);
      eq(rows.map((x) => x.id).sort().join(), [...ids].sort().join(), `${letter}: every document, once`);
      eq(total, ids.length, `${letter}: the total`);
      ok(rows.every((x) => (x.effect ?? null) === null === (x.status !== 'Approved')), `${letter}: an effect exactly when posted`);
      log(`  ${letter}: ${starting} + ${effects} = ${summary.balance} over ${total} documents`);
    }
  });

  await s.proof(6, 'The row: names of the accounts and of the other fund, category, party, source', async () => {
    const onA = new Map((await documents(ctx.A)).rows.map((x) => [x.id, x]));
    const onB = new Map((await documents(ctx.B)).rows.map((x) => [x.id, x]));
    const inc = onA.get(ctx.income);
    const detail = await api('GET', `/api/finance/transactions/${ctx.income}`, fm);
    eq(`${inc.number} ${inc.type} ${inc.status} ${inc.date} ${inc.amount}`, `${detail.number} Income Approved ${detail.date} 100`, 'the document');
    eq(`${inc.accountNameAr} | ${inc.toAccountNameAr ?? null} | ${inc.categoryNameAr} | ${inc.counterpartyAr} | ${inc.notes} | ${inc.source} | ${inc.needsReview} | ${inc.otherFundNameAr ?? null}`,
      `KPROOF-FDP1 خزينة أ ${tag} | null | ${detail.categoryNameAr} | KPROOF | KPROOF بحث ${tag} | Manual | false | null`, 'its names');
    for (const [side, row, other] of [['A', onA.get(ctx.between), 'B'], ['B', onB.get(ctx.between), 'A']]) {
      eq(`${row.accountNameAr} > ${row.toAccountNameAr}`, `KPROOF-FDP1 خزينة أ ${tag} > null`, `the transfer seen from ${side}: the account the money is on`);
      eq(row.otherFundNameAr, nameOf(other), `the transfer seen from ${side}: the other fund`);
    }
    eq(onA.get(ctx.inside).otherFundNameAr ?? null, null, 'a transfer inside the fund has no other fund');
    const reversal = [...ctx.reversals].find(([, e]) => e[0] === 'reversal of transfer A to B')[0];
    eq(`${onB.get(reversal).type} ${onB.get(reversal).otherFundNameAr}`, `Reversal ${nameOf('A')}`, 'its reversal names the other fund too');
    const receipt = onA.get(ctx.noAmount);
    eq(`${receipt.status} ${receipt.amount} ${receipt.effect ?? null} ${receipt.source} ${receipt.needsReview}`, 'Cancelled 0 null Inventory false', 'the receipt\'s draft, cancelled');
  });

  await s.proof(7, 'Paging, the total, newest first, the dates and the search', async () => {
    const all = await documents(ctx.A);
    const expected = sql(`select "Id" from fin."FinancialTransactions" where "FundId" = '${ctx.A}' or "ToFundId" = '${ctx.A}'
      order by "Date" desc, "CreatedAtUtc" desc, "Id"`).split('\n');
    eq(all.rows.map((x) => x.id).join(), expected.join(), 'the order');
    const paged = [];
    for (let page = 0; page * 4 < all.total; page += 1) {
      const p = await documents(ctx.A, `?page=${page}&size=4`);
      eq(p.total, all.total, `page ${page}: the total is the whole list's`);
      ok(p.rows.length === Math.min(4, all.total - page * 4), `page ${page}: ${p.rows.length} rows`);
      paged.push(...p.rows);
    }
    eq(JSON.stringify(paged), JSON.stringify(all.rows), 'the pages make up the list');
    eq((await documents(ctx.A, '?page=0')).rows.length, Math.min(20, all.total), 'a page without a size holds 20');
    for (const bad of ['?page=0&size=501', '?page=-1&size=20', `?from=${today()}&to=${dayOffset(-1)}`]) {
      await expectError('GET', `/api/finance/funds/${ctx.A}/documents${bad}`, fm, undefined, 400);
    }
    const day = dayOffset(-4);
    const dated = await documents(ctx.A, `?from=${day}&to=${day}`);
    eq(dated.rows.map((x) => x.id).join(), ctx.expense, 'one day');
    eq(dated.total, 1, 'one day: the total');
    const { number } = all.rows.find((x) => x.id === ctx.between);
    /** The ids the documents list finds on fund A for one text. */
    const pages = async (text) => {
      const found = [];
      for (let page = 1; ; page += 1) {
        const p = await api('GET', `/api/finance/transactions?fundId=${ctx.A}&search=${encodeURIComponent(text)}&page=${page}&pageSize=100`, fm);
        found.push(...p.items.map((x) => x.id));
        if (p.items.length < 100) return found;
      }
    };
    for (const [what, text, id] of [['number', number, ctx.between], ['notes', `بحث ${tag}`, ctx.income]]) {
      const found = await documents(ctx.A, `?search=${encodeURIComponent(text)}&page=0&size=20`);
      // A reversal carries its original's number as its reference, so it is found with it.
      ok(found.rows.some((x) => x.id === id) && found.rows.every((x) => x.id === id || ctx.reversals.has(x.id)), `search by ${what}`);
      eq(found.total, found.rows.length, `search by ${what}: the total`);
    }
    // The same search as the documents list: the amount, and the other party's name.
    for (const text of ['100', 'KPROOF']) {
      const listed = new Set(await pages(text));
      const found = await documents(ctx.A, `?search=${encodeURIComponent(text)}`);
      ok(found.rows.some((x) => x.id === ctx.income), `«${text}» finds the income`);
      eq(found.rows.map((x) => x.id).sort().join(), all.rows.map((x) => x.id).filter((id) => listed.has(id)).sort().join(), `«${text}»: the same as the documents list`);
    }
    eq((await documents(ctx.A, '?search=%25')).total, 0, 'a % is a letter, not a wildcard');
  });

  await s.proof(8, 'Limited to A: fund B is 404 and is not named, the same figures; no permission 403', async () => {
    const draft = await between(ctx.A, ctx.B, ctx.cashA, 10); // a waiting transfer to the fund they may not see
    const mine = await documents(ctx.A, '', ctx.limited);
    const all = await documents(ctx.A);
    eq(mine.total, all.total, 'every document of A');
    const plain = (rows) => JSON.stringify(rows.map((x) => [x.id, x.effect ?? null, x.amount, x.status]));
    eq(plain(mine.rows), plain(all.rows), 'the same documents and effects');
    const row = mine.rows.find((x) => x.id === ctx.between);
    eq(`${row.otherFundNameAr ?? null} ${row.toAccountNameAr ?? null} ${row.effect}`, 'null null -70', 'the transfer to B: the fund and its account are not named');
    const text = JSON.stringify(mine.rows);
    ok(!text.includes(ctx.B) && !text.includes(nameOf('B')), 'B is nowhere in the answer');
    eq(waits(await one(ctx.A, ctx.limited)), '0 10 1', 'what waits on A');
    eq((await api('GET', '/api/finance/funds', ctx.limited)).map((x) => `${x.id} ${waits(x)}`).join(), `${ctx.A} 0 10 1`, 'their list: A only');
    await cancel(draft);

    await expectError('GET', `/api/finance/funds/${ctx.B}/documents`, ctx.limited, undefined, 404, 'Finance.FundNotFound');
    await expectError('GET', '/api/finance/funds/00000000-0000-0000-0000-000000000001/documents', fm, undefined, 404, 'Finance.FundNotFound');
    await expectError('GET', `/api/finance/funds/${ctx.A}/documents`, cook, undefined, 403);
  });

  await s.proof(9, 'Stopping: never the general fund; another only at zero, whatever its accounts, and with documents waiting only once confirmed; then nothing posts on it', async () => {
    await expectError(...status(FUND.general(), false), 409, 'Finance.SystemFund');
    await expectError(...status(ctx.A, false), 409, 'Finance.FundNotEmpty');

    const C = await newFund('C');
    const cashC = await account('خزينة ج', C, 50);
    const emptyC = await account('خزينة فارغة ج', C);
    await expectError(...status(C, false), 409, 'Finance.FundNotEmpty');
    const out = await spend(cashC, 50);
    await submit(fm, out);
    eq((await one(C)).balance, 0, 'C is at zero');

    for (const [what, draft] of [['an income', await take(cashC, 5)], ['a transfer inside', await transfer(cashC, emptyC, 5)], ['a transfer from B', await between(ctx.B, C, ctx.cashB, 5)]]) {
      eq((await one(C)).waitingCount >= 1, true, `${what} waits`);
      await expectError(...status(C, false), 409, 'Finance.FundHasWaiting'); // confirmed in cfd1
      await cancel(draft);
    }
    eq((await one(C)).waitingCount, 0, 'nothing waits');
    await api(...status(C, false), [204]);
    const stopped = await one(C);
    eq(`${stopped.isActive} ${stopped.accountCount}`, 'false 0', 'C is stopped, its money on no account');
    eq(sql1(`select count(*) from fin."FinancialAccounts" where "FundId" = '${C}' and "IsActive"`), '2', 'its accounts were not touched');

    await take(cashC, 5).then(() => fail('an income was made on a stopped fund'), (e) => ok(/Finance\.FundInactive|-> 409/.test(e.message), e.message));
    await expectError('PUT', `/api/finance/accounts/${emptyC}`, fm, {
      nameAr: `KPROOF-FDP1 خزينة فارغة ج ${tag}`, fundId: C, bankName: null, bankBranch: null, accountNumber: null, iban: null,
      custodianEmployeeId: null, openingBalance: 25, openingDate: dayOffset(-20), notes: 'KPROOF' }, 409, 'Finance.FundInactive');
    eq((await one(C)).balance, 0, 'still at zero');
    await api(...status(C, true), [204]);
    eq((await one(C)).isActive, true, 'and it starts again');
  });

  await s.proof(10, 'Money checks: every balance = its movements, and the party ledger agrees with the money ledger', async () => {
    assertBalanced('end of fdp1');
    eq(sqlScript(readFileSync(join(REPO, 'scripts', 'kproof', 'sql', 'fin_party_check.sql'), 'utf8')), '', 'fin_party_check.sql');
  });

  return s.results;
}
