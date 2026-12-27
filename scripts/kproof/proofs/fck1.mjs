// FCK1 (association_docs#138): before a module sends money to Finance, its own window shows what the fund has, what already waits
// to leave it and what is missing. A warning only: nothing is refused. Four records, each on its own route + /fund-check: a store
// purchase order, a kitchen purchase order (the same route), a family's money need, a sponsorship's cash order. Proofs:
//   0  setup: fund A with 1000, fund B; of each record one that fits and one that is large, all paid by fund A, but the sponsorship's:
//      its orders are paid by its own pocket (association_docs#221), which has 400
//   1  nothing waits: balance 1000, waiting 0, the exact missing amount of each record
//   2  waiting = the Draft expenses and the transfers to another fund; not an income, not a transfer inside the fund
//   3  no route takes an amount, a fund or a source from the request: the answer stays the saved record's
//   4  a user of each module without Finance.Transactions.View: no figure of the fund anywhere, only enough / not enough
//   5  a finance user limited to fund B: the same, and on the order's /money; with fund A added they see every figure
//   6  a need's own waiting expense is not counted twice; the other need in the same expense stays counted; the check reads one
//      moment: an expense that appears or goes while it reads is counted in both sums or in neither
//   7  a sponsorship order's own waiting expense is not counted twice; once posted there is nothing to check
//   8  a partly received order: only what remains is checked, and the received part's waiting expense stays counted, once
//   9  404 out of the caller's reach (a hidden health need, a stock need for a money-only reader, an unknown id); 403 without the permission
//   10 204 when there is nothing to check
//   11 a Draft reversal waits too when it takes money out: of an income, and of a transfer out of the fund that received it
//   12 the money checks
//   13 (4 and 5) the sponsorship's window and report: the fund's own balance beside what is left of the collected, null as above
// Not proved here: a goods order of a sponsorship and a record without a fund (both 204).
//
// The sponsor's first payment is posted in the pocket (400); the second stays a Draft income on purpose: Finance then has an income
// still waiting, which is not money that leaves the fund.
import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { psqlSpawn } from '../../lib/psql.mjs';
import { api, DB, eq, fail, log, REPO, sql1, suite, today, userToken, waitFor } from './lib.mjs';
import {
  assertBalanced, categoryId, createAccount, expectError, expense, financeFixture, grantPermission, income, postSpnPayment, reverse, setFundAccess,
  pocketOf, sqlScript, submit, fundOf, fundTransfer, serveModule,
} from './finlib.mjs';
import { newUser } from './rvlib.mjs';

const POS = '/api/inventory/purchase-orders';
const ORDERS = '/api/spn/orders';
const NEEDS = '/api/needs';
const ROOT = { medical: '0f1c0205-0000-7000-8000-000001000000', appliances: '0f1c0205-0000-7000-8000-000003000000' };
const NOWHERE = '00000000-0000-4000-8000-000000000138';
const FIELDS = 'amount balance enough fundId fundNameAr isActive missing waiting';

