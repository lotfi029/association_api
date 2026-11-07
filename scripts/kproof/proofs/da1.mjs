// DA (association_web docs/DESIGN-V2-PLAN.md §3): the three reads design v2 needs.
//   DA-1 GET /api/inventory/documents — the six document kinds as one list, paged in SQL; a kind only with its own list's
//        View permission; the caller's warehouse scope; kind=Main by default.
//   DA-2 GET /api/search?q&take — groups (employees, beneficiaries, suppliers, products, documents, sponsorships), each only
//        with its permission and scope; ≥ 2 characters; ≤ 5 per group; ids and Arabic labels only.
//   DA-3 GET /api/activity?take — leave / stock ledger / production status / finance status events, each source only with
//        its View permission and scope.
// Every exclusion is proved with a role that lacks the permission (N5). Counts are compared with psql.
import { api, eq, log, ok, request, sql, sql1, suite } from './lib.mjs';
import { financeFixture } from './finlib.mjs';

const DOC = '/api/inventory/documents';
const KINDS = ['receipt', 'distribution', 'transfer', 'adjustment', 'return', 'kitchen-issue'];
const TABLES = {
  receipt: 'inv."StockReceipts"',
  distribution: 'inv."Distributions"',
  transfer: 'inv."StockTransfers"',
  adjustment: 'inv."StockAdjustments"',
  return: 'inv."StockReturns"',
  'kitchen-issue': 'inv."KitchenIssues"',
};
const ARABIC = /[؀-ۿ]/;
/** A kind's own list endpoint (the scope the union must equal). */
const LIST = { receipt: 'receipts', distribution: 'distributions', transfer: 'transfers', adjustment: 'adjustments', return: 'returns', 'kitchen-issue': 'kitchen-issues' };

/** psql: how many documents of `kinds` a caller sees — `warehouses` null = all; `mainOnly` = the Main kind filter. */
function psqlCount(kinds, { warehouses = null, mainOnly = false } = {}) {
  let total = 0;
  for (const kind of kinds) {
    const t = TABLES[kind];
    const inList = (col) => (warehouses ? `${col} in (${warehouses.map((w) => `'${w}'`).join(',') || `'00000000-0000-0000-0000-000000000000'`})` : 'true');
    const main = (col) => (mainOnly ? `${col} in (select "Id" from inv."Warehouses" where "KitchenId" is null)` : 'true');
    const where = kind === 'transfer'
      ? `(${inList('"SourceWarehouseId"')} or ${inList('"DestinationWarehouseId"')}) and (${main('"SourceWarehouseId"')} or ${main('"DestinationWarehouseId"')})`
      : `${inList('"WarehouseId"')} and ${main('"WarehouseId"')}`;
    total += Number(sql1(`select count(*) from ${t} where ${where}`));
  }
  return total;
}

