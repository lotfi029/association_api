// OP-120 («أكمل ما بدأته», the API part): the caller's own drafts of nine kinds.
//   createdByMe=true on nine lists keeps the rows the caller created - the person comes from the token, never the request;
//   absent (or false) is the list as it was. The rows of five more kinds name their creator, three more carry createdAtUtc, and
//   a production line names the employee of its first status-history row.
// Proofs:
//   0  setup: two fresh people with the same permissions; the first makes two drafts of every kind, the second one
//   1  createdByMe=true: exactly the caller's own, for each person and each kind; the total follows
//   2  without it, and with false: the list as before - both people's drafts are there
//   3  the page and the total are taken after the filter
//   4  it narrows together with the other filters (a loan's draft state is lifecycle=Draft)
//   5  the creator and the creation time on the rows equal what is stored
//   6  a production line: the creator is its first history row's employee; a line whose first row names nobody has none
//   7  purchase orders: the same for a caller without the kitchen's union
//   8  the CSV exports of entries and loans follow the filter
//   9  fund scope stays: a caller whose fund access is gone no longer finds the drafts they made there
//   10 health stays hidden: a lending with a health purpose reads «غرض محجوب» to its own creator without Members.Health
//   11 the status counts of the production lines (/facets) follow the filter as the list does
// Not proved: a token whose id is not a GUID (the API issues none) - the code answers an empty list.
import { API_URL } from '../../lib/ams-client.mjs';
import { api, dayOffset, eq, fail, log, ok, sql, sql1, suite, today, userToken } from './lib.mjs';
import { categoryId, createAccount, FUND, setFundAccess, fundOf } from './finlib.mjs';
import { borrower, product, registerLoan, setup } from './loanlib.mjs';
import { newUser } from './rvlib.mjs';

const HIDDEN = 'غرض محجوب (بيانات صحية)';
const DOCS = '/api/inventory/documents';
const TXNS = '/api/finance/transactions';
const ENTRIES = '/api/finance/entries';
const LINES = '/api/kitchen/production-lines';
const POS = '/api/inventory/purchase-orders';
const LOANS = '/api/finance/loans';
const RECS = '/api/finance/reconciliations';
const MEALS_OUT = '/api/kitchen/meal-distributions';
const LENDINGS = '/api/inventory/lendings';

/** GET → { rows, total }: the total is the body's totalCount or the X-Total-Count header; null when the list sends none. */
async function read(path, query, token) {
  const url = `${path}?${new URLSearchParams(query)}`;
  const res = await fetch(API_URL + url, { headers: { authorization: `Bearer ${token}`, accept: 'application/json' } });
  if (res.status !== 200) fail(`GET ${url} -> ${res.status}`);
  const body = await res.json();
  const header = res.headers.get('x-total-count');
  return Array.isArray(body)
    ? { rows: body, total: header === null ? null : Number(header) }
    : { rows: body.items, total: body.totalCount };
}
const idsOf = (rows) => rows.map((r) => r.id).sort().join(' ');
const sameIds = (rows, ids, what) => eq(idsOf(rows), [...ids].sort().join(' '), what);

