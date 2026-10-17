// BS (docs: BEN-SPONSOR-CHANGES-PLAN.md + BS-API-PLAN-REVIEW.md R1-R12 + BS-A0-DECISIONS.md): beneficiary and
// sponsorship changes. One proof group per session, appended as each session lands.
//   ben  the beneficiary-data rule: ben.Beneficiaries / CaseTypes / SocialStatuses keep every row captured in the dev-only
//        bs_snap schema before the first BS migration, and every kept column still equals it (EXCEPT both ways = 0).
//        On a database without bs_snap (a fresh one) the proof says so and checks nothing else.
//   A1   Needs removed: routes 404, a two-line same-product distribution confirms, catalog 198, no stored claim for a
//        removed permission, the dropped table / columns / setting are gone, the reads no longer carry the fields.
//   A1b  English names removed: no *NameEn column in any schema (bs_snap aside - it is the pre-BS copy), and no English
//        field in the reads (catalog labelEn, employee list fullNameEn, every lookup's nameEn).
//   A2   Priority and many case types: the migration kept every beneficiary's case type (join EXCEPT the pre-A2 copy
//        = 0 both ways, dev only) with PriorityId null; create with 2 case types, filter each; sort by priority rank;
//        an inactive case type / priority is refused as a new choice (409) but kept when unchanged; 1..10 distinct.
import { api, eq, EXPECTED_CATALOG, log, ok, request, sql, sql1, suite, today } from './lib.mjs';
import { expectError } from './finlib.mjs';

const BEN_TABLES = ['Beneficiaries', 'CaseTypes', 'SocialStatuses'];
const REMOVED_PERMISSIONS = [
  'Inventory.Needs.View', 'Inventory.Needs.Create', 'Inventory.Needs.Update', 'Inventory.Needs.ChangeStatus', 'Inventory.Needs.Cancel',
  'Inventory.Distributions.OverrideEntitlement',
];

/** The columns a ben table and its bs_snap copy still share (a dropped column is covered by its own proof). */
function keptColumns(table) {
  return sql(`select c.column_name from information_schema.columns c
    join information_schema.columns s on s.table_schema = 'bs_snap' and s.table_name = c.table_name and s.column_name = c.column_name
    where c.table_schema = 'ben' and c.table_name = '${table}' order by c.ordinal_position`).split('\n').filter(Boolean);
}

/** ben vs bs_snap for every snapshot row: { snap, present, onlyInBen, onlyInSnap }. */
export function benSnapshotDiff(table) {
  const cols = keptColumns(table).map((c) => `"${c}"`).join(', ');
  const snap = Number(sql1(`select count(*) from bs_snap."${table}"`));
  const present = Number(sql1(`select count(*) from ben."${table}" where "Id" in (select "Id" from bs_snap."${table}")`));
  const onlyInBen = Number(sql1(`select count(*) from (select ${cols} from ben."${table}" where "Id" in (select "Id" from bs_snap."${table}")
    except select ${cols} from bs_snap."${table}") x`));
  const onlyInSnap = Number(sql1(`select count(*) from (select ${cols} from bs_snap."${table}"
    except select ${cols} from ben."${table}") x`));
  return { snap, present, onlyInBen, onlyInSnap, cols: keptColumns(table).length };
}

export const hasSnapshot = () => sql1(`select count(*) from information_schema.schemata where schema_name = 'bs_snap'`) === '1';