export default async function da1(f) {
  const s = suite('da1');
  const { admin, km, sk, hr } = f.tokens;
  // a confirmed receipt in the fixture's main warehouse: a document and stock-ledger events for the Storekeeper
  const product = await f.product('DA1');
  await f.receipt(f.ids.main, [[product, 4]], { token: sk });
  const fin = await financeFixture(f, { scoped: true });
  const fm = fin.tokens.financemanager;

  await s.proof(1, 'DA-1 Admin: the union = psql over all six kinds (kind=All), paged in SQL (two pages, no overlap), newest first', async () => {
    const all = await api('GET', `${DOC}?kind=All&size=200`, admin);
    eq(all.types.join(','), KINDS.join(','), 'Admin reads every kind');
    eq(all.totalCount, psqlCount(KINDS), 'totalCount = psql');
    const p1 = await api('GET', `${DOC}?kind=All&size=3&page=1`, admin);
    const p2 = await api('GET', `${DOC}?kind=All&size=3&page=2`, admin);
    ok(p1.items.length === 3 && p2.items.length > 0, 'two pages of 3');
    ok(!p1.items.some((a) => p2.items.some((b) => a.id === b.id)), 'no row on both pages');
    ok(p1.items.every((r, i) => i === 0 || p1.items[i - 1].createdAtUtc >= r.createdAtUtc), 'newest first');
    ok(all.items.every((r) => r.warehouseNameAr && r.number && ARABIC.test(r.warehouseNameAr)), 'warehouse names resolved (Arabic)');
    log(`  kind=All total ${all.totalCount}; page 1 ${p1.items.map((r) => r.number).join(', ')}; page 2 ${p2.items.map((r) => r.number).join(', ')}`);
  });

  await s.proof(2, 'DA-1 kind=Main by default: no kitchen-store rows, count = psql Main-only', async () => {
    const main = await api('GET', `${DOC}?size=200`, admin);
    eq(main.totalCount, psqlCount(KINDS, { mainOnly: true }), 'default Main count = psql');
    const storeIds = sql1(`select string_agg("Id"::text, ',') from inv."Warehouses" where "KitchenId" is not null`).split(',');
    ok(main.items.every((r) => r.type === 'transfer' || !storeIds.includes(r.warehouseId)), 'no kitchen-store document');
  });

  await s.proof(3, 'DA-1 per-kind permission: KitchenManager (Kitchen.Store.View, no Distributions/Returns.View) never gets a distribution or a return; HR (no inventory View) → 403', async () => {
    const r = await api('GET', `${DOC}?kind=All&size=200`, km);
    ok(!r.types.includes('distribution') && !r.types.includes('return'), `KitchenManager types ${r.types.join(',')}`);
    ok(r.items.every((x) => x.type !== 'distribution' && x.type !== 'return'), 'no distribution / return row');
    const onlyDist = await api('GET', `${DOC}?kind=All&type=distribution`, km);
    eq(onlyDist.totalCount, 0, 'type=distribution for KitchenManager → empty');
    const denied = await request('GET', `${DOC}?kind=All`, { token: hr });
    eq(denied.status, 403, 'HR status');
    log(`  KitchenManager types ${r.types.join(',')} (${r.totalCount} rows); HR 403`);
  });

  await s.proof(4, 'DA-1 warehouse scope: the Storekeeper\'s union = exactly the rows of each kind\'s own list (same scope), every row one of them', async () => {
    const mine = await api('GET', '/api/inventory/warehouses/mine', sk);
    ok(!mine.hasAll, 'the Storekeeper has no all-warehouses permission');
    const r = await api('GET', `${DOC}?kind=All&size=200`, sk);
    const own = new Set();
    for (const kind of r.types) {
      const rows = await api('GET', `/api/inventory/${LIST[kind]}?kind=All`, sk);
      for (const row of rows) own.add(`${kind}:${row.id}`);
    }
    eq(r.totalCount, own.size, 'totalCount = Σ each kind\'s own list (kind=All)');
    ok(r.items.every((x) => own.has(`${x.type}:${x.id}`)), 'every row is in its kind\'s own list');
    log(`  Storekeeper: ${r.totalCount} documents = its lists (${r.types.join(',')}); kept warehouses ${mine.warehouses.length}`);
  });

  await s.proof(5, 'DA-1 validation: size 201, an unknown type and an unknown kind → 400', async () => {
    for (const q of ['size=201', 'type=bogus', 'kind=bogus']) {
      const r = await request('GET', `${DOC}?${q}`, { token: admin });
      eq(r.status, 400, q);
    }
  });

  await s.proof(6, 'DA-2 search: 2 characters minimum; HR finds employees and nothing it may not read; the Storekeeper no employees but documents in scope; ≤ 5 per group; ids + Arabic labels only', async () => {
    const short = await request('GET', '/api/search?q=K', { token: hr });
    eq(short.status, 400, 'q=K');
    const h = await api('GET', '/api/search?q=KPROOF', hr);
    const hKeys = h.groups.map((g) => g.key);
    ok(hKeys.includes('employees'), `HR groups ${hKeys.join(',')}`);
    ok(!hKeys.includes('documents') && !hKeys.includes('products') && !hKeys.includes('sponsorships'), 'HR: no inventory / finance group');
    const k = await api('GET', '/api/search?q=KPROOF', sk);
    const kKeys = k.groups.map((g) => g.key);
    ok(!kKeys.includes('employees'), `Storekeeper groups ${kKeys.join(',')}`);
    // INV2-S4: documents are stock entries now; the Storekeeper's own entry list is its scope.
    const skReceipts = new Set((await api('GET', '/api/inventory/stock-entries?type=Receipt&pageSize=200', sk)).items.map((x) => x.id));
    const rcvNumber = sql1(`select "Number" from inv."StockEntries" where "TargetWarehouseId" = '${f.ids.main}' and "EntryType" = 1 and "IsActive" order by "CreatedAtUtc" desc limit 1`);
    const byNumber = await api('GET', `/api/search?q=${encodeURIComponent(rcvNumber)}`, sk);
    const docs = byNumber.groups.find((g) => g.key === 'documents');
    ok(docs && docs.items.some((i) => i.labelAr === rcvNumber && i.kind === 'stock-entry'), `Storekeeper finds ${rcvNumber}`);
    // a receipt the Storekeeper's own receipts list does not show (outside its scope)
    const outside = sql(`select "Id", "Number" from inv."StockEntries" where "EntryType" = 1 and "IsActive" order by "CreatedAtUtc" desc limit 400`)
      .split('\n').map((l) => l.split(' | ')).find(([id]) => id && !skReceipts.has(id))?.[1];
    if (outside) {
      const o = await api('GET', `/api/search?q=${encodeURIComponent(outside)}`, sk);
      ok(!(o.groups.find((g) => g.key === 'documents')?.items ?? []).some((i) => i.labelAr === outside), `${outside} (outside the scope) is not found`);
    }
    for (const r of [h, k, byNumber]) {
      ok(r.groups.every((g) => g.items.length <= 5 && ARABIC.test(g.labelAr)), '≤ 5 per group, Arabic group labels');
      ok(r.groups.every((g) => g.items.every((i) => Object.keys(i).sort().join(',') === 'detailAr,id,kind,labelAr')), 'ids + labels only');
    }
    log(`  HR ${hKeys.join(',')}; Storekeeper ${kKeys.join(',')}; ${rcvNumber} found; outside ${outside ?? 'none'}`);
  });

  await s.proof(7, 'DA-3 activity: each role sees only its own sources — Storekeeper inventory only, HR leaves only, FinanceManager finance only; Arabic text', async () => {
    const skAct = await api('GET', '/api/activity?take=20', sk);
    ok(skAct.length > 0 && skAct.every((a) => a.link.startsWith('/inventory')), `Storekeeper links ${[...new Set(skAct.map((a) => a.link.split('?')[0]))].join(',')}`);
    const hrAct = await api('GET', '/api/activity?take=20', hr);
    ok(hrAct.every((a) => a.link === '/leaves'), 'HR: leaves only');
    const fmAct = await api('GET', '/api/activity?take=20', fm);
    ok(fmAct.every((a) => a.link.startsWith('/finance')), 'FinanceManager: finance only');
    for (const list of [skAct, hrAct, fmAct]) ok(list.every((a) => ARABIC.test(a.textAr)), 'Arabic text');
    ok(skAct.every((a, i) => i === 0 || skAct[i - 1].atUtc >= a.atUtc), 'newest first');
    log(`  Storekeeper ${skAct.length} (e.g. «${skAct[0]?.textAr}» by ${skAct[0]?.actorNameAr}); HR ${hrAct.length}; FinanceManager ${fmAct.length}`);
  });

  return s.results;
}
