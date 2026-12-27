// PFD1 (association_docs#133): a posting takes its fund from the DOCUMENT, not from its account, and no figure changes. Also two
// people posting on one account at the same moment never deadlock. Proofs:
//    0  setup: two KPROOF funds, their accounts, the loan setup
//    1  opening balance: a new account, and a later change of it (a delta Opening row)
//    2  income and expense; the reversal of each
//    3  a transfer inside one fund; its reversal
//    4  a transfer between two funds: each side its own fund; its reversal turns the amounts, not the funds
//    5  a reconciliation adjustment out and in; the reversal of each
//    6  a loan payout and a collection; the reversal of each
//    7  a needs payment; its reversal
//    8  a sponsorship payment and a sponsorship order, both posted at once; the reversal of each
//    9  EVERY ledger row of the database carries its document's fund (a transfer: each side; an opening: its account's)
//   10  two loan payouts at once on one account, 40 rounds
//   11  two needs payments at once on one account, 40 rounds
//   12  two needs payments and an edit of the account at once, 20 rounds
//   13  after the races: proof 9 again; the balance, loan and party checks return 0 rows
// Proofs 1-8 take a snapshot of EVERY account's balance and EVERY fund's total before and after: what the step's ledger rows say
// moved, moved; nothing else did. Proofs 9 and 13 watch what the 'fund' leg of fin_balance_check.sql used to.
//
// Proofs 10-12 use nothing new from the API, so this same file runs against an older API: each prints ONE line («RESULT pfd1 …»)
// with its numbers before it fails on them. The API does not retry a deadlock: the loser is answered 409 Concurrency.Conflict
// (src/Api/GlobalExceptionHandler.cs), so that answer is counted beside the 5xx ones. The deadlock count is the whole
// database's: run it with nothing else working on the same database.
import { adminToken, api, dayOffset, eq, fail, familyBody, familyHead, log, ok, request, sleep, sql, sql1, suite, today } from './lib.mjs';
import { assertLoanConsistent, categoryId, createAccount, expense, financeFixture, FUND, income, reverse, submit, fundOf, feedNeeds, fundTransfer, pocketOf } from './finlib.mjs';
import { borrower, collect, LOAN, loanRow, payout, product, registerLoan, setup } from './loanlib.mjs';
import { assertParty } from './pty.mjs';

const ROUNDS = 40;
const EDIT_ROUNDS = 20;
const APPLIANCES = '0f1c0205-0000-7000-8000-000003000000'; // a seeded root of the need categories (nwf uses it too)
const SPEND = '/api/finance/expenses/from-needs';

const cents = (v) => Math.round(Number(v) * 100);
/** `key=amount` rows as a map of cents. */
const amounts = (q) => new Map(sql(q).split('\n').filter(Boolean).map((l) => l.split('=')).map(([k, v]) => [k, cents(v)]));

/** Ledger rows whose fund is not their document's: a transfer's «in» side takes ToFundId, a reversal the funds of its original's
 * rows, everything else the document's FundId; an opening has no document, so its account's. */
const fundProblems = () => sql(`select l."Id", l."EntryType", coalesce(t."Number", 'opening'), l."Amount"
  from fin."MoneyLedger" l
  join fin."FinancialAccounts" a on a."Id" = l."AccountId"
  left join fin."FinancialTransactions" t on t."Id" = l."TransactionId"
  left join fin."FinancialTransactions" o on o."Id" = t."ReversesTransactionId"
  where l."FundId" is distinct from case
    when t."Id" is null then a."FundId"
    when t."Type" = 5 and o."Type" = 3 and l."AccountId" = o."ToAccountId" then o."ToFundId"
    when t."Type" = 5 and o."Type" = 6 and l."Amount" < 0 then o."ToFundId"
    when t."Type" = 6 and l."Amount" > 0 then t."ToFundId"
    when t."Type" = 5 then o."FundId"
    when t."Type" = 3 and l."AccountId" = t."ToAccountId" then t."ToFundId"
    else t."FundId" end
  limit 20`);

