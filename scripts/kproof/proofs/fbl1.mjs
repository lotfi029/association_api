// FBL1 (association_docs#134): a fund's balance is the sum of its OWN movements, bank and cash by the type of the account each
// one is on. Before, it was the sum of its accounts' balances. Proofs:
//   0  setup: funds A and B, each account with movements of its own fund only; a store order paid by A and a kitchen order paid by B
//   1  EVERY fund of the database, on every route: the figure = the OLD way (sum of its accounts' balances, per type), in SQL
//   2  a user limited to fund A: the same funds and figures as before, fund B is 404 or empty
//   3  balances on a past date = the statement's opening the day after
//   4  accounts with movements of two funds: each fund shows its own part, exact figures, the same on every route
//   5  per account: the parts add up to the account's balance; without a fund the movement report gives the account's own
//   6  users limited to A and to B: their fund's figures, the same as for the user with all funds; the other fund isn't named
//   7  an account with money can't be stopped (409); a stopped one at 0 still counts for the two funds whose parts it holds
//   8  the funds list, the home and the balances run the same number of SQL statements for one fund and for many
//   9  the money checks
//
// Routes: funds list, one fund, finance home, balances (all and one fund), fund statement, cash and bank movement, kitchen report,
// position report, a purchase order's money. The kitchen's own fund route is gone (410 Kitchen.RouteGone). What the other modules'
// windows show of a fund (/fund-check, from the same reader as the purchase order's money) is proved by fck1.
//
// The two-fund accounts are made as acw1 makes them: the account starts in fund B, fund B's documents are posted through the
// API, one UPDATE gives the ACCOUNT to fund A, fund A's documents are posted through the API. Funds touched by such an account (of
// this run or an earlier one) have no "old way" figure: proof 1 compares them with their movements instead, and counts them.
//
// Users: kproof.financemanager (all funds) and two fresh finance managers without Finance.Funds.AllFunds, one per fund.
import { existsSync, readFileSync, statSync } from 'node:fs';
import { join } from 'node:path';
import { API_URL } from '../../lib/ams-client.mjs';
import { api, dayOffset, eq, log, ok, REPO, sleep, sql, sql1, suite, today, userToken } from './lib.mjs';
import { assertBalanced, balanceOf, createAccount, expectError, expense, financeFixture, FUND, income, serveModule, setFundAccess, sqlScript, submit, fundOf } from './finlib.mjs';
import { parseCsv } from './csv1.mjs';
import { newUser } from './rvlib.mjs';

const Rp = '/api/finance/reports';
const round = (x) => Math.round(Number(x) * 100) / 100;
const total = (rows, of) => round(rows.reduce((n, r) => n + Number(of(r)), 0));
const split = (rows, of) => ({ cash: total(rows.filter((r) => r.type === 'Cash'), of), bank: total(rows.filter((r) => r.type === 'Bank'), of) });

/** «fund | cash | bank» rows of a query -> Map(fund -> { cash, bank }). */
const figuresOf = (query) => new Map(sql(query).split('\n').filter(Boolean).map((line) => {
  const [fund, cash, bank] = line.split(' | ');
  return [fund, { cash: round(cash), bank: round(bank) }];
}));
/** The figure before this change: the sum of the fund's accounts' balances, by the account's type. */
const oldWay = () => figuresOf(`select "FundId", coalesce(sum("Balance") filter (where "Type" = 1), 0), coalesce(sum("Balance") filter (where "Type" = 2), 0)
  from fin."FinancialAccounts" group by "FundId"`);
const movements = () => figuresOf(`select l."FundId", coalesce(sum(l."Amount") filter (where a."Type" = 1), 0), coalesce(sum(l."Amount") filter (where a."Type" = 2), 0)
  from fin."MoneyLedger" l join fin."FinancialAccounts" a on a."Id" = l."AccountId" group by l."FundId"`);
