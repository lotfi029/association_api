// RD2-R1 (redesign v2, API): facets + multi-value filters + the sponsors list + page size + labels.
//
// 1  M3   families: for 3 filter combinations, every facet count of every group equals the list's X-Total-Count for the
//         same query with that group set to that one value (so "selecting a value returns exactly that many rows"), and
//         the facet total equals the list total for the combination itself.
// 2  SQL  families: the status and priority counts of an empty query equal psql over ben."Families" (active ones).
// 3  P7   an old single-value call (priorityId=X, status=Active) gives the same total as the comma-list form, and the
//         retired /api/beneficiaries alias answers 410 (FIX-B1); a malformed list value is 400 Families.FilterInvalid.
// 4  M4   without Members.Health (Storekeeper) a family whose ONLY waiting line is medical is not counted in
//         needs.waiting, with Health (Admin) it is - and the list filter needs=waiting agrees in both cases.
// 5  M2   /api/finance/sponsors: every non-Vendor supplier is listed (= psql count); Admin sees money fields, the
//         Storekeeper (Suppliers.View only) sees null money and no money facet group; facet total = list total.
// 6  M3   sponsors: each facet count = the list total for that one value.
// 7  P8   a page asked without a size answers 20 rows (families, sponsors); pageSize=50 is still honoured.
// 8  M5   ThisMonthStatus is on every sponsorship row; the read's SQL command count is the same for size 5 and size 50.
// 9  P5   GET /api/kitchen/sponsors/{id}/summary answers 200 for the Admin with meals/orders/seasons arrays.
// 10 S6b  GET /api/families/facets with 3 filters over >= 2,000 families: p95 of 20 calls <= 300 ms.
// 11 P16  labels: the head relation reads «العائل», the family status «نشط», the catalog label «إضافة مستفيد».
import { readFileSync, statSync } from 'node:fs';
import { eq, log, ok, request, sql, sql1, suite } from './lib.mjs';

const API = process.env.AMS_API_URL ?? 'http://localhost:5280';
const API_LOG = process.env.AMS_API_LOG ?? `${process.env.HOME}/ams-api.log`;

async function get(path, token) {
  const res = await fetch(API + path, { headers: { Authorization: `Bearer ${token}`, Accept: 'application/json' } });
  const text = await res.text();
  return { status: res.status, total: Number(res.headers.get('x-total-count') ?? 'NaN'), data: text ? JSON.parse(text) : null };
}
const qs = (o) => Object.entries(o).filter(([, v]) => v != null && v !== '').map(([k, v]) => `${k}=${encodeURIComponent(v)}`).join('&');
const GROUP_PARAM = { status: 'status', priority: 'priorityId', governorate: 'governorateId', center: 'centerId', village: 'villageId',
  caseType: 'caseTypeId', sponsored: 'sponsored', needs: 'needs', income: 'income' };