export default async function pfd1(f) {
  const s = suite('pfd1');
  let { admin } = f.tokens;
  const fin = await financeFixture(f, { loans: true });
  let fm = fin.tokens.financemanager;
  let acc = fin.tokens.accountant;
  // An access token lives 15 minutes outside the test stack: new sign-ins before a race whose tokens are getting old.
  let signedIn = Date.now();
  const fresh = async () => {
    if (Date.now() - signedIn < 6 * 60000) return;
    f.tokens.admin = await adminToken();
    admin = f.tokens.admin;
    const again = await financeFixture(f, { loans: true });
    fm = again.tokens.financemanager;
    acc = again.tokens.accountant;
    signedIn = Date.now();
  };
  const tag = f.tag;
  const GEN = FUND.general();
  const LOANS = FUND.loan();
  const ctx = {};

  // ---------------- the snapshot ----------------
  const snapshot = async () => ({
    accounts: amounts(`select "Id" || '=' || "Balance" from fin."FinancialAccounts"`),
    ledger: amounts(`select "FundId" || '=' || sum("Amount") from fin."MoneyLedger" group by "FundId"`),
    funds: new Map((await api('GET', '/api/finance/funds?includeInactive=true', fm)).map((x) => [x.id, cents(x.balance)])),
  });
  const compare = (label, what, before, after, moved) => {
    for (const key of new Set([...before.keys(), ...after.keys(), ...moved.keys()])) {
      const got = (after.get(key) ?? 0) - (before.get(key) ?? 0);
      const expected = moved.get(key) ?? 0;
      if (got !== expected) fail(`${label}: ${what} ${key} moved ${got / 100}, expected ${expected / 100}`);
    }
  };
  const rowsOf = (doc) => sql(`select "AccountId" || ' ' || "FundId" || ' ' || "Amount" from fin."MoneyLedger" where "TransactionId" = '${doc}'`)
    .split('\n').filter(Boolean).sort().join(' / ');
  /** Runs a step that returns [[document id (null for an opening), [[account, fund, amount], …]], …]: each document's ledger rows are
   * exactly those, and every account and every fund total of the database moved by their sum - all the others by 0. */
  const step = async (label, run) => {
    const before = await snapshot();
    const docs = await run();
    const after = await snapshot();
    const byAccount = new Map();
    const byFund = new Map();
    for (const [doc, rows] of docs) {
      for (const [account, fund, amount] of rows) {
        byAccount.set(account, (byAccount.get(account) ?? 0) + cents(amount));
        byFund.set(fund, (byFund.get(fund) ?? 0) + cents(amount));
      }
      const expected = rows.map(([account, fund, amount]) => `${account} ${fund} ${amount.toFixed(2)}`).sort().join(' / ');
      if (doc) eq(rowsOf(doc), expected, `${label}: the ledger rows of ${doc} (account, fund, amount)`);
    }
    compare(label, 'account', before.accounts, after.accounts, byAccount);
    compare(label, 'fund (its ledger rows)', before.ledger, after.ledger, byFund);
    compare(label, 'fund (GET /funds)', before.funds, after.funds, byFund);
    log(`  ${label}: ${docs.length} posting(s); all ${after.accounts.size} accounts and ${after.funds.size} funds as expected`);
  };
  /** Each document reversed today, in the order given: the opposite amounts on the same accounts and funds. */
  const undo = (label, docs) => step(label, async () => {
    const out = [];
    for (const [doc, rows] of docs) {
      const rev = await reverse(fm, doc);
      await submit(fm, rev);
      out.push([rev, rows.map(([account, fund, amount]) => [account, fund, -amount])]);
    }
    return out;
  });
  const posted = async (id) => {
    await submit(fm, id);
    return id;
  };

  await s.proof(0, 'setup: two KPROOF funds and their accounts, the loan setup', async () => {
    const fund = async (letter, nameAr) => (await api('POST', '/api/finance/funds', fm,
      { code: `PFD${letter}${tag}`.slice(0, 20), nameAr: `KPROOF-صندوق ${nameAr} PFD ${tag}`, notes: null }, [201])).id;
    ctx.F1 = await fund('A', 'أ');
    ctx.F2 = await fund('B', 'ب');
    ctx.a1 = await createAccount(fm, { nameAr: `KPROOF-PFD خزينة 1 ${tag}`, fundId: ctx.F1, opening: 1000 });
    ctx.a2 = await createAccount(fm, { nameAr: `KPROOF-PFD بنك 2 ${tag}`, type: 'Bank', fundId: ctx.F1, opening: 0 });
    ctx.b1 = await createAccount(fm, { nameAr: `KPROOF-PFD خزينة 3 ${tag}`, fundId: ctx.F2, opening: 0 });
    ctx.short = await createAccount(fm, { nameAr: `KPROOF-PFD عجز ${tag}`, fundId: ctx.F1, opening: 500, date: dayOffset(-10) });
    ctx.over = await createAccount(fm, { nameAr: `KPROOF-PFD زيادة ${tag}`, fundId: ctx.F2, opening: 500, date: dayOffset(-10) });
    ctx.loanCash = await createAccount(fm, { nameAr: `KPROOF-PFD خزينة القرض ${tag}`, fundId: LOANS, opening: 10000 });
    ctx.cashName = `KPROOF-PFD خزينة عام ${tag}`;
    ctx.cashOpened = today();
    ctx.cash = await createAccount(fm, { nameAr: ctx.cashName, fundId: GEN, opening: 5000, date: ctx.cashOpened });
    ctx.loan = await setup(f, fm, 'PFD');
  });

  // ---------------- every kind of posting ----------------
  /** PUT /accounts/{id} of a cash account: the same fields, but for its opening balance and its notes. */
  const editBody = (nameAr, fundId, openingBalance, openingDate, notes) => ({
    nameAr, fundId, bankName: null, bankBranch: null, accountNumber: null, iban: null, custodianEmployeeId: null, openingBalance, openingDate, notes,
  });

  await s.proof(1, 'opening balance: a new account, then a change of it - both rows in the account\'s fund', async () => {
    const nameAr = `KPROOF-PFD افتتاحي ${tag}`;
    const day = today();
    let account;
    await step('a new account with 750', async () => {
      account = await createAccount(fm, { nameAr, fundId: ctx.F2, opening: 750, date: day });
      return [[null, [[account, ctx.F2, 750]]]];
    });
    await step('its opening balance 750 → 900', async () => {
      await api('PUT', `/api/finance/accounts/${account}`, fm, editBody(nameAr, ctx.F2, 900, day, 'KPROOF'), [204]);
      return [[null, [[account, ctx.F2, 150]]]];
    });
    const rows = sql(`select "EntryType" || ' ' || "FundId" || ' ' || "Amount" from fin."MoneyLedger" where "AccountId" = '${account}' order by "Amount"`);
    eq(rows.split('\n').join(' / '), `1 ${ctx.F2} 150.00 / 1 ${ctx.F2} 750.00`, 'two Opening rows in the account\'s fund');
  });

  await s.proof(2, 'income and expense, and the reversal of each', async () => {
    let docs;
    await step('income 300, expense 50', async () => {
      docs = [
        [await posted(await income(fm, { accountId: ctx.a1, amount: 300 })), [[ctx.a1, ctx.F1, 300]]],
        [await posted(await expense(fm, { accountId: ctx.a1, amount: 50 })), [[ctx.a1, ctx.F1, -50]]],
      ];
      return docs;
    });
    await undo('their reversals', docs);
  });

  const transfer = async (fromAccountId, toAccountId, amount) => posted((await api('POST', '/api/finance/transfers', fm, {
    date: today(), amount, fundId: fundOf(fromAccountId), fromAccountId, toAccountId, paymentMethod: null, reference: null, notes: `KPROOF PFD ${tag}` }, [201])).id);

  await s.proof(3, 'a transfer inside one fund, and its reversal: the fund total does not move', async () => {
    let docs;
    await step('transfer 120 inside the fund', async () => {
      docs = [[await transfer(ctx.a1, ctx.a2, 120), [[ctx.a1, ctx.F1, -120], [ctx.a2, ctx.F1, 120]]]];
      return docs;
    });
    await undo('its reversal', docs);
  });

  await s.proof(4, 'a transfer between two funds, and its reversal: each side in its own fund', async () => {
    let docs;
    await step('transfer 200 between the funds', async () => {
      docs = [[await posted(await fundTransfer(fm, { fundId: ctx.F1, toFundId: ctx.F2, accountId: ctx.a1, amount: 200 })), [[ctx.a1, ctx.F1, -200], [ctx.a1, ctx.F2, 200]]]];
      return docs;
    });
    await undo('its reversal', docs);
  });

  await s.proof(5, 'a reconciliation adjustment out and in, and the reversal of each', async () => {
    const R = '/api/finance/reconciliations';
    const count = async (accountId, lines) => {
      const r = (await api('POST', R, fm, { accountId, kind: 'CashCount', asOfDate: dayOffset(-1), notes: `KPROOF PFD ${tag}` }, [201])).id;
      await api('PUT', `${R}/${r}/cash-count`, fm, { lines: lines.map(([denomination, n]) => ({ denomination, count: n })) }, [204]);
      await api('POST', `${R}/${r}/submit`, fm, { reason: 'KPROOF: فرق جرد', fundId: fundOf(accountId) }, [200, 204]);
      return sql1(`select "Id" from fin."FinancialTransactions" where "AccountId" = '${accountId}' and "Type" = 4`) || fail('no adjustment');
    };
    let docs;
    await step('counted 480 and 520 against 500', async () => {
      docs = [
        [await count(ctx.short, [[200, 2], [50, 1], [20, 1], [10, 1]]), [[ctx.short, ctx.F1, -20]]],
        [await count(ctx.over, [[200, 2], [100, 1], [20, 1]]), [[ctx.over, ctx.F2, 20]]],
      ];
      return docs;
    });
    await undo('their reversals', docs);
  });

  const newLoan = async (productId, name) => {
    const { id } = await borrower(f, acc, { center: ctx.loan.center, village: ctx.loan.village, name });
    return registerLoan(acc, { borrowerId: id, productId, projectId: ctx.loan.project });
  };

  await s.proof(6, 'a loan payout and a collection, and the reversal of each', async () => {
    // Two loans: a payout whose loan ever had a collection cannot be reversed today, even after that collection was.
    const productId = await product(f, fm, { name: 'PFD 1000', amount: 1000, rate: 0, months: 2 });
    const loan = await newLoan(productId, 'مستفيد PFD');
    const unpaid = await newLoan(productId, 'مستفيد PFD بلا سداد');
    let docs;
    await step('two payouts of 1000, a collection of 500', async () => {
      docs = [
        [await payout(acc, fm, loan, ctx.loanCash), [[ctx.loanCash, LOANS, -1000]]],
        [await collect(acc, fm, loan, ctx.loanCash, 500), [[ctx.loanCash, LOANS, 500]]],
        [await payout(acc, fm, unpaid, ctx.loanCash), [[ctx.loanCash, LOANS, -1000]]],
      ];
      return docs;
    });
    await undo('the reversals of the collection and of the other payout', [docs[1], docs[2]]);
    assertLoanConsistent('pfd1 6');
  });

  const leaf = sql1(`select c."Id" from ben."NeedCategories" c join ben."NeedCategories" p on p."Id" = c."ParentId"
    where c."IsSelectable" and c."IsActive" and (p."Id" = '${APPLIANCES}' or p."ParentId" = '${APPLIANCES}') order by c."Id" limit 1`);
  const needAid = categoryId('NEED-AID');
  /** A money need of the family's, paid from the General cash account. */
  const moneyNeed = async (family, amount) => (await api('POST', `/api/families/${family}/needs`, admin, {
    beneficiaryId: null, categoryId: leaf, kind: 'Finance', itemId: null, quantity: null, warehouseId: null, receiverName: null, receiverNationalId: null,
    receiverPhone: null, periodType: null, amount, accountId: ctx.cash, expenseCategoryId: needAid, description: null, priority: null, neededBy: null,
    notes: null }, [201])).id;

  await s.proof(7, 'a needs payment, and its reversal', async () => {
    const fund = await feedNeeds(fm);
    const need = await moneyNeed(f.ids.beneficiary, 40);
    let docs;
    await step('needs payment 40', async () => {
      const r = await api('POST', SPEND, admin, { needIds: [need] }, [200]);
      eq(`${r.made.length} ${r.made[0]?.status}`, '1 Approved', `one posted expense (refused: ${r.refused.map((x) => x.code).join() || 'none'})`);
      docs = [[r.made[0].id, [[ctx.cash, fund, -40]]]];
      return docs;
    });
    await undo('its reversal', docs);
  });

  await s.proof(8, 'a sponsorship payment and an order, posted at once, and the reversal of each', async () => {
    const start = today();
    const monthly = sql1(`select "Id" from spn."DurationTypes" where "Unit" = 3 and "Every" = 1 and "IsActive" limit 1`) || fail('no monthly duration type');
    const supplierId = (await api('POST', '/api/suppliers', admin, {
      nameAr: `KPROOF-كافل PFD ${tag}`, supplierType: 'DonorIndividual', phone: '0105' + String(Math.floor(Math.random() * 9e6) + 1e6),
      email: null, address: null, contactPerson: null, taxNumber: null, notes: 'KPROOF pfd1' }, [201])).id;
    const sp = (await api('POST', '/api/spn/sponsorships', admin, {
      type: 'Direct',
      sponsorship: { nameAr: `KPROOF-كفالة PFD ${tag}`, targetFamilies: null, startDate: start, endDate: null, notes: null },
      sponsor: { supplierId, share: 'Full', paysIn: 'Cash', durationTypeId: null, amount: null, startDate: start, endDate: null, notes: null },
    }, [201])).id;
    const needId = (await api('POST', `/api/spn/families/${f.ids.beneficiary}/needs`, admin, {
      need: { beneficiaryId: null, titleAr: `KPROOF مصروف PFD ${tag}`, kind: 'Repeating', nature: 'Cash', durationTypeId: monthly,
        dueDate: start, endDate: null, itemId: null, warehouseId: null, priceSource: 'Manual', notes: null },
      cost: { quantity: null, unitPrice: null, amount: 200 }, cashAlternative: null }, [201])).id;
    await api('POST', `/api/spn/needs/${needId}/submit`, admin, undefined, [200]);
    await api('POST', `/api/spn/sponsorships/${sp}/activate`, admin, undefined, [204]);
    await api('POST', `/api/spn/sponsorships/${sp}/assignments`, admin, { needId, memberId: null, fromDate: start }, [201]);
    const memberId = (await api('GET', `/api/spn/sponsorships/${sp}`, admin)).members[0].id;
    const docOf = (source) => sql1(`select "Id" from fin."FinancialTransactions" where "SourceSponsorshipDocumentId" = '${source}'`) || fail('no Finance document');
    const pocket = await pocketOf(sp);
    let paid;
    let spent;
    await step('sponsorship payment 200', async () => {
      const pay = (await api('POST', `/api/spn/sponsorships/${sp}/payments`, admin, { memberId, amount: 200, paidOn: start, reference: `KPROOF ${tag}`, notes: null }, [201])).id;
      await api('POST', `/api/spn/payments/${pay}/confirm`, admin, { accountId: ctx.cash }, [204]);
      paid = [docOf(pay), [[ctx.cash, pocket, 200]]];
      return [paid];
    });
    await step('sponsorship order 200', async () => {
      const row = (await api('GET', `/api/spn/due?sponsorshipId=${sp}`, admin)).rows.find((r) => r.needId === needId) ?? fail('no due row');
      const order = (await api('POST', '/api/spn/orders', admin, { sponsorshipId: sp, kind: 'Cash', rows: [{ assignmentId: row.assignmentId, day: row.day }],
        notes: `KPROOF pfd1 ${tag}` }, [201])).id;
      await api('POST', `/api/spn/orders/${order}/execute`, admin, { accountId: ctx.cash, consent: null }, [204]);
      spent = [docOf(order), [[ctx.cash, pocket, -200]]];
      return [spent];
    });
    await undo('their reversals, the order first', [spent, paid]);
    assertParty('pfd1 8');
  });

  const assertFunds = (label) => {
    const problems = fundProblems();
    if (problems) fail(`${label}: ledger rows whose fund is not their document's:\n${problems}`);
    log(`  ${label}: all ${sql1('select count(*) from fin."MoneyLedger"')} ledger rows carry their document's fund`);
  };
  await s.proof(9, 'every ledger row of the database carries its document\'s fund (a transfer: each side)', async () => assertFunds('pfd1 9'));

  // ---------------- two people on one account ----------------
  const deadlocks = () => Number(sql1('select deadlocks from pg_stat_database where datname = current_database()'));
  const balance = (id) => Number(sql1(`select "Balance" from fin."FinancialAccounts" where "Id" = '${id}'`));
  /** `rounds` rounds of the calls `round(i)` returns ({ method, path, token, body, good(answer) }), each round sent at once. Prints the
   * one line of numbers and returns them; it asserts nothing, so an older API gets its line too. */
  const race = async (label, rounds, round) => {
    const before = deadlocks();
    const n = { requests: 0, good: 0, conflict: 0, server: 0, other: [] };
    for (let i = 0; i < rounds; i += 1) {
      const calls = round(i);
      const answers = await Promise.all(calls.map((c) => request(c.method, c.path, { token: c.token, body: c.body })));
      n.requests += calls.length;
      answers.forEach((r, k) => {
        if (calls[k].good(r)) n.good += 1;
        else if (r.status === 409 && r.data?.title === 'Concurrency.Conflict') n.conflict += 1;
        else if (r.status >= 500) n.server += 1;
        else n.other.push(`${r.status} ${r.data?.title ?? r.data?.refused?.map((x) => x.code).join() ?? ''}`.trim());
      });
    }
    await sleep(11000); // an idle connection hands its counters to pg_stat_database after 10 seconds at the latest
    n.deadlocks = deadlocks() - before;
    log(`RESULT pfd1 ${label}: ${rounds} rounds, ${n.requests} requests: ${n.good} succeeded, ${n.conflict} answered 409 Concurrency.Conflict, `
      + `${n.server} answered 5xx, ${n.other.length} answered otherwise${n.other.length ? ` (${[...new Set(n.other)].join('; ')})` : ''}; `
      + `deadlocks (40P01) +${n.deadlocks}`);
    return n;
  };
  const allGood = (n) => {
    eq(n.deadlocks, 0, 'deadlocks (40P01) in pg_stat_database');
    eq(n.server, 0, '5xx answers');
    eq(n.good, n.requests, 'requests that succeeded');
  };

  await s.proof(10, `two loan payouts at once on one account, ${ROUNDS} rounds: both succeed, no deadlock, no money lost`, async () => {
    await fresh();
    const each = 100;
    const productId = await product(f, fm, { name: 'PFD 100', amount: each, rate: 0, months: 1 });
    const loans = [];
    for (let i = 0; i < ROUNDS * 2; i += 1) loans.push(await newLoan(productId, `مستفيد سباق ${i + 1}`));
    const start = balance(ctx.loanCash);
    ok(start >= loans.length * each, `the account can pay every loan (${start})`);
    await fresh();
    const n = await race('10 two loan payouts at once', ROUNDS, (i) => [loans[2 * i], loans[2 * i + 1]].map((id) => ({
      method: 'POST', path: `/api/finance/loans/${id}/payout`, token: acc,
      body: { accountId: ctx.loanCash, date: null, method: null, reference: null }, good: (r) => r.status === 201,
    })));
    eq(balance(ctx.loanCash), start - n.good * each, 'the account paid exactly the payouts that succeeded');
    eq(loans.filter((id) => loanRow(id).status === LOAN.Active).length, n.good, 'the loans that became Active');
    assertLoanConsistent('pfd1 10');
    allGood(n);
  });

  /** Two money needs of 5 per round, of two different families: only the account is shared. */
  const needPairs = async (rounds) => {
    const caseType = sql1(`select "Id" from ben."CaseTypes" where "IsActive" order by "Id" limit 1`);
    ctx.family2 ??= (await api('POST', '/api/families', admin, familyBody({ fullNameAr: `KPROOF-أسرة ثانية PFD ${tag}`, caseTypeIds: [caseType],
      head: familyHead(`KPROOF-رب أسرة PFD ${tag}`) }), [201])).id;
    const pairs = [];
    for (let i = 0; i < rounds; i += 1) pairs.push([await moneyNeed(f.ids.beneficiary, 5), await moneyNeed(ctx.family2, 5)]);
    return pairs;
  };
  const payment = (needId) => ({
    method: 'POST', path: SPEND, token: admin, body: { needIds: [needId] },
    good: (r) => r.status === 200 && r.data.made.length === 1 && r.data.made[0].status === 'Approved',
  });
  const paidNeeds = (pairs) => Number(sql1(`select count(*) from fin."TransactionNeeds" n join fin."FinancialTransactions" t on t."Id" = n."TransactionId"
    where t."Status" = 3 and n."NeedId" in ('${pairs.flat().join("','")}')`));

  await s.proof(11, `two needs payments at once on one account, ${ROUNDS} rounds: both succeed, no deadlock, no money lost`, async () => {
    await fresh();
    const pairs = await needPairs(ROUNDS);
    const start = balance(ctx.cash);
    const n = await race('11 two needs payments at once', ROUNDS, (i) => pairs[i].map(payment));
    eq(paidNeeds(pairs), n.good, 'the needs paid = the requests that succeeded');
    eq(balance(ctx.cash), start - n.good * 5, 'the account paid exactly those');
    assertParty('pfd1 11');
    allGood(n);
  });

  await s.proof(12, `two needs payments and an edit of the account at once, ${EDIT_ROUNDS} rounds: all succeed, no deadlock`, async () => {
    await fresh();
    const pairs = await needPairs(EDIT_ROUNDS);
    const start = balance(ctx.cash);
    const edit = (i) => ({
      method: 'PUT', path: `/api/finance/accounts/${ctx.cash}`, token: fm,
      body: editBody(ctx.cashName, GEN, 5000, ctx.cashOpened, `KPROOF ${i + 1}`), good: (r) => r.status === 204,
    });
    const n = await race('12 two needs payments and an account edit at once', EDIT_ROUNDS, (i) => [...pairs[i].map(payment), edit(i)]);
    eq(balance(ctx.cash), start - paidNeeds(pairs) * 5, 'the account paid exactly the needs that were paid');
    allGood(n);
  });

  await s.proof(13, 'after the races: every ledger row in its document\'s fund; the balance, loan and party checks return 0 rows', async () => {
    assertFunds('pfd1 13');
    assertLoanConsistent('pfd1 13');
    assertParty('pfd1 13');
  });

  return s.results;
}