/** Funds that share an account: either side of a movement whose fund is not its account's. */
const sharing = () => new Set(sql(`select l."FundId" from fin."MoneyLedger" l join fin."FinancialAccounts" a on a."Id" = l."AccountId" where a."FundId" <> l."FundId"
  union select a."FundId" from fin."MoneyLedger" l join fin."FinancialAccounts" a on a."Id" = l."AccountId" where a."FundId" <> l."FundId"`).split('\n').filter(Boolean));

export default async function fbl1(f) {
  const s = suite('fbl1');
  const { admin } = f.tokens;
  const { tag } = f;
  const fm = (await financeFixture(f)).tokens.financemanager;
  const ctx = { orders: new Map(), giveBack: [] };
  const from = dayOffset(-30);
  const to = today();

  const posted = async (id) => { await submit(fm, id); return id; };
  const take = async (accountId, amount, day, fundId) => posted(await income(fm, { accountId, fundId, amount, date: dayOffset(day) }));
  const spend = async (accountId, amount, day, fundId) => posted(await expense(fm, { accountId, fundId, amount, date: dayOffset(day) }));
  const account = (name, fundId, opening = 0, type = 'Cash') => createAccount(fm, {
    nameAr: `KPROOF-FBL1 ${name} ${tag}`, type, fundId, opening, date: dayOffset(-20), accountNumber: `FBL1-${tag}` });
  const limitedTo = async (fund) => {
    const u = await newUser(admin, 'fbl1scoped', ['FinanceManager']);
    await api('POST', `/api/employees/${u.id}/permissions/deny`, admin,
      { permission: 'Finance.Funds.AllFunds', reason: `KPROOF FBL1 ${tag}`, expiresAt: null }, [200, 204]);
    await setFundAccess(admin, fund, u.id, true);
    return { ...u, token: await userToken(admin, u) }; // the denied permission leaves the token on a new sign-in
  };

  /** The answers that hold many funds at once, read one time for all of them. */
  const listsFor = async (token) => ({
    funds: await api('GET', '/api/finance/funds?includeInactive=true', token),
    home: await api('GET', '/api/finance/dashboard', token),
    balances: await api('GET', `${Rp}/balances`, token),
    position: await api('GET', `${Rp}/position`, token),
  });

  /** One fund's figure on every route: [route, { cash, bank } and / or { total }]. A fund with no account and no movement is not
   * on the home or in the balances: `absent` says so. */
  const routesOf = async (fund, token, lists) => {
    const row = lists.funds.find((x) => x.id === fund);
    const one = await api('GET', `/api/finance/funds/${fund}`, token);
    const home = lists.home.funds.find((x) => x.fundId === fund);
    const all = lists.balances.funds.find((x) => x.fundId === fund);
    const [only] = (await api('GET', `${Rp}/balances?fundId=${fund}`, token)).funds;
    const statement = await api('GET', `${Rp}/fund-statement?fundId=${fund}&from=${from}&to=${to}`, token);
    const cash = await api('GET', `${Rp}/cash-movement?from=${from}&to=${to}&fundId=${fund}`, token);
    const bank = await api('GET', `${Rp}/bank-movement?from=${from}&to=${to}&fundId=${fund}`, token);
    const kitchen = await api('GET', `${Rp}/kitchen?from=${from}&to=${to}&fundId=${fund}`, token);
    const position = lists.position.funds.find((x) => x.fundId === fund);
    const none = { cash: 0, bank: 0, total: 0, accounts: [] };
    const routes = [
      ['funds list', { cash: row.cashBalance, bank: row.bankBalance, total: row.balance }],
      ['one fund', { cash: one.cashBalance, bank: one.bankBalance, total: one.balance }],
      ...[['finance home', home], ['balances', all], ['balances of the fund', only]].flatMap(([name, x]) => [
        [name, x ?? none],
        [`${name}: its accounts`, split((x ?? none).accounts, (a) => a.balance)],
      ]),
      ['fund statement: closing', { total: statement.closing }],
      ['fund statement: its accounts', split(statement.accounts, (a) => a.closing)],
      ['cash and bank movement', { cash: cash.closing, bank: bank.closing }],
      ['kitchen report', { total: kitchen.balance }],
      ['position report', { total: position?.cash ?? 0 }],
    ];
    return { routes, absent: [home, all, only].map((x) => !x) };
  };
  /** The balance shown on a purchase order the fund pays (admin: the order's warehouse scope is not what is proved here). */
  const orderRoute = async (fund) =>
    ['purchase order', { total: (await api('GET', `/api/inventory/purchase-orders/${ctx.orders.get(fund)}/money`, admin)).fundBalance }];

  const agree = (name, routes, { cash, bank }) => {
    for (const [route, x] of routes) {
      if (x.cash !== undefined) eq(x.cash, cash, `${name}, ${route}: cash`);
      if (x.bank !== undefined) eq(x.bank, bank, `${name}, ${route}: bank`);
      if (x.total !== undefined) eq(x.total, round(cash + bank), `${name}, ${route}: total`);
    }
    return routes.length;
  };
  /** The exact figures of A and B on every route, the reference SQL included. */
  const exact = async (a, b) => {
    const lists = await listsFor(fm);
    const reference = movements();
    for (const [name, fund, x] of [['A', ctx.A, a], ['B', ctx.B, b]]) {
      const routes = [...(await routesOf(fund, fm, lists)).routes, await orderRoute(fund), ['SQL', reference.get(fund)]];
      log(`  ${name}: cash ${x.cash}, bank ${x.bank} on ${agree(name, routes, x)} figures`);
    }
  };

  await s.proof(0, 'setup: funds A and B with their own accounts, a purchase order paid by each (A serves the store, B the kitchen)', async () => {
    const fund = async (letter) => (await api('POST', '/api/finance/funds', fm,
      { code: `FBL${letter}${tag}`.slice(0, 20), nameAr: `KPROOF-صندوق FBL1 ${letter} ${tag}`, notes: null }, [201])).id;
    ctx.A = await fund('A');
    ctx.B = await fund('B');
    ctx.cashA = await account('خزينة أ', ctx.A, 1000);
    ctx.bankA = await account('بنك أ', ctx.A, 500, 'Bank');
    ctx.cashB = await account('خزينة ب', ctx.B, 50);
    await take(ctx.cashA, 30, -10);
    await posted((await api('POST', '/api/finance/transfers', fm, {
      date: dayOffset(-9), amount: 130, fundId: fundOf(ctx.cashA), fromAccountId: ctx.cashA, toAccountId: ctx.bankA, paymentMethod: null, reference: null, notes: 'KPROOF' }, [201])).id);

    for (const [letter, fundId, module] of [['A', ctx.A, 'Inventory'], ['B', ctx.B, 'Kitchen']]) {
      const warehouseId = (await api('POST', '/api/inventory/warehouses', admin, {
        code: null, nameAr: `KPROOF-مخزن FBL1 ${letter} ${tag}`, warehouseType: 'Main', categoryId: '0193a000-0000-7000-8000-00000000c001',
        address: null, notes: 'KPROOF' })).id;
      if (module === 'Kitchen') await api('POST', '/api/kitchen/warehouses', admin, { warehouseId, makeDefault: false });
      ctx.giveBack.push(await serveModule(admin, fundId, module));
      const order = (await api('POST', '/api/inventory/purchase-orders', admin, { warehouseId, supplierId: f.ids.vendor, notes: 'KPROOF FBL1' })).id;
      eq((await api('GET', `/api/inventory/purchase-orders/${order}/money`, admin)).fundId, fundId, `the order of ${letter} is paid by its fund`);
      ctx.orders.set(fundId, order);
    }
    ctx.limitedA = await limitedTo(ctx.A);
    await exact({ cash: 900, bank: 630 }, { cash: 50, bank: 0 });
  });

  await s.proof(1, 'Every fund, every route: cash, bank and total = the sum of its accounts\' balances, the way it was before', async () => {
    const before = oldWay();
    const now = movements();
    const shared = sharing();
    const lists = await listsFor(fm);
    const ids = sql('select "Id" from fin."Funds" order by "Code"').split('\n');
    eq(lists.funds.map((x) => x.id).sort().join(), [...ids].sort().join(), 'the list holds every fund');
    ok(!shared.has(ctx.A) && !shared.has(ctx.B), 'this run\'s funds share no account yet');
    let figures = 0;
    for (const fund of ids) {
      const row = lists.funds.find((x) => x.id === fund);
      const expected = (shared.has(fund) ? now : before).get(fund) ?? { cash: 0, bank: 0 };
      const { routes, absent } = await routesOf(fund, fm, lists);
      if (ctx.orders.has(fund)) routes.push(await orderRoute(fund));
      figures += agree(row.nameAr, routes, expected);
      const known = now.has(fund);
      ok(absent.every((x) => x === !known), `${row.nameAr}: on the home and in the balances exactly when it has a movement`);
      eq(row.accountCount, Number(sql1(`select count(*) from (select 1 from fin."MoneyLedger" where "FundId" = '${fund}' group by "AccountId" having sum("Amount") <> 0) x`)), `${row.nameAr}: its number of accounts`);
    }
    const sumOf = (key) => total([...before.values()], (x) => x[key]);
    for (const [name, r] of [['finance home', lists.home], ['balances', lists.balances]]) {
      eq(r.cashTotal, sumOf('cash'), `${name}: all cash = every cash account`);
      eq(r.bankTotal, sumOf('bank'), `${name}: all bank = every bank account`);
    }
    log(`  ${ids.length} funds, ${figures} figures; ${shared.size} funds share an account and were compared with their movements`);
  });

  await s.proof(2, 'A user limited to fund A: the same fund and figures as with all funds; fund B is 404 or empty', async () => {
    const { token } = ctx.limitedA;
    const mine = await listsFor(token);
    const shown = [['list', mine.funds.map((x) => x.id)], ['home', mine.home.funds.map((x) => x.fundId)],
      ['balances', mine.balances.funds.map((x) => x.fundId)], ['position', mine.position.funds.map((x) => x.fundId)]];
    for (const [name, rows] of shown) eq(rows.join(), ctx.A, `${name}: only fund A`);
    const all = await routesOf(ctx.A, fm, await listsFor(fm));
    eq(JSON.stringify((await routesOf(ctx.A, token, mine)).routes), JSON.stringify(all.routes), 'every figure of fund A');
    eq(`${mine.home.cashTotal} ${mine.home.bankTotal} ${mine.balances.total}`, '900 630 1530', 'the totals are fund A\'s');

    await expectError('GET', `/api/finance/funds/${ctx.B}`, token, undefined, 404, 'Finance.FundNotFound');
    await expectError('GET', `${Rp}/fund-statement?fundId=${ctx.B}&from=${from}&to=${to}`, token, undefined, 404, 'Finance.FundNotFound');
    await expectError('GET', `${Rp}/kitchen?fundId=${ctx.B}&from=${from}&to=${to}`, token, undefined, 404, 'Finance.FundNotFound');
    eq((await api('GET', `${Rp}/balances?fundId=${ctx.B}`, token)).funds.length, 0, 'balances of fund B');
    const movement = await api('GET', `${Rp}/cash-movement?fundId=${ctx.B}&from=${from}&to=${to}`, token);
    eq(`${movement.accounts.length} ${movement.closing}`, '0 0', 'cash movement of fund B');
  });

  /** Balances on `day` = the opening of a statement and of the movement reports that start the day after. */
  const onDate = async (fund, day, expected) => {
    const [b] = (await api('GET', `${Rp}/balances?fundId=${fund}&asOf=${dayOffset(day)}`, fm)).funds;
    const after = `from=${dayOffset(day + 1)}&to=${to}&fundId=${fund}`;
    const r = await api('GET', `${Rp}/fund-statement?${after}`, fm);
    const cash = await api('GET', `${Rp}/cash-movement?${after}`, fm);
    const bank = await api('GET', `${Rp}/bank-movement?${after}`, fm);
    log(`  day ${day}: cash ${b.cash}, bank ${b.bank}; the statement opens at ${r.opening}`);
    eq(`${b.cash} ${b.bank} ${b.total}`, `${expected.cash} ${expected.bank} ${round(expected.cash + expected.bank)}`, `balances on ${day}`);
    eq(r.opening, b.total, `statement opening after ${day}`);
    eq(`${cash.opening} ${bank.opening}`, `${b.cash} ${b.bank}`, `movement openings after ${day}`);
    eq(round(r.opening + r.newAccountOpenings + r.income - r.expense + r.transfersIn - r.transfersOut + r.adjustmentsIn - r.adjustmentsOut
      + r.reversalsIn - r.reversalsOut), r.closing, 'the statement adds up');
  };

  await s.proof(3, 'Balances on a past date = the statement\'s and the movement reports\' opening the day after', async () => {
    await onDate(ctx.A, -12, { cash: 1000, bank: 500 });
    await onDate(ctx.A, -10, { cash: 1030, bank: 500 });
    await onDate(ctx.B, -12, { cash: 50, bank: 0 });
  });

  await s.proof(4, 'Accounts with movements of A and B: each fund shows its own part, exact and equal on every route', async () => {
    ctx.sharedCash = await account('خزينة مشتركة', ctx.B);
    ctx.sharedBank = await account('بنك مشترك', ctx.B, 0, 'Bank');
    ctx.box = await account('خزينة تفرغ', ctx.B);
    await take(ctx.sharedCash, 1000, -14);
    await spend(ctx.sharedCash, 300, -6);
    await take(ctx.sharedBank, 400, -14);
    await take(ctx.box, 100, -14);
    await take(ctx.sharedCash, 200, -8, ctx.A);
    await take(ctx.sharedBank, 60, -8, ctx.A);
    await spend(ctx.box, 100, -8, ctx.A);
    eq([ctx.sharedCash, ctx.sharedBank, ctx.box].map(balanceOf).join(), '900,460,0', 'the accounts\' own balances');
    // A: 900 + 200 - 100 cash, 630 + 60 bank. B: 50 + 700 + 100 cash, 400 bank. The old way would give A 1800 / 1090 and B 50 / 0.
    await exact({ cash: 1000, bank: 690 }, { cash: 850, bank: 400 });
    await onDate(ctx.A, -12, { cash: 1000, bank: 500 });
    await onDate(ctx.A, -7, { cash: 1000, bank: 690 });
    await onDate(ctx.B, -12, { cash: 1150, bank: 400 });
  });

  const parts = (rows, of) => rows.map((a) => `${a.accountId} ${Number(of(a))}`).sort().join('\n');
  await s.proof(5, 'Per account: each fund\'s part on it, the parts add up to its balance; the movement report without a fund gives the account\'s own', async () => {
    const expected = new Map([
      [ctx.A, [[ctx.cashA, 900], [ctx.bankA, 630], [ctx.sharedCash, 200], [ctx.sharedBank, 60], [ctx.box, -100]]],
      [ctx.B, [[ctx.cashB, 50], [ctx.sharedCash, 700], [ctx.sharedBank, 400], [ctx.box, 100]]],
    ]);
    const home = await api('GET', '/api/finance/dashboard', fm);
    const balances = await api('GET', `${Rp}/balances`, fm);
    for (const [fund, rows] of expected) {
      const text = rows.map(([id, n]) => `${id} ${n}`).sort().join('\n');
      eq(parts(home.funds.find((x) => x.fundId === fund).accounts, (a) => a.balance), text, 'finance home');
      eq(parts(balances.funds.find((x) => x.fundId === fund).accounts, (a) => a.balance), text, 'balances');
      const { accounts } = await api('GET', `${Rp}/fund-statement?fundId=${fund}&from=${from}&to=${to}`, fm);
      eq(parts(accounts, (a) => a.closing), text, 'fund statement');
      const moved = [];
      for (const kind of ['cash', 'bank']) moved.push(...(await api('GET', `${Rp}/${kind}-movement?fundId=${fund}&from=${from}&to=${to}`, fm)).accounts);
      eq(parts(moved, (a) => a.closing), text, 'cash and bank movement');
      ok([...accounts, ...moved].every((a) => a.fundId === fund && round(a.opening + a.in - a.out) === round(a.closing)), 'each line carries the fund asked for and adds up');
    }
    for (const id of [ctx.cashA, ctx.bankA, ctx.cashB, ctx.sharedCash, ctx.sharedBank, ctx.box]) {
      const sum = total(balances.funds.flatMap((x) => x.accounts).filter((a) => a.accountId === id), (a) => a.balance);
      eq(sum, balanceOf(id), 'the parts of an account add up to its balance');
    }

    for (const [kind, type, id, own] of [['cash', 1, ctx.sharedCash, '0 1200 300 900 3'], ['bank', 2, ctx.sharedBank, '0 460 0 460 2']]) {
      const all = await api('GET', `${Rp}/${kind}-movement?from=${from}&to=${to}`, fm);
      const lines = all.accounts.filter((a) => a.accountId === id);
      eq(lines.map((a) => `${a.opening} ${a.in} ${a.out} ${a.closing} ${a.rows}`).join(';'), own, `${kind} movement without a fund: one line, the account's own figures`);
      eq(all.closing, Number(sql1(`select sum("Balance") from fin."FinancialAccounts" where "Type" = ${type}`)), `all ${kind} accounts`);
    }

    const res = await fetch(`${API_URL}${Rp}/balances?fundId=${ctx.B}&format=csv`, { headers: { Authorization: `Bearer ${fm}` } });
    eq(res.status, 200, 'the CSV');
    const rows = parseCsv(await res.text()).filter((r) => r[0] === `KPROOF-صندوق FBL1 B ${tag}`);
    eq(rows.map((r) => Number(r[5])).sort((a, b) => a - b).join(), '50,100,400,700,1250', 'the CSV: B\'s parts and their total');
  });

  await s.proof(6, 'Users limited to A and to B see their fund\'s part, as with all funds; no answer names the other fund', async () => {
    ctx.limitedB = await limitedTo(ctx.B);
    const all = await listsFor(fm);
    for (const [name, fund, user, other, otherLetter] of [['A', ctx.A, ctx.limitedA, ctx.B, 'B'], ['B', ctx.B, ctx.limitedB, ctx.A, 'A']]) {
      const mine = await listsFor(user.token);
      eq(JSON.stringify(mine.funds), JSON.stringify(all.funds.filter((x) => x.id === fund)), `${name}: the funds list`);
      eq(JSON.stringify(mine.home.funds), JSON.stringify(all.home.funds.filter((x) => x.fundId === fund)), `${name}: the home`);
      eq(JSON.stringify(mine.balances.funds), JSON.stringify(all.balances.funds.filter((x) => x.fundId === fund)), `${name}: the balances`);
      const seen = [mine];
      const reports = ['fund-statement', 'cash-movement', 'bank-movement', 'kitchen'].map((r) => `${Rp}/${r}?fundId=${fund}&from=${from}&to=${to}`);
      for (const path of [`/api/finance/funds/${fund}`, ...reports]) {
        const answer = await api('GET', path, user.token);
        eq(JSON.stringify(answer), JSON.stringify(await api('GET', path, fm)), `${name}: ${path}`);
        seen.push(answer);
      }
      const otherName = `KPROOF-صندوق FBL1 ${otherLetter} ${tag}`;
      ok(all.funds.some((x) => x.id === other && x.nameAr === otherName), 'the searched id and name are real');
      const text = JSON.stringify(seen);
      ok(!text.includes(other) && !text.includes(otherName), `${name}: the other fund is not in any answer`);
    }
  });

  await s.proof(7, 'An account with money can\'t be stopped; a stopped one at 0 still holds the parts of A (-100) and B (100) on every route', async () => {
    await expectError('POST', `/api/finance/accounts/${ctx.sharedCash}/status`, fm, { isActive: false }, 409, 'Finance.AccountNotEmpty');
    await api('POST', `/api/finance/accounts/${ctx.box}/status`, fm, { isActive: false }, [204]);
    eq(sql1('select count(*) from fin."FinancialAccounts" where not "IsActive" and "Balance" <> 0'), '0', 'stopped accounts that hold money');
    await exact({ cash: 1000, bank: 690 }, { cash: 850, bank: 400 });
  });

  await s.proof(8, 'The funds list, the home and the balances run the same number of SQL statements for one fund and for many', async () => {
    const path = process.env.AMS_API_LOG ?? `${process.env.HOME}/ams-api.log`;
    if (!existsSync(path)) {
      log(`fbl1 8: SKIP - no API log at ${path} (the count reads EF's Executed DbCommand lines)`);
      return;
    }
    // As nwf 65: Serilog's line where it is written, else the console provider's (a test stack); the outbox poller is left out.
    const SERILOG = { command: /\[\d\d:\d\d:\d\d INF\] Executed DbCommand \(/, next: /\[\d\d:\d\d:\d\d / };
    const CONSOLE = { command: /^(?:[\dT:.-]+Z)?info: Microsoft\.EntityFrameworkCore\.Database\.Command\[\d+\]\r?\n\s+Executed DbCommand \(/m, next: /^(?:[\dT:.-]+Z)?[a-z]{4}: /m };
    const statements = async (route) => {
      let best = Infinity;
      for (let i = 0; i < 3; i += 1) {
        const start = statSync(path).size;
        await api('GET', route, ctx.limitedA.token);
        await sleep(400);
        const chunk = readFileSync(path).subarray(start).toString('utf8');
        const form = SERILOG.command.test(chunk) ? SERILOG : CONSOLE;
        best = Math.min(best, chunk.split(form.command).slice(1).filter((c) => !/outbox_messages|inbox_messages/.test(c.split(form.next)[0])).length);
      }
      return best;
    };
    const ROUTES = ['/api/finance/funds?includeInactive=true', '/api/finance/dashboard', `${Rp}/balances`];
    const count = async () => {
      const n = [];
      for (const route of ROUTES) n.push(await statements(route));
      return n;
    };
    const funds = async () => (await api('GET', ROUTES[0], ctx.limitedA.token)).length;
    eq(await funds(), 1, 'one fund');
    const few = await count();
    // The fund access is read on each request, so the same sign-in sees them at once.
    for (const fund of [ctx.B, FUND.general(), FUND.kitchen(), FUND.loan()].filter(Boolean)) await setFundAccess(admin, fund, ctx.limitedA.id, true);
    const n = await funds();
    ok(n >= 4, `many funds (${n})`);
    const many = await count();
    ROUTES.forEach((route, i) => log(`  ${route}: 1 fund ${few[i]} statements, ${n} funds ${many[i]}`));
    ok(few.every((x) => x > 0), 'the log shows the commands');
    eq(many.join(), few.join(), 'the same number of statements');
  });

  await s.proof(9, 'Money checks: every balance = its movements, and the party ledger agrees with the money ledger', async () => {
    assertBalanced('end of fbl1');
    eq(sqlScript(readFileSync(join(REPO, 'scripts', 'kproof', 'sql', 'fin_party_check.sql'), 'utf8')), '', 'fin_party_check.sql');
    for (const back of ctx.giveBack) await back();
  });

  return s.results;
}