export default async function fck1(f) {
  const s = suite('fck1');
  const { admin, km, sk, hr } = f.tokens;
  const { tag } = f;
  const fm = (await financeFixture(f)).tokens.financemanager;
  const ctx = {};
  const note = `KPROOF FCK1 ${tag}`;

  // ---------- helpers ----------
  /** Fund A pays for every record here, but a fund serves one module: it is given the record's module before the record is read. */
  const serve = async (module) => {
    if (ctx.serves === module) return;
    await ctx.giveBack?.();
    ctx.giveBack = await serveModule(admin, ctx.A, module);
    ctx.serves = module;
  };
  const payFor = (path) => (path.startsWith(NEEDS) ? serve('Needs')
    : path.startsWith(POS) ? serve([ctx.path.kitchen, ctx.path.kitchenLarge].includes(path) ? 'Kitchen' : 'Inventory') : undefined);
  const check = async (path, token = admin, query = '') => (await payFor(path), api('GET', `${path}/fund-check${query}`, token, undefined, [200]));
  const nothing = async (path, what) => (await payFor(path), eq(await api('GET', `${path}/fund-check`, admin, undefined, [204]), null, `${what}: 204, no body`));
  /** «amount balance waiting missing enough» of a record, compared as one text. */
  const figures = async (name, expected, token = admin) => {
    const r = await check(ctx.path[name], token);
    const got = [r.amount, r.balance, r.waiting, r.missing, r.enough].join(' ');
    log(`  ${name}: ${got}`);
    eq(got, expected, `${name}: amount balance waiting missing enough`);
    eq(`${r.fundId} ${r.fundNameAr} ${r.isActive}`, name.startsWith('spn') ? `${ctx.P} ${ctx.nameP} true` : `${ctx.A} ${ctx.nameA} true`, `${name}: the fund`);
  };
  /** No figure of the fund: the three are null, and the only number the answer may hold is the record's own amount. */
  const hidden = async (name, token, { enough, amount }) => {
    const r = await check(ctx.path[name], token);
    log(`  ${name}: ${JSON.stringify(r)}`);
    eq(Object.keys(r).sort().join(' '), FIELDS, `${name}: the fields`);
    eq(`${r.balance} ${r.waiting} ${r.missing}`, 'null null null', `${name}: null, never 0`);
    eq(r.enough, enough, `${name}: enough`);
    eq(String(r.amount), String(amount), `${name}: the record's amount`);
    eq(Object.keys(r).filter((k) => typeof r[k] === 'number').join(), amount === null ? '' : 'amount', `${name}: no other number`);
  };
  const orderOf = async (warehouseId, lines, token = admin) => {
    const { id } = await api('POST', POS, token, { warehouseId, supplierId: f.ids.vendor, notes: note }, [201]);
    for (const [productId, quantity] of lines) await api('POST', `${POS}/${id}/lines`, token, { productId, quantity, notes: null, uomId: null }, [201]);
    return id;
  };
  const selectable = (root) => sql1(`select c."Id" from ben."NeedCategories" c join ben."NeedCategories" p on p."Id" = c."ParentId"
    where c."IsSelectable" and c."IsActive" and (p."Id" = '${root}' or p."ParentId" = '${root}') order by c."Id" limit 1`);
  const need = async (o) => (await api('POST', `/api/families/${f.ids.beneficiary}/needs`, admin, {
    beneficiaryId: null, categoryId: selectable(ROOT.appliances), kind: 'Finance', itemId: null, quantity: null, warehouseId: null, receiverName: null,
    receiverNationalId: null, receiverPhone: null, periodType: null, amount: null, accountId: null, expenseCategoryId: null, description: note,
    priority: null, neededBy: null, notes: null, ...o }, [201])).id;
  const moneyNeed = (amount, o = {}) => need({ amount, accountId: ctx.cash, expenseCategoryId: categoryId('NEED-AID'), ...o });
  const transfer = (fromAccountId, toAccountId, amount) => api('POST', '/api/finance/transfers', fm, {
    date: today(), amount, fundId: fundOf(fromAccountId), fromAccountId, toAccountId, paymentMethod: null, reference: null, notes: note }, [201]);
  /** A fresh person with these roles and permissions; a permission reaches the token on a new sign-in. */
  const person = async (label, roles, permissions) => {
    const u = await newUser(admin, label, roles);
    for (const p of permissions) await grantPermission(admin, u, p);
    return permissions.length ? { ...u, token: await userToken(admin, u) } : u;
  };

  await s.proof(0, 'setup: fund A with 1000, fund B; a store order, a kitchen order, a money need and a sponsorship order, small and large', async () => {
    const fund = async (letter) => (await api('POST', '/api/finance/funds', fm,
      { code: `FCK${letter}${tag}`.slice(0, 20), nameAr: `KPROOF-صندوق FCK1 ${letter} ${tag}`, notes: null }, [201])).id;
    ctx.A = await fund('A');
    ctx.B = await fund('B');
    ctx.nameA = `KPROOF-صندوق FCK1 A ${tag}`;
    await serve('Needs');
    const account = (name, fundId, opening = 0) => createAccount(fm, { nameAr: `KPROOF-FCK1 ${name} ${tag}`, fundId, opening });
    ctx.cash = await account('خزينة أ', ctx.A, 1000);
    ctx.cash2 = await account('خزينة أ الثانية', ctx.A);
    ctx.cashB = await account('خزينة ب', ctx.B);

    // An item whose last price is 10 (the estimate a new order line gets), and one never bought.
    ctx.item = await f.product('FCK1');
    ctx.unpriced = await f.product('FCK1 بلا سعر');
    await f.receipt(f.ids.main, [[ctx.item, 1, 10]]);
    const warehouse = async (name) => (await api('POST', '/api/inventory/warehouses', admin, {
      code: null, nameAr: `KPROOF-مخزن FCK1 ${name} ${tag}`, warehouseType: 'Main', categoryId: '0193a000-0000-7000-8000-00000000c001',
      address: null, notes: 'KPROOF' })).id;
    ctx.store = await warehouse('عام');
    const kitchen = await warehouse('مطبخ');
    await api('POST', '/api/kitchen/warehouses', admin, { warehouseId: kitchen, makeDefault: false });

    // A sponsorship with its own pocket: 400 a month, three months due; the sponsor paid 400 (posted) and 800 (a Draft income).
    const start = sql1(`select ((now() at time zone 'Africa/Cairo')::date - interval '2 month')::date`);
    const monthly = sql1(`select "Id" from spn."DurationTypes" where "Unit" = 3 and "Every" = 1 and "IsActive" limit 1`) || fail('no monthly duration type');
    const sp = (await api('POST', '/api/spn/sponsorships', admin, {
      type: 'Direct',
      sponsorship: { nameAr: `KPROOF-كفالة FCK1 ${tag}`, targetFamilies: null, startDate: start, endDate: null, notes: null },
      sponsor: { supplierId: f.ids.donor, share: 'Full', paysIn: 'Cash', durationTypeId: null, amount: null, startDate: start, endDate: null, notes: null },
    }, [201])).id;
    ctx.P = await pocketOf(sp);
    ctx.nameP = `KPROOF-كفالة FCK1 ${tag}`;
    const spnNeed = (await api('POST', `/api/spn/families/${f.ids.beneficiary}/needs`, admin, {
      need: { beneficiaryId: null, titleAr: `KPROOF مصروف FCK1 ${tag}`, kind: 'Repeating', nature: 'Cash', durationTypeId: monthly, dueDate: start,
        endDate: null, itemId: null, warehouseId: null, priceSource: 'Manual', notes: null },
      cost: { quantity: null, unitPrice: null, amount: 400 }, cashAlternative: null }, [201])).id;
    await api('POST', `/api/spn/needs/${spnNeed}/submit`, admin, undefined, [200]);
    await api('POST', `/api/spn/sponsorships/${sp}/activate`, admin, undefined, [204]);
    await api('POST', `/api/spn/sponsorships/${sp}/assignments`, admin, { needId: spnNeed, memberId: null, fromDate: start }, [201]);
    const memberId = (await api('GET', `/api/spn/sponsorships/${sp}`, admin)).members[0].id;
    const pay = async (amount) => {
      const { id } = await api('POST', `/api/spn/sponsorships/${sp}/payments`, admin, { memberId, amount, paidOn: today(), reference: note, notes: null }, [201]);
      await api('POST', `/api/spn/payments/${id}/confirm`, admin, undefined, [204]);
      return id;
    };
    await postSpnPayment(fm, await pay(400), ctx.cash);
    await pay(800);
    const dues = (await api('GET', `/api/spn/due?sponsorshipId=${sp}`, admin)).rows;
    eq(dues.length, 3, 'three months are due');
    const cashOrder = async (rows) => (await api('POST', ORDERS, admin, {
      sponsorshipId: sp, kind: 'Cash', rows: rows.map((r) => ({ assignmentId: r.assignmentId, day: r.day })), notes: note }, [201])).id;

    ctx.id = {
      store: await orderOf(ctx.store, [[ctx.item, 50]]),
      storeLarge: await orderOf(ctx.store, [[ctx.item, 150]]),
      kitchen: await orderOf(kitchen, [[ctx.item, 30]], km),
      kitchenLarge: await orderOf(kitchen, [[ctx.item, 90]], km),
      need: await moneyNeed(200),
      needLarge: await moneyNeed(1200),
      spn: await cashOrder(dues.slice(0, 1)),
      spnLarge: await cashOrder(dues.slice(1)),
    };
    const base = (name) => (name.startsWith('need') ? NEEDS : name.startsWith('spn') ? ORDERS : POS);
    ctx.path = Object.fromEntries(Object.entries(ctx.id).map(([name, id]) => [name, `${base(name)}/${id}`]));
    eq((await api('GET', ctx.path.kitchen, km)).toKitchen, true, 'the kitchen order is delivered to a kitchen warehouse');
  });

  await s.proof(1, 'Nothing waits: balance 1000, waiting 0; what fits misses 0, what is too large misses exactly the rest', async () => {
    await figures('store', '500 1000 0 0 true');
    await figures('storeLarge', '1500 1000 0 500 false');
    await figures('kitchen', '300 1000 0 0 true');
    await figures('kitchenLarge', '900 1000 0 0 true');
    await figures('need', '200 1000 0 0 true');
    await figures('needLarge', '1200 1000 0 200 false');
    await figures('spn', '400 400 0 0 true');
    await figures('spnLarge', '800 400 0 400 false');
  });

  const WAITING = {
    store: '500 1000 350 0 true', storeLarge: '1500 1000 350 850 false', kitchen: '300 1000 350 0 true', kitchenLarge: '900 1000 350 250 false',
    need: '200 1000 350 0 true', needLarge: '1200 1000 350 550 false', spn: '400 400 0 0 true', spnLarge: '800 400 0 400 false',
  };
  await s.proof(2, 'A Draft expense of 300 and a transfer of 50 to fund B wait: 350; an income and a transfer inside the fund are not counted', async () => {
    await expense(fm, { accountId: ctx.cash, amount: 300 });
    await figures('store', '500 1000 300 0 true');
    await fundTransfer(fm, { fundId: ctx.A, toFundId: ctx.B, accountId: ctx.cash, amount: 50 });
    await transfer(ctx.cash, ctx.cash2, 70);
    await income(fm, { accountId: ctx.cash, amount: 90 });
    for (const [name, expected] of Object.entries(WAITING)) await figures(name, expected);
  });

  await s.proof(3, 'No route takes an amount, a fund or a source from the request', async () => {
    for (const [name, path] of Object.entries(ctx.path)) {
      const saved = JSON.stringify(await check(path));
      for (const query of ['?amount=1', '?amount=999999', `?amount=1&fundId=${ctx.B}`, `?sourceId=${ctx.id.need}`]) {
        eq(JSON.stringify(await check(path, admin, query)), saved, `${name} with ${query}`);
      }
    }
  });

  await s.proof(4, 'A user of each module without Finance.Transactions.View: only enough / not enough, no figure of the fund', async () => {
    // The storekeeper: orders and needs, no money at all.
    await hidden('store', sk, { enough: true, amount: null });
    await hidden('storeLarge', sk, { enough: false, amount: null });
    await hidden('need', sk, { enough: true, amount: null });
    await hidden('needLarge', sk, { enough: false, amount: null });
    // The kitchen manager holds Kitchen.Costing.View: the order's own estimate, never the fund's figures.
    await hidden('kitchen', km, { enough: true, amount: 300 });
    await hidden('kitchenLarge', km, { enough: false, amount: 900 });
    // Someone who only receives the kitchen's purchases doesn't get the estimate either.
    const receiver = await person('fck1kitchen', [], ['Kitchen.Purchases.Receive']);
    await hidden('kitchen', receiver.token, { enough: true, amount: null });
    await hidden('kitchenLarge', receiver.token, { enough: false, amount: null });
    // Whoever reads a sponsorship order sees its total today, so the amount stays.
    ctx.officer = await person('fck1sponsor', ['SponsorshipOfficer'], []);
    await hidden('spn', ctx.officer.token, { enough: true, amount: 400 });
    await hidden('spnLarge', ctx.officer.token, { enough: false, amount: 800 });
    // Collected 1200 (400 of it posted), nothing spent; the pocket itself holds the 400.
    ctx.sponsorship = (await api('GET', ctx.path.spn, admin)).order.sponsorshipId;
    ctx.fundOf = async (token) => {
      const m = (await api('GET', `/api/spn/sponsorships/${ctx.sponsorship}/money`, token)).fund;
      const r = await api('GET', `/api/spn/reports/sponsorships/${ctx.sponsorship}`, token);
      return `${m.balance} ${m.realBalance} / ${r.fundBalance} ${r.realBalance}`;
    };
    eq(await ctx.fundOf(admin), '1200 400 / 1200 400', 'the sponsorship, every permission');
    eq(await ctx.fundOf(ctx.officer.token), '1200 null / 1200 null', 'the sponsorship officer: null, never 0');
  });

  await s.proof(5, 'A finance user limited to fund B: no figure of fund A, also on the order\'s /money; with access to fund A, every figure', async () => {
    const u = await newUser(admin, 'fck1scoped', ['FinanceManager']);
    await api('POST', `/api/employees/${u.id}/permissions/deny`, admin,
      { permission: 'Finance.Funds.AllFunds', reason: note, expiresAt: null }, [200, 204]);
    await grantPermission(admin, u, 'Inventory.PurchaseOrders.View');
    await setFundAccess(admin, ctx.B, u.id, true);
    ctx.limited = { ...u, token: await userToken(admin, u) };
    for (const [name, expected] of Object.entries(WAITING)) {
      const [amount, , , , enough] = expected.split(' ');
      await hidden(name, ctx.limited.token, { enough: enough === 'true', amount: Number(amount) });
    }
    const money = async (name, token) => {
      await payFor(ctx.path[name]);
      const m = await api('GET', `${ctx.path[name]}/money`, token);
      return `${m.fundNameAr} ${m.fundBalance} ${m.fundPendingExpenses} ${m.exceedsBalance}`;
    };
    eq(await money('storeLarge', admin), `${ctx.nameA} 1000 350 true`, 'the order\'s money, all funds');
    eq(await money('store', admin), `${ctx.nameA} 1000 350 false`, 'the order that fits');
    eq(await money('storeLarge', ctx.limited.token), `${ctx.nameA} null null true`, 'the order\'s money, limited to fund B');
    eq(await money('store', ctx.limited.token), `${ctx.nameA} null null false`, 'the order that fits, limited to fund B');

    eq(await ctx.fundOf(ctx.limited.token), '1200 null / 1200 null', 'the sponsorship, limited to fund B');

    // The fund access is read on each request, so the same sign-in has it at once.
    await setFundAccess(admin, ctx.A, ctx.limited.id, true);
    for (const [name, expected] of Object.entries(WAITING).filter(([n]) => !n.startsWith('spn'))) await figures(name, expected, ctx.limited.token);
    await hidden('spn', ctx.limited.token, { enough: true, amount: 400 });
    eq(await money('storeLarge', ctx.limited.token), `${ctx.nameA} 1000 350 true`, 'the order\'s money with fund A');
    await setFundAccess(admin, ctx.A, ctx.limited.id, false);
  });

  await s.proof(6, 'One Draft expense for two needs (200 + 100): each need leaves out its own part only; posted, there is nothing to check', async () => {
    const second = await moneyNeed(100);
    ctx.path.second = `${NEEDS}/${second}`;
    const clerk = await person('fck1clerk', [],
      ['Finance.Transactions.Create', 'Finance.Transactions.View', 'Finance.Funds.AllFunds', 'Inventory.Beneficiaries.View']);
    await serve('Needs');
    const r = await api('POST', '/api/finance/expenses/from-needs', clerk.token, { needIds: [ctx.id.need, second] }, [200]);
    eq(`${r.made.length} ${r.made[0]?.status}`, '1 Draft', `one Draft expense (refused: ${r.refused.map((x) => x.code).join() || 'none'})`);
    await figures('store', '500 1000 650 150 false');
    await figures('needLarge', '1200 1000 650 850 false');
    await figures('need', '200 1000 450 0 true');
    await figures('second', '100 1000 550 0 true');

    // One moment: the check has read what waits and is held before it reads the needs' own parts; meanwhile the expense goes.
    const flag = (on) => `update fin."FinancialTransactions" set "IsActive" = ${on} where "Id" = '${r.made[0].id}'`;
    const held = `select count(*) from pg_locks where relation = 'fin."TransactionNeeds"'::regclass and`;
    const holder = psqlSpawn(['-U', 'postgres', '-d', DB, '-v', 'ON_ERROR_STOP=1', '-Atc', `begin; lock table fin."TransactionNeeds" in access exclusive mode;
      do $w$ begin
        for i in 1..200 loop exit when (${held} not granted) > 0; perform pg_sleep(0.05); end loop;
        if (${held} not granted) = 0 then raise exception 'the check never waited'; end if;
        ${flag(false)};
      end $w$; commit;`]);
    const done = new Promise((resolve) => holder.on('exit', resolve));
    await waitFor(() => sql1(`${held} granted and mode = 'AccessExclusiveLock'`) !== '0', 'the holder has the table', 20000);
    try {
      await figures('need', '200 1000 450 0 true');
    } finally {
      eq(await done, 0, 'the holder');
      sql1(flag(true));
    }
    await figures('need', '200 1000 450 0 true');
    await submit(fm, r.made[0].id);
    await waitFor(() => sql1(`select count(*) from ben."Needs" where "Id" in ('${ctx.id.need}', '${second}') and "Status" = 2`) === '2', 'both needs completed');
    await nothing(ctx.path.need, 'a need whose expense is posted');
    await figures('store', '500 700 350 150 false');
  });

  await s.proof(7, 'An executed order\'s Draft expense of 400: the order leaves it out, every other record counts it; posted, there is nothing to check', async () => {
    await api('POST', `${ctx.path.spn}/execute`, ctx.officer.token, { accountId: null, consent: null }, [204]);
    // Before the outbox delivers the expense and after: the order's own money is counted once, so the answer is the same.
    await figures('spn', '400 400 0 0 true');
    await waitFor(() => sql1(`select 1 from fin."FinancialTransactions" where "SourceSponsorshipDocumentId" = '${ctx.id.spn}' and "Status" = 1`), 'the order\'s Draft expense');
    await figures('spn', '400 400 0 0 true');
    await figures('spnLarge', '800 400 400 800 false');
    await figures('store', '500 700 350 150 false');
    await postSpnPayment(fm, ctx.id.spn, ctx.cash);
    await nothing(ctx.path.spn, 'an order whose expense is posted');
    await figures('spnLarge', '800 0 0 800 false');
  });

  await s.proof(8, 'A store order of 50 with 20 received: 30 remain (300); the received part waits as an expense of 200 and is counted once', async () => {
    await api('PUT', `${ctx.path.store}/send`, admin, undefined, [204]);
    await serve('Inventory');
    await f.receipt(ctx.store, [[ctx.item, 20, 10]], { purchaseOrderId: ctx.id.store });
    await waitFor(() => sql1(`select 1 from fin."FinancialTransactions" where "SourcePurchaseOrderId" = '${ctx.id.store}' and "Status" = 1`), 'the receipt\'s Draft expense');
    await figures('store', '300 700 550 150 false');
    await figures('kitchen', '300 700 550 150 false');
  });

  await s.proof(9, '404 for what the caller can\'t reach, as the record\'s own read; 403 without its permission', async () => {
    const head = (await api('GET', `/api/families/${f.ids.beneficiary}/beneficiaries`, admin)).find((m) => m.isHead) ?? fail('the family has no head');
    const medical = `${NEEDS}/${await moneyNeed(10, { categoryId: selectable(ROOT.medical), beneficiaryId: head.id })}`;
    eq((await check(medical)).amount, 10, 'with Members.Health the health need is checked');
    await expectError('GET', medical, sk, undefined, 404, 'Need.NotFound');
    await expectError('GET', `${medical}/fund-check`, sk, undefined, 404, 'Need.NotFound');

    ctx.stock = `${NEEDS}/${await need({ kind: 'Inventory', itemId: ctx.item, quantity: 1 })}`;
    await expectError('GET', `${ctx.stock}/fund-check`, ctx.limited.token, undefined, 404, 'Need.NotFound');

    for (const base of [POS, NEEDS, ORDERS]) {
      const own = await expectError('GET', `${base}/${NOWHERE}`, admin, undefined, 404, null);
      await expectError('GET', `${base}/${NOWHERE}/fund-check`, admin, undefined, 404, own.title);
    }
    for (const name of ['store', 'needLarge', 'spnLarge']) await expectError('GET', `${ctx.path[name]}/fund-check`, hr, undefined, 403, null);
  });

  await s.proof(10, '204 when there is nothing to check: no price, no line, nothing left, cancelled, a stock need', async () => {
    await nothing(`${POS}/${await orderOf(ctx.store, [[ctx.unpriced, 5]])}`, 'an order without a price');
    await nothing(`${POS}/${await orderOf(ctx.store, [])}`, 'an order without a line');
    await nothing(ctx.stock, 'a stock need');
    await api('PUT', `${ctx.path.storeLarge}/cancel`, admin, { reason: note }, [204]);
    await nothing(ctx.path.storeLarge, 'a cancelled purchase order');
    await serve('Inventory');
    await f.receipt(ctx.store, [[ctx.item, 30, 10]], { purchaseOrderId: ctx.id.store });
    await nothing(ctx.path.store, 'an order received in full');
    await api('POST', `${ctx.path.needLarge}/cancel`, admin, { reason: note }, [204]);
    await nothing(ctx.path.needLarge, 'a cancelled need');
    await api('POST', `${ctx.path.spnLarge}/cancel`, admin, { reason: note }, [204]);
    await nothing(ctx.path.spnLarge, 'a cancelled sponsorship order');
    eq((await api('GET', ctx.path.spnLarge, admin)).order.status, 'Cancelled', 'the record itself still opens');
  });

  await s.proof(11, 'A Draft reversal of an income of 1000 waits as 1000, so a need of 500 does not fit; of a transfer, it waits on the receiving fund only', async () => {
    // Funds of their own, so no figure of fund A moves. They take the needs from fund A in turn.
    await serve('Needs');
    const fundWithNeed = async (letter) => {
      const fundId = (await api('POST', '/api/finance/funds', fm,
        { code: `FCK${letter}${tag}`.slice(0, 20), nameAr: `KPROOF-صندوق FCK1 ${letter} ${tag}`, notes: null }, [201])).id;
      const cash = await createAccount(fm, { nameAr: `KPROOF-FCK1 خزينة ${letter} ${tag}`, fundId });
      return { fundId, cash, path: `${NEEDS}/${await moneyNeed(500, { accountId: cash })}` };
    };
    const giveBack = [];
    const is = async (fund, expected, what) => {
      giveBack.push(await serveModule(admin, fund.fundId, 'Needs'));
      const r = await check(fund.path);
      eq([r.amount, r.balance, r.waiting, r.missing, r.enough].join(' '), expected, `${what}: amount balance waiting missing enough`);
    };
    const c = await fundWithNeed('C');
    const d = await fundWithNeed('D');

    const gift = await income(fm, { accountId: c.cash, amount: 1000 });
    await submit(fm, gift);
    await is(c, '500 1000 0 0 true', 'the income is posted');
    const giftBack = await reverse(fm, gift);
    await is(c, '500 1000 1000 500 false', 'its reversal waits');
    await api('POST', `/api/finance/transactions/${giftBack}/cancel`, fm, { reason: note }, [204]);
    await is(c, '500 1000 0 0 true', 'the reversal is cancelled');

    const moved = await fundTransfer(fm, { fundId: c.fundId, toFundId: d.fundId, accountId: c.cash, amount: 600 });
    await submit(fm, moved);
    await reverse(fm, moved);
    await is(d, '500 600 600 500 false', 'the receiving fund: the reversal takes the 600 back');
    await is(c, '500 400 0 100 false', 'the sending fund: money that comes back is not counted');

    const spent = await expense(fm, { accountId: c.cash, amount: 100 });
    await submit(fm, spent);
    await reverse(fm, spent);
    await is(c, '500 300 0 200 false', 'the reversal of an expense brings money in: not counted');
    for (const back of giveBack.reverse()) await back();
    await ctx.giveBack();
  });

  await s.proof(12, 'Money checks: every balance = its movements, and the party ledger agrees with the money ledger', async () => {
    assertBalanced('end of fck1');
    eq(sqlScript(readFileSync(join(REPO, 'scripts', 'kproof', 'sql', 'fin_party_check.sql'), 'utf8')), '', 'fin_party_check.sql');
  });

  return s.results;
}