export default async function rd2(f) {
  const s = suite('rd2');
  const { admin, sk } = f.tokens;

  await s.proof('1', 'families: every facet count = the list total for that one value (3 combinations)', async () => {
    const gov = sql1(`select "GovernorateId" from ben."Families" where "NameAr" like 'KPROOF-RD2%' and "CenterId" is not null group by 1 order by count(*) desc limit 1`);
    const prio = sql1(`select "Id" from ben."BeneficiaryPriorities" where "IsActive" order by "Rank" limit 1`);
    const combos = [{}, { status: 'Active,Waiting', priorityId: prio }, { governorateId: gov, needs: 'open' }];
    let checked = 0;
    for (const c of combos) {
      const facets = await get(`/api/families/facets?${qs(c)}`, admin);
      eq(facets.status, 200, 'facets 200');
      const list = await get(`/api/families?${qs({ ...c, page: 0, pageSize: 1 })}`, admin);
      eq(facets.data.total, list.total, `facet total = list total for ${JSON.stringify(c)}`);
      for (const [group, values] of Object.entries(facets.data.facets)) {
        for (const [value, count] of Object.entries(values).slice(0, 4)) {
          const one = await get(`/api/families?${qs({ ...c, [GROUP_PARAM[group]]: value, ...(group === 'status' ? { includeInactive: true } : {}), page: 0, pageSize: 1 })}`, admin);
          eq(one.total, count, `${JSON.stringify(c)} ${group}=${value}`);
          checked++;
        }
      }
    }
    log(`  ${checked} facet values checked against the list`);
    ok(checked > 30, 'enough values checked');
  });

  await s.proof('2', 'families: status and priority counts = psql', async () => {
    const facets = (await get('/api/families/facets', admin)).data.facets;
    for (const line of sql(`select "Status", count(*) from ben."Families" group by 1`).split('\n').filter(Boolean)) {
      const [st, n] = line.split('|').map((x) => x.trim());
      const name = { 1: 'Active', 2: 'Waiting', 3: 'Suspended', 4: 'Inactive' }[st];
      eq(facets.status[name] ?? 0, Number(n), `status ${name}`);
    }
    for (const line of sql(`select "PriorityId", count(*) from ben."Families" where "IsActive" and "PriorityId" is not null group by 1`).split('\n').filter(Boolean)) {
      const [id, n] = line.split('|').map((x) => x.trim());
      eq(facets.priority[id] ?? 0, Number(n), `priority ${id}`);
    }
  });

  await s.proof('3', 'old single-value calls unchanged; legacy alias 200; malformed list 400', async () => {
    const prio = sql1(`select "Id" from ben."BeneficiaryPriorities" where "IsActive" order by "Rank" limit 1`);
    const a = await get(`/api/families?priorityId=${prio}&status=Active&page=0&pageSize=1`, admin);
    const b = await get(`/api/families?priorityId=${prio},${prio}&status=Active,Active&page=0&pageSize=1`, admin);
    const sqlCount = Number(sql1(`select count(*) from ben."Families" where "IsActive" and "Status"=1 and "PriorityId"='${prio}'`));
    eq(a.total, sqlCount, 'single value = psql');
    eq(b.total, a.total, 'comma list = single value');
    eq((await get(`/api/beneficiaries?priorityId=${prio}&page=0&pageSize=1`, admin)).status, 410, 'the legacy alias is retired (FIX-B1)');
    const bad = await get('/api/families?priorityId=not-a-guid', admin);
    eq(bad.status, 400, 'malformed');
    eq(bad.data.title, 'Families.FilterInvalid', 'code');
  });

  await s.proof('4', 'M4: a medical-only waiting family counts in needs.waiting with Health only', async () => {
    const id = sql1(`select f."Id" from ben."Families" f where f."IsActive"
      and exists (select 1 from ben."NeedLines" l join ben."Needs" n on n."Id"=l."NeedId" join ben."NeedCategories" c on c."Id"=n."CategoryId" where n."FamilyId"=f."Id" and l."Status"=2 and c."IsSensitive")
      and not exists (select 1 from ben."NeedLines" l join ben."Needs" n on n."Id"=l."NeedId" join ben."NeedCategories" c on c."Id"=n."CategoryId" where n."FamilyId"=f."Id" and l."Status"=2 and not c."IsSensitive")
      limit 1`);
    ok(id, 'a medical-only waiting family exists (seed-many-families.mjs)');
    const number = sql1(`select "FamilyNumber" from ben."Families" where "Id"='${id}'`);
    const withHealth = await get(`/api/families/facets?searchText=${number}`, admin);
    const without = await get(`/api/families/facets?searchText=${number}`, sk);
    eq(withHealth.data.facets.needs.waiting, 1, 'Admin (Health) counts it');
    eq(without.data.facets.needs.waiting, 0, 'Storekeeper (no Health) does not');
    eq((await get(`/api/families?searchText=${number}&needs=waiting&page=0&pageSize=5`, admin)).total, 1, 'Admin list filter agrees');
    eq((await get(`/api/families?searchText=${number}&needs=waiting&page=0&pageSize=5`, sk)).total, 0, 'Storekeeper list filter agrees');
    eq((await get(`/api/families?searchText=${number}&hasWaitingLines=true&page=0&pageSize=5`, sk)).total, 0, 'the old hasWaitingLines filter agrees');
  });

  await s.proof('5', 'sponsors: every donor listed; money only with Sponsorships.View (server-side)', async () => {
    const donors = Number(sql1(`select count(*) from sup."Suppliers" where "SupplierType" <> 1`));
    const a = await get('/api/finance/sponsors', admin);
    eq(a.status, 200, 'admin 200');
    eq(a.data.length, donors, 'every non-Vendor supplier');
    ok(a.data.every((r) => typeof r.totalDue === 'number' && typeof r.activeSponsorships === 'number'), 'admin: money fields set (zeros included)');
    const k = await get('/api/finance/sponsors', sk);
    eq(k.status, 200, 'storekeeper 200 (Suppliers.View)');
    ok(k.data.every((r) => r.totalDue === null && r.activeSponsorships === null && r.isLate === null), 'storekeeper: money null');
    const fk = await get('/api/finance/sponsors/facets', sk);
    ok(!('money' in fk.data.facets), 'storekeeper: no money group');
    const fa = await get('/api/finance/sponsors/facets', admin);
    ok('money' in fa.data.facets, 'admin: money group');
    eq(fa.data.total, a.data.length, 'facet total = list');
  });

  await s.proof('6', 'sponsors: each facet count = the list total for that value', async () => {
    const fa = (await get('/api/finance/sponsors/facets', admin)).data.facets;
    const param = { supplierType: 'supplierType', active: 'active', money: 'money', kitchen: 'kitchen' };
    for (const [group, values] of Object.entries(fa)) {
      for (const [value, count] of Object.entries(values)) {
        eq((await get(`/api/finance/sponsors?${param[group]}=${value}&page=0`, admin)).total, count, `${group}=${value}`);
      }
    }
  });

  await s.proof('7', 'default page size 20; pageSize=50 honoured', async () => {
    eq((await get('/api/families?page=0', admin)).data.length, 20, 'families page without size = 20');
    eq((await get('/api/families?page=0&pageSize=50', admin)).data.length, 50, 'families pageSize=50');
    const sp = await get('/api/finance/sponsors?page=0', admin);
    ok(sp.data.length === Math.min(20, sp.total), 'sponsors page without size = 20 (or all when fewer)');
  });

  await s.proof('8', 'M5: ThisMonthStatus on every row; fixed SQL command count whatever the page size', async () => {
    // at least 60 active KPROOF-RD2 sponsorships (idempotent): a page of 5 and a page of 50 both read real rows
    const have = Number(sql1(`select count(*) from fin."Sponsorships" where "Purpose" = 'KPROOF-RD2'`));
    const fams = sql(`select "Id" from ben."Families" where "NameAr" like 'KPROOF-RD2%' and "IsActive" order by "FamilyNumber" limit 60`).split('\n').filter(Boolean).map((x) => x.trim());
    for (const fam of fams.slice(have)) {
      const id = (await request('POST', '/api/finance/sponsorships', { token: admin, body: {
        sponsorSupplierId: f.ids.donor, familyId: fam, fundId: null, categoryId: null, amount: 500, preset: 'Monthly', intervalUnit: null,
        intervalCount: null, startDate: `${new Date().getFullYear()}-01-01`, endDate: null, purpose: 'KPROOF-RD2', notes: null } })).data.id;
      await request('POST', `/api/finance/sponsorships/${id}/activate`, { token: admin });
    }
    const commands = async (size) => {
      const before = statSync(API_LOG).size;
      const r = await get(`/api/finance/sponsorships?page=1&size=${size}`, admin);
      eq(r.status, 200, 'sponsorships 200');
      ok(r.data.items.every((i) => ['None', 'Due', 'Partial', 'Paid', 'Late'].includes(i.thisMonthStatus)), 'thisMonthStatus set');
      await new Promise((res) => setTimeout(res, 400));
      const text = readFileSync(API_LOG).subarray(before).toString('utf8');
      return { n: (text.match(/Executed DbCommand/g) ?? []).length, rows: r.data.items.length };
    };
    await commands(20); // warm-up: per-request caches (token session, settings) read once
    const small = await commands(5);
    const big = await commands(50);
    log(`  size 5: ${small.rows} rows, ${small.n} commands; size 50: ${big.rows} rows, ${big.n} commands`);
    ok(small.rows === 5 && big.rows === 50, 'real rows on both pages');
    eq(big.n, small.n, 'same command count');
  });

  await s.proof('9', 'kitchen sponsor summary 200 for the Admin', async () => {
    const r = await get(`/api/kitchen/sponsors/${f.ids.donor}/summary`, admin);
    eq(r.status, 200, '200');
    ok(Array.isArray(r.data.meals) && Array.isArray(r.data.orders) && Array.isArray(r.data.seasons), 'three arrays');
  });

  await s.proof('10', 'S6b: /api/families/facets with 3 filters, p95 <= 300 ms over >= 2,000 families', async () => {
    const n = Number(sql1(`select count(*) from ben."Families"`));
    ok(n >= 2000, `>= 2,000 families (${n})`);
    const prio = sql1(`select "Id" from ben."BeneficiaryPriorities" where "IsActive" order by "Rank" limit 1`);
    const path = `/api/families/facets?status=Active,Waiting&priorityId=${prio}&needs=open`;
    await get(path, admin);
    const ms = [];
    for (let i = 0; i < 20; i++) { const t = performance.now(); await get(path, admin); ms.push(performance.now() - t); }
    ms.sort((x, y) => x - y);
    const p95 = ms[Math.ceil(0.95 * ms.length) - 1];
    log(`  p50 ${ms[9].toFixed(0)} ms, p95 ${p95.toFixed(0)} ms (Admin, Health)`);
    ok(p95 <= 300, `p95 ${p95.toFixed(0)} ms <= 300`);
    const msNo = [];
    for (let i = 0; i < 20; i++) { const t = performance.now(); await get(path, sk); msNo.push(performance.now() - t); }
    msNo.sort((x, y) => x - y);
    const p95No = msNo[18];
    log(`  without Health: p50 ${msNo[9].toFixed(0)} ms, p95 ${p95No.toFixed(0)} ms`);
    ok(p95No <= 300, `no-Health p95 ${p95No.toFixed(0)} ms <= 300`);
  });

  await s.proof('11', 'labels: «العائل», «نشط», «إضافة مستفيد»', async () => {
    const fam = sql1(`select "Id" from ben."Families" where "IsActive" and "Status"=1 order by "CreatedAtUtc" desc limit 1`);
    const people = (await request('GET', `/api/families/${fam}/beneficiaries`, { token: admin })).data;
    eq(people.find((p) => p.isHead)?.relationAr, 'العائل', 'head relation');
    eq((await request('GET', `/api/families/${fam}`, { token: admin })).data.statusAr, 'نشط', 'status label');
    const catalog = (await request('GET', '/api/permissions/catalog', { token: admin })).data;
    const label = (code) => (Array.isArray(catalog) ? catalog : catalog.items ?? []).find((p) => p.permission === code)?.labelAr;
    eq(label('Inventory.Beneficiaries.Create'), 'إضافة مستفيد', 'catalog label');
  });

  return s.results;
}