export default async function op120(f) {
  const s = suite('op120');
  const { admin } = f.tokens;
  const { tag } = f;
  const ctx = {};
  const note = `KPROOF op120 ${tag}`;
  const idOf = (r) => r.id ?? r;

  // One draft of each kind, made by `token`; every one returns its id.
  const make = {
    document: (token) => f.receipt(f.ids.main, [[ctx.item, 1, 5]], { token, confirm: false }),
    transaction: async (token) => idOf(await api('POST', '/api/finance/incomes', token, {
      date: today(), amount: 10, accountId: ctx.account, fundId: fundOf(ctx.account), categoryId: categoryId('DONATIONS'), paymentMethod: null, sourceSupplierId: null,
      sourceText: 'KPROOF', reference: null, notes: note,
    }, [201])),
    entry: async (token) => idOf(await api('POST', ENTRIES, token, {
      template: 'Bill', date: today(), amount: 70, fundId: ctx.fund, fromPlace: null, toPlace: null, fromCategoryId: null,
      toCategoryId: categoryId('GENERAL-EXP'), partySupplierId: null, partyText: note, relatedTransactionId: null, sourceEntryId: null,
      description: note, reason: null, reference: null,
    }, [201])),
    line: async (token) => idOf(await api('POST', LINES, token, {
      mealId: ctx.meal, servings: 5, plannedDate: dayOffset(1), recipeVersionId: null, sponsorSupplierId: null, fundId: null, warehouseId: null,
      nameAr: null, notes: note,
    }, [201])),
    order: async (token) => idOf(await api('POST', POS, token, { warehouseId: f.ids.main, supplierId: null, notes: note })),
    loan: async (token) => registerLoan(token, {
      borrowerId: (await borrower(f, token, { ...ctx.loans, name: 'مقترض OP120' })).id, productId: ctx.loans.product, projectId: ctx.loans.project,
    }),
    // One open reconciliation per account: each takes its own account.
    reconciliation: async (token) => {
      ctx.accounts = (ctx.accounts ?? 0) + 1;
      const accountId = await createAccount(ctx.a.token, { nameAr: `KPROOF-خزينة تسوية ${ctx.accounts} OP120 ${tag}`, fundId: ctx.fund });
      return idOf(await api('POST', RECS, token, { accountId, kind: 'CashCount', asOfDate: today(), notes: note }));
    },
    distribution: async (token) => idOf(await api('POST', MEALS_OUT, token, {
      mode: 'Bulk', recipientNote: note, plannedDate: today(), lines: [{ mealId: ctx.meal, familyId: null, quantity: 3, overrideBatchId: null }],
    })),
    lending: async (token) => idOf(await api('POST', LENDINGS, token, {
      familyId: f.ids.beneficiary, beneficiaryId: null, warehouseId: f.ids.main, purpose: note, periodType: 'Open', lentOn: null,
      expectedReturnDate: null, receiverName: 'KPROOF مستلم', receiverNationalId: null, receiverPhone: null, isHistorical: false, notes: note, unitIds: null,
    }, [201])),
  };

  // Each list: `draft` / `other` = the filter of a draft and of a state no draft is in, `run` = this run's rows only (as far as
  // the list can say it), `page` = the paging names and the first page's number, `time` / `by` = the row's fields and the table.
  const KINDS = {
    document: { path: DOCS, draft: { status: 'Draft' }, other: { status: 'Submitted' }, run: () => ({ warehouseId: f.ids.main }),
      page: ['page', 'pageSize', 0], by: 'createdByEmployeeId', time: true, table: 'inv."StockDocuments"', column: 'CreatedByEmployeeId' },
    transaction: { path: TXNS, draft: { status: 'Draft' }, other: { status: 'Approved' }, run: () => ({ accountId: ctx.account }),
      page: ['page', 'size', 1], by: 'createdBy', time: true, table: 'fin."FinancialTransactions"', column: 'CreatedBy' },
    entry: { path: ENTRIES, draft: { status: 'Draft' }, other: { status: 'Approved' }, run: () => ({ fundId: ctx.fund }),
      page: ['page', 'pageSize', 0], by: 'createdBy', time: false, table: 'fin."SimpleEntries"', column: 'CreatedBy' },
    line: { path: LINES, draft: { status: 'Draft' }, other: { status: 'Produced' }, run: () => ({ mealId: ctx.meal }),
      page: ['page', 'pageSize', 0], by: 'createdByEmployeeId', time: false },
    order: { path: POS, draft: { status: 'Draft' }, other: { status: 'Received' }, run: () => ({ warehouseId: f.ids.main }),
      page: ['page', 'pageSize', 0], by: 'createdByEmployeeId', time: true, table: 'inv."PurchaseOrders"', column: 'CreatedByEmployeeId' },
    loan: { path: LOANS, draft: { lifecycle: 'Draft' }, other: { lifecycle: 'Active' }, run: () => ({ productId: ctx.loans.product }),
      page: ['page', 'pageSize', 0], by: 'createdBy', time: true, table: 'fin."Loans"', column: 'CreatedBy' },
    // Newest as-of date first, so this run's (today) are on the first page of 200.
    reconciliation: { path: RECS, draft: { status: 'Draft' }, other: { status: 'Approved' }, run: () => ({ size: 200 }),
      page: ['page', 'size', 1], by: 'createdBy', time: true, table: 'fin."Reconciliations"', column: 'PreparedBy' },
    // No page and no total: the newest 500.
    distribution: { path: MEALS_OUT, draft: { status: 'Draft' }, other: { status: 'Delivered' }, run: () => ({ mode: 'Bulk' }),
      page: null, by: 'createdByEmployeeId', time: true, table: 'kit."MealDistributions"', column: 'EmployeeId' },
    lending: { path: LENDINGS, draft: { status: 'Draft' }, other: { status: 'Returned' }, run: () => ({ familyId: f.ids.beneficiary }),
      page: ['page', 'pageSize', 0], by: 'createdByEmployeeId', time: true, table: 'inv."Lendings"', column: 'CreatedByEmployeeId' },
  };
  const each = async (fn) => { for (const [kind, k] of Object.entries(KINDS)) await fn(kind, k); };
  const mine = (k, query, person) => read(k.path, { ...query, createdByMe: true }, person.token);

  await s.proof(0, 'setup: two people with the same permissions; two drafts of every kind by the first, one by the second', async () => {
    const roles = ['InventoryManager', 'KitchenManager', 'FinanceManager'];
    ctx.a = await newUser(admin, 'op120first', roles);
    ctx.b = await newUser(admin, 'op120second', roles);
    ctx.item = await f.product('OP120');
    // A meal with a current recipe: a production line needs one.
    ctx.meal = (await api('POST', '/api/kitchen/meals', admin, {
      nameAr: `KPROOF-وجبة OP120 ${tag}`, categoryId: null, unitLabel: 'وجبة', shelfLife: 6, shelfLifeUnit: 'Hours', description: note })).id;
    const version = (await api('POST', `/api/kitchen/meals/${ctx.meal}/recipe-versions`, admin, {
      nameAr: 'وصفة OP120', mode: 'PerMeal', yieldServings: 1, copyFromVersionId: null })).id;
    await api('POST', `/api/kitchen/recipe-versions/${version}/ingredients`, admin, { itemId: ctx.item, uomId: null, qty: 0.1, notes: null });
    await api('POST', `/api/kitchen/recipe-versions/${version}/activate`, admin, {});
    ctx.fund = (await api('POST', '/api/finance/funds', ctx.a.token, { code: `OP120${tag}`.slice(0, 20), nameAr: `KPROOF-صندوق OP120 ${tag}`, notes: null }, [201])).id;
    ctx.account = await createAccount(ctx.a.token, { nameAr: `KPROOF-خزينة OP120 ${tag}`, fundId: ctx.fund });
    ctx.loans = await setup(f, ctx.a.token, 'OP120');
    ctx.loans.product = await product(f, ctx.a.token, { name: 'منتج OP120', amount: 1000, rate: 0, months: 10 });
    ctx.made = {};
    await each(async (kind) => {
      ctx.made[kind] = { a: [await make[kind](ctx.a.token), await make[kind](ctx.a.token)], b: [await make[kind](ctx.b.token)] };
      ok([...ctx.made[kind].a, ...ctx.made[kind].b].every(Boolean), `${kind}: three ids`);
    });
    log(`op120 0: ${ctx.a.userName} / ${ctx.b.userName}; ${JSON.stringify(ctx.made)}`);
  });
  if (!ctx.made?.lending) return s.results; // nothing below means anything without the drafts

  await s.proof(1, 'createdByMe=true: each person gets exactly their own of every kind, never the other\'s; the total follows', async () => {
    // Both people are new, so with no other filter the list is exactly what each of them made.
    await each(async (kind, k) => {
      for (const [who, person] of [['a', ctx.a], ['b', ctx.b]]) {
        const { rows, total } = await mine(k, {}, person);
        sameIds(rows, ctx.made[kind][who], `${kind}: the rows of ${who}`);
        eq(total, k.page ? ctx.made[kind][who].length : null, `${kind}: the total of ${who}`);
      }
    });
  });

  await s.proof(2, 'without createdByMe, and with false, every list is as before: both people\'s drafts are in it', async () => {
    await each(async (kind, k) => {
      const all = await read(k.path, k.run(), ctx.a.token);
      const both = [...ctx.made[kind].a, ...ctx.made[kind].b];
      ok(both.every((id) => all.rows.some((r) => r.id === id)), `${kind}: all three drafts are listed`);
      const off = await read(k.path, { ...k.run(), createdByMe: false }, ctx.a.token);
      eq(JSON.stringify(off), JSON.stringify(all), `${kind}: false = absent`);
      // The same rows for the other person: the list never depended on who asks.
      sameIds((await read(k.path, k.run(), ctx.b.token)).rows, all.rows.map((r) => r.id), `${kind}: the other person reads the same list`);
      if (k.page) ok(all.total >= 3, `${kind}: the total counts them (${all.total})`);
    });
  });

  await s.proof(3, 'the page is cut and the total counted after the filter', async () => {
    await each(async (kind, k) => {
      if (!k.page) return;
      const [page, size, first] = k.page;
      const pages = [];
      for (const n of [first, first + 1, first + 2]) pages.push(await mine(k, { [page]: n, [size]: 1 }, ctx.a));
      eq(pages.map((p) => p.rows.length).join(' '), '1 1 0', `${kind}: two pages of one, then nothing`);
      sameIds(pages.flatMap((p) => p.rows), ctx.made[kind].a, `${kind}: the two pages together`);
      eq(pages.map((p) => p.total).join(' '), '2 2 2', `${kind}: the total on every page`);
    });
  });

  await s.proof(4, 'createdByMe narrows together with the other filters; a loan\'s draft state is lifecycle=Draft', async () => {
    await each(async (kind, k) => {
      sameIds((await mine(k, { ...k.run(), ...k.draft }, ctx.a)).rows, ctx.made[kind].a, `${kind}: my drafts`);
      const none = await mine(k, { ...k.run(), ...k.other }, ctx.a);
      eq(none.rows.length, 0, `${kind}: mine in another state`);
      eq(none.total, k.page ? 0 : null, `${kind}: and its total`);
    });
  });

  await s.proof(5, 'the rows carry the creator and, where the list has one, the creation time - equal to what is stored', async () => {
    await each(async (kind, k) => {
      const { rows } = await read(k.path, { ...k.run(), ...k.draft }, ctx.b.token);
      for (const [who, person] of [['a', ctx.a], ['b', ctx.b]]) {
        for (const id of ctx.made[kind][who]) {
          const row = rows.find((r) => r.id === id) ?? fail(`${kind} ${id} is not listed`);
          eq(row[k.by], person.id, `${kind}: ${k.by}`);
          if (k.table) eq(sql1(`select "${k.column}" from ${k.table} where "Id"='${id}'`), person.id, `${kind}: the stored creator`);
          if (k.time) eq(Math.floor(Date.parse(row.createdAtUtc) / 1000), Number(sql1(`select floor(extract(epoch from "CreatedAtUtc")) from ${k.table} where "Id"='${id}'`)), `${kind}: createdAtUtc`);
          else ok(!('createdAtUtc' in row), `${kind}: no creation time (not approved)`);
        }
      }
    });
  });

  await s.proof(6, 'a production line: its first history row names the creator; when that names nobody there is none, whoever acted later', async () => {
    const [id] = ctx.made.line.a;
    eq(sql1(`select "EmployeeId" from kit."ProductionLineStatusHistory" where "LineId"='${id}' and "FromStatus" is null`), ctx.a.id, 'the history');
    eq((await api('GET', `${LINES}/${id}`, ctx.b.token)).line.createdByEmployeeId, ctx.a.id, 'the detail names the same person');
    // The API always records who creates a line, so a system-made one is copied in: its first row names nobody, a later one names A.
    const number = `KPROOF-${tag}`;
    sql(`insert into kit."ProductionLines" select (jsonb_populate_record(l, jsonb_build_object('Id', gen_random_uuid(), 'Number', '${number}'))).*
      from kit."ProductionLines" l where l."Id"='${id}'`);
    const orphan = sql1(`select "Id" from kit."ProductionLines" where "Number"='${number}'`);
    sql(`insert into kit."ProductionLineStatusHistory" ("Id","LineId","FromStatus","ToStatus","Note","EmployeeId","AtUtc") values
      (gen_random_uuid(), '${orphan}', null, 1, 'KPROOF', null, now() - interval '1 minute'), (gen_random_uuid(), '${orphan}', 1, 1, 'KPROOF', '${ctx.a.id}', now())`);
    const { rows } = await read(LINES, { mealId: ctx.meal }, ctx.a.token);
    const row = rows.find((r) => r.id === orphan) ?? fail('the copied line is not listed');
    eq(row.createdByEmployeeId, null, 'no creator');
    for (const person of [ctx.a, ctx.b]) ok(!(await mine(KINDS.line, {}, person)).rows.some((r) => r.id === orphan), 'nobody\'s own');
  });

  await s.proof(7, 'purchase orders for a caller outside the kitchen (no union): only their own', async () => {
    const im = f.tokens.im;
    const id = await make.order(im);
    const { rows, total } = await read(POS, { createdByMe: true, warehouseId: f.ids.main }, im);
    ok(rows.some((r) => r.id === id), 'their order');
    ok(rows.every((r) => r.createdByEmployeeId === f.users.im.id), 'nobody else\'s');
    eq(total, rows.length, 'the total');
  });

  await s.proof(8, 'the CSV of entries and loans follows the filter', async () => {
    for (const kind of ['entry', 'loan']) {
      const k = KINDS[kind];
      const numbers = new Map((await read(k.path, k.run(), ctx.a.token)).rows.map((r) => [r.id, r.number]));
      const url = `${k.path}?format=csv&createdByMe=true`;
      const res = await fetch(API_URL + url, { headers: { authorization: `Bearer ${ctx.a.token}` } });
      eq(res.status, 200, `${url} status`);
      const text = await res.text();
      ok(ctx.made[kind].a.every((id) => text.includes(numbers.get(id))), `${kind}: my numbers`);
      ok(!text.includes(numbers.get(ctx.made[kind].b[0])), `${kind}: not the other person's`);
    }
  });

  await s.proof(9, 'fund scope stays: without access to the fund, the drafts made there are gone from createdByMe=true too', async () => {
    const c = await newUser(admin, 'op120scoped', ['FinanceManager']);
    await api('POST', `/api/employees/${c.id}/permissions/deny`, admin, { permission: 'Finance.Funds.AllFunds', reason: note, expiresAt: null }, [200, 204]);
    c.token = await userToken(admin, c); // the denied permission leaves the token on a new sign-in
    const funds = [ctx.fund, FUND.loan()];
    for (const fund of funds) await setFundAccess(admin, fund, c.id, true);
    // A count holds the money of every fund, so a person of some funds makes none (association_docs#216).
    const kinds = ['transaction', 'entry', 'loan'];
    const own = {};
    for (const kind of kinds) own[kind] = await make[kind](c.token);
    for (const kind of kinds) sameIds((await mine(KINDS[kind], {}, c)).rows, [own[kind]], `${kind}: with access`);
    for (const fund of funds) await setFundAccess(admin, fund, c.id, false);
    for (const kind of kinds) {
      const { rows, total } = await mine(KINDS[kind], {}, c);
      eq(`${rows.length} ${total}`, '0 0', `${kind}: without access`);
    }
  });

  await s.proof(10, 'health stays hidden: the creator without Members.Health reads «غرض محجوب» with the filter as without it', async () => {
    const id = await make.lending(f.tokens.sk);
    // The migration's flag for a lending whose purpose is health data (as nwf 75 sets it).
    sql(`update inv."Lendings" set "PurposeIsSensitive"=true where "Id"='${id}'`);
    const row = async (token, query) => (await read(LENDINGS, { familyId: f.ids.beneficiary, ...query }, token)).rows.find((r) => r.id === id);
    eq((await row(f.tokens.sk, {}))?.purpose, HIDDEN, 'the list, as before');
    eq((await row(f.tokens.sk, { createdByMe: true }))?.purpose, HIDDEN, 'my lendings');
    eq((await row(admin, {}))?.purpose, note, 'a reader with Members.Health');
  });

  await s.proof(11, 'the production lines\' facets follow createdByMe as the list does; without it they count everyone\'s', async () => {
    const facets = async (query, person) => {
      const f11 = await api('GET', `${LINES}/facets?${new URLSearchParams(query)}`, person.token);
      return { total: f11.total, status: f11.facets.status };
    };
    // The counts the list's own rows give, by status.
    const tally = (rows) => rows.reduce((all, r) => ({ ...all, [r.status]: (all[r.status] ?? 0) + 1 }), {});
    const text = (status) => JSON.stringify(Object.entries(status).sort(([x], [y]) => x.localeCompare(y)));
    for (const [who, person] of [['a', ctx.a], ['b', ctx.b]]) {
      const own = await facets({ createdByMe: true }, person);
      eq(own.total, ctx.made.line[who].length, `the total of ${who}`);
      eq(text(own.status), text({ Draft: ctx.made.line[who].length }), `the counts of ${who}`);
      eq(text(own.status), text(tally((await mine(KINDS.line, {}, person)).rows)), `the counts and the list of ${who} agree`);
    }
    const { rows } = await read(LINES, { mealId: ctx.meal }, ctx.a.token);
    ok([...ctx.made.line.a, ...ctx.made.line.b].every((id) => rows.some((r) => r.id === id)), 'the unfiltered list has both people\'s lines');
    for (const query of [{ mealId: ctx.meal }, { mealId: ctx.meal, createdByMe: false }]) {
      const all = await facets(query, ctx.a);
      eq(all.total, rows.length, `${JSON.stringify(query)}: the total is everyone's`);
      eq(text(all.status), text(tally(rows)), `${JSON.stringify(query)}: the counts are everyone's`);
    }
  });

  return s.results;
}