export default async function bs(f) {
  const s = suite('bs');
  const { admin } = f.tokens;

  await s.proof('ben', 'Beneficiary data: every bs_snap row of the 3 ben tables is still there and every kept column is unchanged (EXCEPT both ways = 0)', async () => {
    if (!hasSnapshot()) {
      log('bs ben: no bs_snap schema on this database (a fresh one) - nothing to compare');
      return;
    }
    for (const t of BEN_TABLES) {
      const d = benSnapshotDiff(t);
      log(`bs ben: ${t} ${JSON.stringify(d)}`);
      eq(d.present, d.snap, `${t}: every snapshot row present`);
      eq(d.onlyInBen, 0, `${t}: ben EXCEPT bs_snap`);
      eq(d.onlyInSnap, 0, `${t}: bs_snap EXCEPT ben`);
    }
  });

  await s.proof('A1.1', 'Needs routes are gone: /api/needs, /api/needs/{id}, /api/beneficiaries/{id}/needs, /api/inventory/reports/needs-fulfilment → 404', async () => {
    const any = '00000000-0000-0000-0000-000000000001';
    for (const [m, path] of [['GET', '/api/needs'], ['POST', '/api/needs'], ['GET', `/api/needs/${any}`], ['PUT', `/api/needs/${any}/pause`],
      ['GET', `/api/beneficiaries/${f.ids.beneficiary}/needs`], ['GET', '/api/inventory/reports/needs-fulfilment']]) {
      const r = await request(m, path, { token: admin, body: m === 'GET' ? undefined : {} });
      log(`bs A1.1: ${m} ${path} -> ${r.status}`);
      eq(r.status, 404, `${m} ${path}`);
    }
  });

  await s.proof('A1.2', 'A distribution with two lines of the same product confirms with no entitlement check (stock −7, both lines kept, no needId/entitlementOverrideReason in the read)', async () => {
    const p = await f.product('BS-A1');
    await f.receipt(f.ids.main, [[p, 20, 5]]);
    const d = (await api('POST', '/api/inventory/distributions', admin, { beneficiaryId: f.ids.beneficiary, warehouseId: f.ids.main, distributionDate: today(), notes: 'KPROOF BS-A1', source: 'Any', supplierId: null })).id;
    await api('POST', `/api/inventory/distributions/${d}/items`, admin, { productId: p, quantity: 3, overrideBatchId: null });
    await api('POST', `/api/inventory/distributions/${d}/items`, admin, { productId: p, quantity: 4, overrideBatchId: null });
    if (sql1(`select "Value" from inv."Settings" where "Key"='Inventory.RequireDistributionProof'`).toLowerCase() === 'true') await f.distributionProof(d);
    await api('PUT', `/api/inventory/distributions/${d}/confirm`, admin, undefined, [204]);
    const detail = await api('GET', `/api/inventory/distributions/${d}`, admin);
    log(`bs A1.2: status ${detail.status}, lines ${detail.items.map((i) => i.quantity).join('+')}, keys ${Object.keys(detail).join(',')}`);
    eq(detail.status, 'Confirmed', 'confirmed');
    eq(detail.items.reduce((n, i) => n + i.quantity, 0), 7, 'lines total');
    eq(sql1(`select sum("Quantity") from inv."Stock" where "ProductId"='${p}' and "WarehouseId"='${f.ids.main}'`), '13.000', 'stock 20 − 7');
    ok(!('entitlementOverrideReason' in detail), 'no entitlementOverrideReason in the detail');
    ok(detail.items.every((i) => !('needId' in i)), 'no needId on a line');
  });

  await s.proof('A1.3', `Catalog ${EXPECTED_CATALOG}; Beneficiaries 4; no removed permission in the catalog, the role claims, the user claims or the overrides; Seed.NeedsCleanupV1 present`, async () => {
    const catalog = await api('GET', '/api/permissions/catalog', admin);
    const names = new Set(catalog.map((p) => p.permission));
    log(`bs A1.3: catalog ${catalog.length}; Beneficiaries ${catalog.filter((p) => p.permission.startsWith('Inventory.Beneficiaries.')).length}`);
    eq(catalog.length, EXPECTED_CATALOG, 'catalog');
    eq(catalog.filter((p) => p.permission.startsWith('Inventory.Beneficiaries.')).length, 4, 'Beneficiaries permissions');
    for (const p of REMOVED_PERMISSIONS) ok(!names.has(p), `${p} not in the catalog`);
    const list = REMOVED_PERMISSIONS.map((p) => `'${p}'`).join(',');
    const counts = sql1(`select (select count(*) from hr."AspNetRoleClaims" where "ClaimValue" in (${list})) || ' ' ||
      (select count(*) from hr."AspNetUserClaims" where "ClaimValue" in (${list})) || ' ' ||
      (select count(*) from hr.user_permission_overrides where "Permission" in (${list}))`);
    log(`bs A1.3: role/user claims/overrides of the removed names: ${counts}; marker: ${sql1(`select "Description" from hr.settings where "Key"='Seed.NeedsCleanupV1'`)}`);
    eq(counts, '0 0 0', 'no stored removed permission');
    eq(sql1(`select count(*) from hr.settings where "Key"='Seed.NeedsCleanupV1'`), '1', 'marker');
  });

  await s.proof('A1.4', 'Schema: ben.BeneficiaryNeeds, inv.DistributionItems.NeedId, inv.Distributions.EntitlementOverrideReason and the NeedPeriodAnchor setting are gone; the dashboard has no needsDueThisPeriod', async () => {
    const left = sql1(`select (select count(*) from information_schema.tables where table_schema='ben' and table_name='BeneficiaryNeeds') || ' ' ||
      (select count(*) from information_schema.columns where table_schema='inv' and table_name='DistributionItems' and column_name='NeedId') || ' ' ||
      (select count(*) from information_schema.columns where table_schema='inv' and table_name='Distributions' and column_name='EntitlementOverrideReason') || ' ' ||
      (select count(*) from inv."Settings" where "Key"='Inventory.NeedPeriodAnchor')`);
    log(`bs A1.4: table/NeedId/EntitlementOverrideReason/setting = ${left}`);
    eq(left, '0 0 0 0', 'all gone');
    const dash = await api('GET', '/api/inventory/dashboard', admin);
    log(`bs A1.4: dashboard keys ${Object.keys(dash).join(',')}`);
    ok(!('needsDueThisPeriod' in dash), 'no needsDueThisPeriod');
  });

  await s.proof('A1b.1', 'No English-name column left: information_schema has 0 columns ILIKE %nameen% / %labelen% outside bs_snap', async () => {
    const left = sql(`select table_schema||'.'||table_name||'.'||column_name from information_schema.columns
      where (column_name ilike '%nameen%' or column_name ilike '%labelen%') and table_schema <> 'bs_snap' order by 1`);
    log(`bs A1b.1: ${left || '(none)'}`);
    eq(left, '', 'English-name columns');
  });

  await s.proof('A1b.2', 'The reads carry no English field: the catalog (labelEn), employees (fullNameEn/firstNameEn), funds, categories, products, warehouses, kitchens, suppliers, case types', async () => {
    const reads = [
      ['/api/permissions/catalog', /labelEn/i],
      ['/api/employees?page=0&pageSize=5', /NameEn/i],
      ['/api/finance/funds', /nameEn/i],
      ['/api/finance/categories', /nameEn/i],
      ['/api/inventory/products', /nameEn/i],
      ['/api/inventory/warehouses', /nameEn/i],
      ['/api/kitchens', /nameEn/i],
      ['/api/suppliers', /nameEn/i],
      ['/api/case-types', /nameEn/i],
      [`/api/beneficiaries/${f.ids.beneficiary}`, /NameEn/i],
    ];
    for (const [path, re] of reads) {
      const text = JSON.stringify(await api('GET', path, admin));
      log(`bs A1b.2: ${path} -> ${text.length} bytes, English field ${re.test(text) ? 'PRESENT' : 'absent'}`);
      ok(!re.test(text), `${path} carries no English field`);
    }
  });

  // ---------------- A2 ----------------
  const priorities = await api('GET', '/api/beneficiary-priorities?includeInactive=true', admin);
  const high = priorities.find((p) => p.rank === 1);
  const low = priorities.find((p) => p.rank === 3);
  const social = sql1('select "Id" from ben."SocialStatuses" where "IsActive" order by "CreatedAtUtc" limit 1');
  let n = 0;
  const caseType = async (label) => (await api('POST', '/api/case-types', admin, { nameAr: `KPROOF-BS نوع ${label} ${f.tag}` }, [201])).id;
  const beneficiary = async (caseTypeIds, priorityId = null) => {
    n += 1;
    return (await api('POST', '/api/beneficiaries', admin, { fullNameAr: `KPROOF-BS مستفيد ${f.tag}-${n}`, socialStatusId: social, caseTypeIds, priorityId }, [201])).id;
  };

  await s.proof('A2.0', 'Migration: every pre-A2 beneficiary has exactly its old case type in BeneficiaryCaseTypes (EXCEPT both ways = 0) and a null PriorityId; the 3 priorities are seeded', async () => {
    const seeded = priorities.filter((p) => ['عالية', 'متوسطة', 'منخفضة'].includes(p.nameAr)).map((p) => `${p.rank}:${p.nameAr}`).sort().join(',');
    log(`bs A2.0: seeded priorities ${seeded}`);
    eq(seeded, '1:عالية,2:متوسطة,3:منخفضة', 'seeded priorities');
    if (sql1(`select count(*) from information_schema.tables where table_schema='bs_snap' and table_name='ben_casetype_pre_a2'`) !== '1') {
      log('bs A2.0: no bs_snap.ben_casetype_pre_a2 on this database (a fresh one) - the copy is proved on dev');
      return;
    }
    const r = sql1(`select (select count(*) from bs_snap.ben_casetype_pre_a2) || ' ' ||
      (select count(*) from ben."BeneficiaryCaseTypes" l where l."BeneficiaryId" in (select "Id" from bs_snap.ben_casetype_pre_a2)) || ' ' ||
      (select count(*) from (select "Id","CaseTypeId" from bs_snap.ben_casetype_pre_a2 except select "BeneficiaryId","CaseTypeId" from ben."BeneficiaryCaseTypes") x) || ' ' ||
      (select count(*) from (select "BeneficiaryId","CaseTypeId" from ben."BeneficiaryCaseTypes" where "BeneficiaryId" in (select "Id" from bs_snap.ben_casetype_pre_a2)
         except select "Id","CaseTypeId" from bs_snap.ben_casetype_pre_a2) x) || ' ' ||
      (select count(*) from ben."Beneficiaries" where "Id" in (select "Id" from bs_snap.ben_casetype_pre_a2) and "PriorityId" is not null)`);
    log(`bs A2.0: pre-A2 rows / their links / pre EXCEPT join / join EXCEPT pre / with a priority = ${r}`);
    const [pre, links, a, b, prio] = r.split(' ').map(Number);
    eq(links, pre, 'one link per pre-A2 beneficiary');
    eq(a, 0, 'pre EXCEPT join');
    eq(b, 0, 'join EXCEPT pre');
    eq(prio, 0, 'PriorityId null for every pre-A2 beneficiary');
  });

  await s.proof('A2.1', 'Create with 2 case types and priority «عالية»: the read has both (Arabic names) and the priority; filtering by each case type finds it', async () => {
    const [t1, t2] = [await caseType('أ'), await caseType('ب')];
    const id = await beneficiary([t1, t2], high.id);
    const d = await api('GET', `/api/beneficiaries/${id}`, admin);
    log(`bs A2.1: caseTypes ${JSON.stringify(d.caseTypes)}, priority ${JSON.stringify(d.priority)}, keys ${Object.keys(d).join(',')}`);
    eq(d.caseTypes.map((c) => c.id).sort().join(','), [t1, t2].sort().join(','), 'two case types');
    eq(d.priority?.nameAr, 'عالية', 'priority');
    ok(!('caseTypeId' in d), 'no caseTypeId (R6)');
    for (const t of [t1, t2]) {
      const list = await api('GET', `/api/beneficiaries?includeInactive=true&caseTypeId=${t}`, admin);
      log(`bs A2.1: filter ${t} -> ${list.length} row(s)`);
      ok(list.some((b) => b.id === id), `filter by ${t} finds it`);
    }
  });

  await s.proof('A2.2', 'Sort by priorityRank: «عالية» before «منخفضة» before no priority', async () => {
    const t = await caseType('ترتيب');
    const none = await beneficiary([t]);
    const lo = await beneficiary([t], low.id);
    const hi = await beneficiary([t], high.id);
    const list = await api('GET', `/api/beneficiaries?includeInactive=true&caseTypeId=${t}&sort=priorityRank`, admin);
    log(`bs A2.2: ${list.map((b) => `${b.beneficiaryNumber}:${b.priority?.rank ?? '-'}`).join(' ')}`);
    eq(list.map((b) => b.id).join(','), [hi, lo, none].join(','), 'order');
    await expectError('GET', '/api/beneficiaries?sort=name', admin, undefined, 400);
  });

  await s.proof('A2.3', 'An inactive case type or priority is refused as a new choice (409 CaseType.Inactive / Priority.Inactive) and kept when unchanged; 0, 11 or repeated case types → 400; a taken rank → 409 Priority.RankTaken', async () => {
    const t = await caseType('نشط');
    const dead = await caseType('معطل');
    const keep = await beneficiary([t, dead]);
    await api('PUT', `/api/case-types/${dead}`, admin, { nameAr: `KPROOF-BS نوع معطل ${f.tag}`, isActive: false }, [204]);
    const rank = 900 + (Date.now() % 90);
    const pid = (await api('POST', '/api/beneficiary-priorities', admin, { nameAr: `KPROOF-BS أولوية ${f.tag}`, rank, colorToken: 'neutral' }, [201])).id;
    await expectError('POST', '/api/beneficiary-priorities', admin, { nameAr: `KPROOF-BS مكرر ${f.tag}`, rank, colorToken: 'neutral' }, 409, 'Priority.RankTaken');
    const withPrio = await beneficiary([t], pid);
    await api('PUT', `/api/beneficiary-priorities/${pid}`, admin, { nameAr: `KPROOF-BS أولوية ${f.tag}`, rank, colorToken: 'neutral', isActive: false }, [204]);
    const body = (caseTypeIds, priorityId) => ({ fullNameAr: `KPROOF-BS مستفيد ${f.tag}-x`, socialStatusId: social, caseTypeIds, priorityId });
    await expectError('POST', '/api/beneficiaries', admin, body([dead], null), 409, 'CaseType.Inactive');
    await expectError('POST', '/api/beneficiaries', admin, body([t], pid), 409, 'Priority.Inactive');
    await api('PUT', `/api/beneficiaries/${keep}`, admin, body([t, dead], null), [204]);
    await api('PUT', `/api/beneficiaries/${withPrio}`, admin, body([t], pid), [204]);
    await expectError('PUT', `/api/beneficiaries/${withPrio}`, admin, body([t, dead], pid), 409, 'CaseType.Inactive');
    await expectError('POST', '/api/beneficiaries', admin, body([], null), 400);
    await expectError('POST', '/api/beneficiaries', admin, body([t, t], null), 400);
    const eleven = [];
    for (let i = 0; i < 11; i += 1) eleven.push(await caseType(`عدد ${i}`));
    await expectError('POST', '/api/beneficiaries', admin, body(eleven, null), 400);
    log(`bs A2.3: kept inactive case type and priority on unchanged edits; links of ${keep}: ${sql1(`select count(*) from ben."BeneficiaryCaseTypes" where "BeneficiaryId"='${keep}'`)}`);
  });

  return s.results;
}
