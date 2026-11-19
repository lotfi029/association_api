// DA (association_web docs/DESIGN-V2-PLAN.md §3): the three reads design v2 needs.
//   DA-1 GET /api/inventory/documents — the six document kinds as one list, paged in SQL; a kind only with its own list's
//        View permission; the caller's warehouse scope; kind=Main by default.
//   DA-2 GET /api/search?q&take — groups (employees, beneficiaries, suppliers, products, documents, sponsorships), each only
//        with its permission and scope; ≥ 2 characters; ≤ 5 per group; ids and Arabic labels only.
//   DA-3 GET /api/activity?take — stock ledger / production status / finance status events, each source only with
//        its View permission and scope.
// Every exclusion is proved with a role that lacks the permission (N5). Counts are compared with psql.
import { api, eq, log, ok, request, sql, sql1, suite } from './lib.mjs';
import { financeFixture } from './finlib.mjs';

const ARABIC = /[؀-ۿ]/;

export default async function da1(f) {
  const s = suite('da1');
  const { admin, km, sk, hr } = f.tokens;
  // a confirmed receipt in the fixture's main warehouse: a document and stock-ledger events for the Storekeeper
  const product = await f.product('DA1');
  await f.receipt(f.ids.main, [[product, 4]], { token: sk });
  const fin = await financeFixture(f, { scoped: true });
  const fm = fin.tokens.financemanager;

  // INV2-S5: DA-1 (/api/inventory/documents, the union of the six old kinds) is gone - stock entries are one list now.
  // Proofs 2-5 (kind filter, per-kind permission, warehouse scope, validation) are covered by inv2 S2a/S2b on that list.
  await s.proof(1, 'DA-1 retired (INV2-S5): /api/inventory/documents → 404; the stock-entries list total = psql (active entries)', async () => {
    eq((await request('GET', '/api/inventory/documents?kind=All', { token: admin })).status, 404, 'old union route');
    const page = await api('GET', '/api/inventory/stock-entries?pageSize=5', admin);
    eq(page.totalCount, Number(sql1('select count(*) from inv."StockEntries" where "IsActive"')), 'Admin total = psql');
    ok(page.items.every((r) => r.number), 'numbers');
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

  await s.proof(7, 'DA-3 activity: each role sees only its own sources — Storekeeper inventory only, HR none (HR-REDESIGN: the leave source is gone), FinanceManager finance only; Arabic text', async () => {
    const skAct = await api('GET', '/api/activity?take=20', sk);
    ok(skAct.length > 0 && skAct.every((a) => a.link.startsWith('/inventory')), `Storekeeper links ${[...new Set(skAct.map((a) => a.link.split('?')[0]))].join(',')}`);
    const hrAct = await api('GET', '/api/activity?take=20', hr);
    eq(hrAct.length, 0, 'HR: no activity source since the leave feature was removed');
    const fmAct = await api('GET', '/api/activity?take=20', fm);
    ok(fmAct.every((a) => a.link.startsWith('/finance')), 'FinanceManager: finance only');
    for (const list of [skAct, hrAct, fmAct]) ok(list.every((a) => ARABIC.test(a.textAr)), 'Arabic text');
    ok(skAct.every((a, i) => i === 0 || skAct[i - 1].atUtc >= a.atUtc), 'newest first');
    log(`  Storekeeper ${skAct.length} (e.g. «${skAct[0]?.textAr}» by ${skAct[0]?.actorNameAr}); HR ${hrAct.length}; FinanceManager ${fmAct.length}`);
  });

  return s.results;
}
