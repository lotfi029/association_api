// FFL1 (association_docs#213, #214, #215): the fund's settings, the fund check inside posting and the fund of a difference. Proofs:
//   0  setup: funds A and B, two cash boxes with money of both
//   1  «يسمح بالسالب»: off on a new fund; Admin changes it, a finance manager gets 403 (also while creating a fund)
//   2  one active fund at most serves a module: set, taken, free again, stopped and started; an unknown module → 400
//   3  the changes list says what, from, to, who; a user without the fund → 404
//   4  the store's purchases fit a fund that serves the store
//   5  a payment above what the FUND has → 409 Finance.FundShort though the box holds enough: nothing moves, the document stays
//      a draft; up to the last piastre passes; income is never stopped
//   6  two payments at once on one fund, from two boxes: exactly one passes, no deadlock
//   7  payments at once on two funds and two boxes, crosswise: no deadlock
//   8  the difference's fund: another fund is refused while an account has one fund; a count may take its fund below zero, and
//      the fund can then be fed
//   9  the money checks
//
// The shared boxes are made as acw1 makes them: the box starts in fund B, B's income is posted on it through the API, then one
// UPDATE gives the ACCOUNT to fund A.
import { api, dayOffset, eq, ok, request, sql, sql1, suite, today, userToken } from './lib.mjs';
import { assertBalanced, balanceOf, createAccount, expectError, expense, financeFixture, income, ledgerRows, setFundAccess, submit } from './finlib.mjs';
import { newUser } from './rvlib.mjs';

const F = '/api/finance/funds';
const T = '/api/finance/transactions';
const R = '/api/finance/reconciliations';

export default async function ffl1(f) {
  const s = suite('ffl1');
  const { admin } = f.tokens;
  const { tag } = f;
  const fm = (await financeFixture(f)).tokens.financemanager;
  const ctx = {};

  const fund = async (letter, more = {}, token = fm) =>
    (await api('POST', F, token, { code: `FF${letter}${tag}`.slice(0, 20), nameAr: `KPROOF-FFL ${letter} ${tag}`, notes: null, ...more }, [201])).id;
  const read = (id) => api('GET', `${F}/${id}`, fm);
  const total = (id) => Number(sql1(`select coalesce(sum("Amount"), 0) from fin."MoneyLedger" where "FundId" = '${id}'`));
  const serve = (id, module, expected = [204]) => api('PUT', `${F}/${id}/module`, fm, { module }, expected);
  const active = (id, isActive, expected = [204]) => api('POST', `${F}/${id}/status`, fm, { isActive }, expected);
  const take = async (accountId, amount) => submit(fm, await income(fm, { accountId, amount, date: dayOffset(-5) }));
  const deadlocks = () => Number(sql1(`select deadlocks from pg_stat_database where datname = current_database()`));
  /** A box with <b> of fund B, then <a> of fund A. */
  const shared = async (label, b, a) => {
    const id = await createAccount(fm, { nameAr: `KPROOF-FFL ${label} ${tag}`, fundId: ctx.b, date: dayOffset(-20) });
    if (b) await take(id, b);
    sql(`update fin."FinancialAccounts" set "FundId" = '${ctx.a}', "IsMain" = false where "Id" = '${id}'`);
    if (a) await take(id, a);
    return id;
  };

  await s.proof(0, 'Setup: two funds, two boxes with money of both', async () => {
    ctx.a = await fund('A');
    ctx.b = await fund('B');
    ctx.x = await shared('أ', 500, 60);
    ctx.y = await shared('ب', 500, 40);
    eq(`${total(ctx.a)} ${total(ctx.b)}`, '100 1000', 'each fund');
    eq(`${balanceOf(ctx.x)} ${balanceOf(ctx.y)}`, '560 540', 'each box');
  });

  await s.proof(1, '«يسمح بالسالب» starts off; Admin changes it; a finance manager gets 403, also while creating a fund', async () => {
    eq((await read(ctx.a)).allowNegative, false, 'a new fund');
    eq((await request('PUT', `${F}/${ctx.a}/allow-negative`, { token: fm, body: { allowNegative: true } })).status, 403, 'a finance manager');
    await expectError('POST', F, fm, { code: `FFX${tag}`.slice(0, 20), nameAr: 'KPROOF-FFL x', notes: null, allowNegative: true }, 403, 'Finance.AllowNegativeRequired');
    await api('PUT', `${F}/${ctx.a}/allow-negative`, admin, { allowNegative: true }, [204]);
    eq((await read(ctx.a)).allowNegative, true, 'on');
    await api('PUT', `${F}/${ctx.a}/allow-negative`, admin, { allowNegative: false }, [204]);
    ctx.c = await fund('C', { allowNegative: true }, admin);
    eq((await read(ctx.c)).allowNegative, true, 'created with it');
    eq((await api('GET', `${F}/${ctx.c}/changes`, fm)).map((r) => `${r.field} ${r.to}`).join(), 'AllowNegative true,Created null', 'a setting chosen at the start is in the list');
    eq(sql1(`select count(*) from fin."Funds" where "IsSystem" and "AllowNegative"`), '0', 'no system fund');
  });

  await s.proof(2, 'One active fund at most serves a module', async () => {
    eq(sql(`select "Kind", "ServesModule" from fin."Funds" where "IsSystem" order by 1`), '1 | \n2 | 2\n4 | 5', 'the system funds');
    const taken = await request('PUT', `${F}/${ctx.a}/module`, { token: fm, body: { module: 'Kitchen' } });
    const kitchen = sql1(`select "NameAr" from fin."Funds" where "Kind" = 2`);
    ok(taken.status === 409 && taken.data.title === 'Finance.FundModuleTaken' && taken.data.detail.includes(kitchen), `refused with the first one's name: ${taken.data.detail}`);
    await expectError('PUT', `${F}/${ctx.a}/module`, fm, { module: 'Nothing' }, 400, 'Finance.FundModuleInvalid');
    // A database other runs used may have one already.
    for (const id of sql(`select "Id" from fin."Funds" where "ServesModule" = 1`).split('\n').filter(Boolean)) await serve(id, null);
    await serve(ctx.a, 'Inventory');
    await serve(ctx.a, 'Inventory'); // again: no change
    eq((await read(ctx.a)).servesModule, 'Inventory', 'set');
    await expectError('POST', F, fm, { code: `FFY${tag}`.slice(0, 20), nameAr: 'KPROOF-FFL y', notes: null, servesModule: 'Inventory' }, 409, 'Finance.FundModuleTaken');
    await active(ctx.c, false);
    await serve(ctx.c, 'Inventory'); // a stopped fund may name it
    await expectError('POST', `${F}/${ctx.c}/status`, fm, { isActive: true }, 409, 'Finance.FundModuleTaken');
    await serve(ctx.a, null);
    await active(ctx.c, true);
    await serve(ctx.c, null);
    await serve(ctx.a, 'Inventory');
    const both = await Promise.all([ctx.b, ctx.c].map((id) => request('PUT', `${F}/${id}/module`, { token: fm, body: { module: 'Needs' } })));
    ok(both.filter((r) => r.status === 204).length <= 1 && both.every((r) => [204, 409].includes(r.status)), `two at once: ${both.map((r) => r.status)}`);
    for (const id of [ctx.b, ctx.c]) await serve(id, null);
  });

  await s.proof(3, 'The changes list: what, from, to and who', async () => {
    const rows = await api('GET', `${F}/${ctx.a}/changes`, fm);
    const neg = rows.filter((r) => r.field === 'AllowNegative').map((r) => `${r.from}>${r.to}`);
    eq(neg.join(' '), 'true>false false>true', 'newest first');
    eq(rows.filter((r) => r.field === 'ServesModule').map((r) => `${r.from}>${r.to}`).join(' '), 'null>Inventory Inventory>null null>Inventory', 'the module');
    eq(rows.at(-1).field, 'Created', 'the first');
    ok(rows.every((r) => r.byEmployeeId && r.byNameAr && r.atUtc), 'who and when');
    const u = await newUser(admin, 'fbl1scoped', ['FinanceManager']);
    await setFundAccess(admin, ctx.b, u.id);
    await api('POST', `/api/employees/${u.id}/permissions/deny`, admin, { permission: 'Finance.Funds.AllFunds', reason: `KPROOF FFL1 ${tag}`, expiresAt: null }, [200, 204]);
    const limited = await userToken(admin, u);
    eq((await request('GET', `${F}/${ctx.a}/changes`, { token: limited })).status, 404, 'a fund out of scope');
    const hidden = await request('PUT', `${F}/${ctx.b}/module`, { token: limited, body: { module: 'Inventory' } });
    eq(`${hidden.status} ${hidden.data.title}`, '409 Finance.FundModuleTakenHidden', 'taken by a fund they may not see');
    ok(!JSON.stringify(hidden.data).includes(`FFL A ${tag}`), 'and it is not named');
  });

  await s.proof(4, '«مشتريات المخزن» fits the fund that serves the store', async () => {
    const items = await api('GET', `/api/finance/lookups/categories?fundId=${ctx.a}`, fm);
    ok(items.some((c) => c.code === 'STORE-PURCH'), 'offered');
    await submit(fm, await expense(fm, { accountId: ctx.x, amount: 10, category: 'STORE-PURCH' }));
    eq(total(ctx.a), 90, 'paid');
    await take(ctx.x, 10);
  });

  await s.proof(5, 'More than the fund has → 409 Finance.FundShort, though the box holds enough', async () => {
    const id = await expense(fm, { accountId: ctx.x, amount: 100.01 });
    await expectError('POST', `${T}/${id}/submit`, fm, undefined, 409, 'Finance.FundShort');
    await api('PUT', `${F}/${ctx.a}/allow-negative`, admin, { allowNegative: true }, [204]);
    await expectError('POST', `${T}/${id}/submit`, fm, undefined, 409, 'Finance.FundShort'); // stored only, until association_docs#157
    await api('PUT', `${F}/${ctx.a}/allow-negative`, admin, { allowNegative: false }, [204]);
    eq(`${(await api('GET', `${T}/${id}`, fm)).status} ${ledgerRows(id)} ${balanceOf(ctx.x)} ${total(ctx.a)}`, 'Draft 0 560 100', 'nothing moved');
    await submit(fm, await expense(fm, { accountId: ctx.x, amount: 100 }));
    eq(`${total(ctx.a)} ${total(ctx.b)}`, '0 1000', 'the whole fund, and no other');
    await take(ctx.x, 60);
    await take(ctx.y, 40);
    assertBalanced('ffl1 5');
  });

  await s.proof(6, 'Two payments at once on one fund: exactly one passes', async () => {
    const before = deadlocks();
    for (let round = 0; round < 5; round += 1) {
      const ids = [await expense(fm, { accountId: ctx.x, amount: 70 }), await expense(fm, { accountId: ctx.y, amount: 70 })];
      const answers = await Promise.all(ids.map((id) => request('POST', `${T}/${id}/submit`, { token: fm })));
      eq(answers.map((a) => a.status).sort().join(), '204,409', `round ${round}`);
      eq(answers.find((a) => a.status === 409).data.title, 'Finance.FundShort', 'why');
      eq(total(ctx.a), 30, 'the fund');
      await take(ctx.x, 70);
    }
    eq(deadlocks(), before, 'deadlocks');
  });

  await s.proof(7, 'Payments at once on two funds and two boxes, crosswise: no deadlock', async () => {
    const other = await createAccount(fm, { nameAr: `KPROOF-FFL ج ${tag}`, fundId: ctx.b, date: dayOffset(-20) });
    await take(other, 100);
    const before = deadlocks();
    const ids = [];
    for (let i = 0; i < 5; i += 1) {
      ids.push(await expense(fm, { accountId: ctx.x, amount: 1 }), await expense(fm, { accountId: other, amount: 1 }), await expense(fm, { accountId: ctx.y, amount: 1 }));
    }
    const answers = await Promise.all(ids.map((id) => request('POST', `${T}/${id}/submit`, { token: fm })));
    ok(answers.every((a) => a.status === 204), `all pass: ${answers.map((a) => a.status)}`);
    eq(`${total(ctx.a)} ${total(ctx.b)}`, '90 1095', 'each fund');
    eq(deadlocks(), before, 'deadlocks');
  });

  await s.proof(8, "The difference's fund; a count may take its fund below zero, and the fund can be fed again", async () => {
    const { id } = await api('POST', R, fm, { accountId: ctx.y, kind: 'CashCount', asOfDate: today(), notes: null }, [201]);
    // The box holds B's money too: everything but 1 is gone, so A, which takes the difference, goes below zero.
    await api('PUT', `${R}/${id}/cash-count`, fm, { lines: [{ denomination: 1, count: 1 }] }, [200, 204]);
    await expectError('POST', `${R}/${id}/submit`, fm, { reason: 'KPROOF FFL', fundId: ctx.b }, 409, 'Finance.AccountFundChanged');
    await expectError('POST', `${R}/${id}/submit`, fm, { reason: 'KPROOF FFL', fundId: '00000000-0000-7000-8000-000000000001' }, 404, 'Finance.FundNotFound');
    const gone = balanceOf(ctx.y) - 1;
    const had = total(ctx.a);
    await api('POST', `${R}/${id}/submit`, fm, { reason: 'KPROOF FFL', fundId: ctx.a }, [200]);
    eq(total(ctx.a), had - gone, 'below zero');
    const third = await createAccount(fm, { nameAr: `KPROOF-FFL د ${tag}`, fundId: ctx.a, date: dayOffset(-20) }); // box y is closed by the count
    const inside = await api('POST', '/api/finance/transfers', fm, { date: today(), amount: 5, fromAccountId: ctx.x, toAccountId: third, paymentMethod: null, reference: null, notes: 'KPROOF FFL' }, [201]);
    await submit(fm, inside.id);
    eq(total(ctx.a), had - gone, 'a transfer inside a fund below zero leaves it as it was, and passes');
    await take(ctx.x, 5);
    eq(total(ctx.a), had - gone + 5, 'a fund below zero takes money in');
    await take(ctx.x, gone); // leaves the database as the checks want it: no fund below zero
  });

  await s.proof(9, 'The money checks', async () => {
    assertBalanced('end of ffl1');
    ok(total(ctx.a) >= 0, 'fund A');
    await serve(ctx.a, null);
  });

  return s.results;
}
