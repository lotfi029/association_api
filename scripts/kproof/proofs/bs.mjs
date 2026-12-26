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
//   A3   Attachments: png + pdf round-trip (list isImage, inline vs attachment, an Arabic name in filename*), the stored
//        path is a guid, remove deletes the row + the file and leaves an audit Delete row; .exe-as-.pdf 400, 11 MB 413,
//        the 51st 409, a 151-character title 400, Storekeeper (View, no Manage) 403 on upload; catalog 200.
//   A4   Delete a beneficiary: active 409, InventoryManager 403, one 409 Beneficiary.InUse per probe (sponsorship, expense
//        payee, borrower, distribution, return, meal line); inactive + unlinked 204 - the row, links, attachments and file
//        gone, the audit Delete row carries the snapshot (names, sizes, six zero probe counts); every new link path
//        refuses an inactive beneficiary; a link waits for a held delete lock; catalog 201, Delete Admin only.
//   A5   Sponsorships: an open-ended one gets the rolling window (periods starting up to today + 12 months) and counts only
//        started periods; MakeOpenEnded; Resume extends; a payment pays only started periods (1,500 on 1,000 → 1,000 + 500
//        income, no credit row; 600 + 1,000 → 1,000 / 600); a future date 400; the dashboard = SQL, its cards = Σ
//        installments, an empty fund → zeros; a closed-ended sponsorship as before. With AMS_BS_FAST_JOB=1 (the API booted
//        with Finance__SponsorshipScheduleJobTickSeconds=1 and ...IntervalMinutes=0): the job twice adds 0, a week shifted
//        back adds 1, and 20 shifts raced against payment approvals give zero 40P01.
//   A6   Dates in server text: every one of the 16 text/csv endpoints has no ISO date (yyyy-MM-dd) and shows its dates as
//        dd/MM/yyyy (stamps dd/MM/yyyy HH:mm); JSON keeps ISO.
import { spawn } from 'node:child_process';
import { existsSync, readFileSync } from 'node:fs';
import { join } from 'node:path';
import { API_URL } from '../../lib/ams-client.mjs';
import { api, DB, eq, EXPECTED_CATALOG, familyHead, log, MODE, ok, REPO, request, roleUser, sql, sql1, suite, today, userToken, familyBody, familyUpdateBody, legacyFamily, PG_CONTAINER } from './lib.mjs';
import { apiLogCount, approve, categoryId, createAccount, expectError, FUND, reverse } from './finlib.mjs';
import { setup as loanSetup } from './loanlib.mjs';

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

  await s.proof('A1.1', 'The old needs routes are gone: POST /api/needs, /api/needs/{id}/pause, /api/beneficiaries/{id}/needs, /api/inventory/reports/needs-fulfilment; GET /api/needs is the NWF board now', async () => {
    const any = '00000000-0000-0000-0000-000000000001';
    // NWF N4 brought GET /api/needs and GET /api/needs/{id} back as the needs board (nwf 53-66 prove them). An unknown
    // id answers 404 Need.NotFound; the old write routes stay gone (POST on the board path is 405, not a create).
    for (const [m, path, want] of [['POST', '/api/needs', [404, 405]], ['GET', `/api/needs/${any}`, [404]], ['PUT', `/api/needs/${any}/pause`, [404, 405]],
      ['GET', `/api/beneficiaries/${f.ids.beneficiary}/needs`, [410]], ['GET', '/api/inventory/reports/needs-fulfilment', [404]]]) {
      const r = await request(m, path, { token: admin, body: m === 'GET' ? undefined : {} });
      log(`bs A1.1: ${m} ${path} -> ${r.status}`);
      // FIX-B1: the whole /api/beneficiaries alias answers 410 Gone now (the needs path under it included).
      ok(want.includes(r.status), `${m} ${path}: got ${r.status}, expected ${want.join(' or ')}`);
    }
    const board = await request('GET', '/api/needs?page=0&pageSize=1', { token: admin });
    log(`bs A1.1: GET /api/needs -> ${board.status} (the NWF board)`);
    eq(board.status, 200, 'GET /api/needs is the NWF board');
  });

  await s.proof('A1.2', 'A distribution with two lines of the same product confirms with no entitlement check (stock −7, both lines kept, no needId/entitlementOverrideReason in the read)', async () => {
    const p = await f.product('BS-A1');
    await f.receipt(f.ids.main, [[p, 20, 5]]);
    // INV2-S4: a distribution is an Issue/Family stock entry (two lines of one product).
    const d = (await f.familyIssue(f.ids.beneficiary, [[p, 3], [p, 4]], { submit: false })).id;
    if (sql1(`select "Value" from inv."Settings" where "Key"='Inventory.RequireDistributionProof'`).toLowerCase() === 'true') await f.distributionProof(d);
    await api('POST', `/api/inventory/stock-entries/${d}/submit`, admin, undefined, [200]);
    const detail = await api('GET', `/api/inventory/stock-entries/${d}`, admin);
    log(`bs A1.2: status ${detail.status}, lines ${detail.items.map((i) => i.quantity).join('+')}, keys ${Object.keys(detail).join(',')}`);
    eq(detail.status, 'Submitted', 'submitted');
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
    // BS-A3 added the two Attachments permissions; the four base ones are what A1 kept.
    eq(catalog.filter((p) => p.permission.startsWith('Inventory.Beneficiaries.') && !p.permission.startsWith('Inventory.Beneficiaries.Attachments.')
      && p.permission !== 'Inventory.Beneficiaries.Delete' && p.permission !== 'Inventory.Beneficiaries.Restructure'
      && p.permission !== 'Inventory.Beneficiaries.Export'
      && p.permission !== 'Inventory.Beneficiaries.Needs.Delete'
      && !p.permission.startsWith('Inventory.Beneficiaries.Members.')).length, 4, 'Beneficiaries permissions'); // FAM-A2 added Restructure + Members.Health; FC A4 Export; NWF N1 Needs.Delete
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
      [`/api/families/${f.ids.beneficiary}`, /NameEn/i],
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
    return (await api('POST', '/api/families', admin, familyBody({ fullNameAr: `KPROOF-BS مستفيد ${f.tag}-${n}`, head: familyHead(`KPROOF-BS مستفيد ${f.tag}-${n}`), socialStatusId: social, caseTypeIds, priorityId }), [201])).id;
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
      (select count(*) from ben."FamilyCaseTypes" l where l."FamilyId" in (select "Id" from bs_snap.ben_casetype_pre_a2)) || ' ' ||
      (select count(*) from (select "Id","CaseTypeId" from bs_snap.ben_casetype_pre_a2 except select "FamilyId","CaseTypeId" from ben."FamilyCaseTypes") x) || ' ' ||
      (select count(*) from (select "FamilyId","CaseTypeId" from ben."FamilyCaseTypes" where "FamilyId" in (select "Id" from bs_snap.ben_casetype_pre_a2)
         except select "Id","CaseTypeId" from bs_snap.ben_casetype_pre_a2) x) || ' ' ||
      (select count(*) from ben."Families" where "Id" in (select "Id" from bs_snap.ben_casetype_pre_a2) and "PriorityId" is not null)`);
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
    const d = legacyFamily(await api('GET', `/api/families/${id}`, admin));
    log(`bs A2.1: caseTypes ${JSON.stringify(d.caseTypes)}, priority ${JSON.stringify(d.priority)}, keys ${Object.keys(d).join(',')}`);
    eq(d.caseTypes.map((c) => c.id).sort().join(','), [t1, t2].sort().join(','), 'two case types');
    eq(d.priority?.nameAr, 'عالية', 'priority');
    ok(!('caseTypeId' in d), 'no caseTypeId (R6)');
    for (const t of [t1, t2]) {
      const list = (await api('GET', `/api/families?includeInactive=true&caseTypeId=${t}`, admin)).map(legacyFamily);
      log(`bs A2.1: filter ${t} -> ${list.length} row(s)`);
      ok(list.some((b) => b.id === id), `filter by ${t} finds it`);
    }
  });

  await s.proof('A2.2', 'Sort by priorityRank: «عالية» before «منخفضة» before no priority', async () => {
    const t = await caseType('ترتيب');
    const none = await beneficiary([t]);
    const lo = await beneficiary([t], low.id);
    const hi = await beneficiary([t], high.id);
    const list = (await api('GET', `/api/families?includeInactive=true&caseTypeId=${t}&sort=priorityRank`, admin)).map(legacyFamily);
    log(`bs A2.2: ${list.map((b) => `${b.beneficiaryNumber}:${b.priority?.rank ?? '-'}`).join(' ')}`);
    eq(list.map((b) => b.id).join(','), [hi, lo, none].join(','), 'order');
    await expectError('GET', '/api/families?sort=name', admin, undefined, 400);
  });

  await s.proof('A2.3', 'An inactive case type or priority is refused as a new choice (409 CaseType.Inactive / Priority.Inactive) and kept when unchanged; 0, 11 or repeated case types → 400; a taken rank → 409 Priority.RankTaken', async () => {
    const t = await caseType('نشط');
    const dead = await caseType('معطل');
    const keep = await beneficiary([t, dead]);
    await api('PUT', `/api/case-types/${dead}`, admin, { nameAr: `KPROOF-BS نوع معطل ${f.tag}`, isActive: false }, [204]);
    // BS-A8/A9: the next free rank, not a random one - every dev run leaves its (inactive) priority behind, so a random rank collided.
    const rank = Number(sql1(`select greatest(coalesce(max("Rank"), 899), 899) + 1 from ben."BeneficiaryPriorities" where "Rank" >= 900`));
    const pid = (await api('POST', '/api/beneficiary-priorities', admin, { nameAr: `KPROOF-BS أولوية ${f.tag}`, rank, colorToken: 'neutral' }, [201])).id;
    await expectError('POST', '/api/beneficiary-priorities', admin, { nameAr: `KPROOF-BS مكرر ${f.tag}`, rank, colorToken: 'neutral' }, 409, 'Priority.RankTaken');
    const withPrio = await beneficiary([t], pid);
    await api('PUT', `/api/beneficiary-priorities/${pid}`, admin, { nameAr: `KPROOF-BS أولوية ${f.tag}`, rank, colorToken: 'neutral', isActive: false }, [204]);
    const body = (caseTypeIds, priorityId) => ({ fullNameAr: `KPROOF-BS مستفيد ${f.tag}-x`, head: familyHead(`KPROOF-BS مستفيد ${f.tag}-x`), socialStatusId: social, caseTypeIds, priorityId });
    await expectError('POST', '/api/families', admin, familyBody(body([dead], null)), 409, 'CaseType.Inactive');
    await expectError('POST', '/api/families', admin, familyBody(body([t], pid)), 409, 'Priority.Inactive');
    await api('PUT', `/api/families/${keep}`, admin, familyUpdateBody(keep, body([t, dead], null)), [204]);
    await api('PUT', `/api/families/${withPrio}`, admin, familyUpdateBody(withPrio, body([t], pid)), [204]);
    await expectError('PUT', `/api/families/${withPrio}`, admin, familyUpdateBody(withPrio, body([t, dead], pid)), 409, 'CaseType.Inactive');
    await expectError('POST', '/api/families', admin, familyBody(body([], null)), 400);
    await expectError('POST', '/api/families', admin, familyBody(body([t, t], null)), 400);
    const eleven = [];
    for (let i = 0; i < 11; i += 1) eleven.push(await caseType(`عدد ${i}`));
    await expectError('POST', '/api/families', admin, familyBody(body(eleven, null)), 400);
    log(`bs A2.3: kept inactive case type and priority on unchanged edits; links of ${keep}: ${sql1(`select count(*) from ben."FamilyCaseTypes" where "FamilyId"='${keep}'`)}`);
  });

  // ---------------- A3 ----------------
  const PNG = Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a, 0, 0, 0, 0x0d, 0x49, 0x48, 0x44, 0x52, 0, 0, 0, 1, 0, 0, 0, 1]);
  const PDF = Buffer.concat([Buffer.from('%PDF-1.4\n'), Buffer.alloc(100, 0x20), Buffer.from('\n%%EOF\n')]);
  const EXE = Buffer.concat([Buffer.from('MZ'), Buffer.alloc(200, 0x90)]);
  const root = process.env.FileStorage__RootPath;
  const upload = async (token, benId, name, bytes, title = `مرفق ${f.tag}`) => {
    const form = new FormData();
    form.append('file', new Blob([bytes]), name);
    form.append('title', title);
    const res = await fetch(`${API_URL}/api/families/${benId}/attachments`, { method: 'POST', headers: { Authorization: `Bearer ${token}` }, body: form });
    const text = await res.text();
    let data = null;
    try { data = text ? JSON.parse(text) : null; } catch { data = text; }
    log(`  POST /api/families/${benId}/attachments (${name}, ${bytes.length} B) -> ${res.status} ${data?.title ?? ''}`);
    return { status: res.status, data };
  };
  const content = async (benId, attId) => fetch(`${API_URL}/api/families/${benId}/attachments/${attId}/content`, { headers: { Authorization: `Bearer ${admin}` } });

  await s.proof('A3.1', 'A png and a pdf with Arabic names upload; the list says isImage; the png is inline, the pdf an attachment, both nosniff with the Arabic name in filename*; the stored path is a guid', async () => {
    const t = await caseType('مرفقات');
    const ben = await beneficiary([t]);
    const png = await upload(admin, ben, 'صورة البطاقة.png', PNG, 'صورة البطاقة');
    const pdf = await upload(admin, ben, 'بحث الحالة.pdf', PDF, 'بحث الحالة');
    eq(png.status, 200, 'png upload');
    eq(pdf.status, 200, 'pdf upload');
    const list = await api('GET', `/api/families/${ben}/attachments`, admin);
    log(`bs A3.1: list ${JSON.stringify(list.map((a) => ({ title: a.title, originalName: a.originalName, isImage: a.isImage, contentType: a.contentType, size: a.sizeBytes, by: a.uploadedByNameAr })))}`);
    eq(list.length, 2, 'two attachments');
    eq(list.find((a) => a.id === png.data.id).isImage, true, 'png isImage');
    eq(list.find((a) => a.id === pdf.data.id).isImage, false, 'pdf not an image');
    for (const [att, kind, bytes] of [[png.data.id, 'inline', PNG], [pdf.data.id, 'attachment', PDF]]) {
      const res = await content(ben, att);
      const cd = res.headers.get('content-disposition');
      const body = Buffer.from(await res.arrayBuffer());
      log(`bs A3.1: content ${att} -> ${res.status} ${res.headers.get('content-type')} | ${cd} | nosniff=${res.headers.get('x-content-type-options')} | ${body.length} B`);
      eq(res.status, 200, 'content');
      ok(cd.startsWith(kind), `${kind} disposition`);
      ok(/filename\*=UTF-8''/i.test(cd), 'RFC 5987 filename*');
      ok(decodeURIComponent(cd.split("UTF-8''")[1]).match(/صورة البطاقة\.png|بحث الحالة\.pdf/), 'the Arabic name in filename*');
      eq(res.headers.get('x-content-type-options'), 'nosniff', 'nosniff');
      ok(body.equals(bytes), 'bytes round-trip');
    }
    const paths = sql(`select "StoragePath" from ben."Attachments" where "FamilyId"='${ben}' order by "StoragePath"`).split('\n').filter(Boolean);
    log(`bs A3.1: stored paths ${paths.join(' ; ')}`);
    for (const p of paths) {
      ok(new RegExp(`^Beneficiaries/Beneficiary/${ben}/[0-9a-f-]{36}\\.(png|pdf)$`).test(p), `guid path ${p}`);
    }
  });

  await s.proof('A3.2', 'Remove: 204, the row is gone, the file is gone from disk, and the audit log has a Delete row for it with the old values', async () => {
    const t = await caseType('حذف مرفق');
    const ben = await beneficiary([t]);
    const up = await upload(admin, ben, 'ملف.pdf', PDF, 'ملف للحذف');
    eq(up.status, 200, 'upload');
    const path = sql1(`select "StoragePath" from ben."Attachments" where "Id"='${up.data.id}'`);
    const full = root ? join(root, path) : null;
    if (full) ok(existsSync(full), 'file on disk before');
    await api('DELETE', `/api/families/${ben}/attachments/${up.data.id}`, admin, undefined, [204]);
    const rows = sql1(`select count(*) from ben."Attachments" where "Id"='${up.data.id}'`);
    const audit = sql1(`select action || ' | ' || (old_values->>'Title') || ' | ' || (old_values->>'OriginalName') || ' | ' || (old_values->>'SizeBytes')
      from shared.audit_logs where entity_name in ('Attachment','BeneficiaryAttachment') and entity_id='${up.data.id}' and action=3`);
    log(`bs A3.2: row count after ${rows}; file ${full ?? '(FileStorage__RootPath not set - disk not checked)'} exists after: ${full ? existsSync(full) : '-'}; audit Delete: ${audit}`);
    eq(rows, '0', 'row gone');
    if (full) ok(!existsSync(full), 'file gone');
    ok(audit.startsWith('3 | ملف للحذف | ملف.pdf | '), 'audit Delete row with the old values');
    const again = await request('DELETE', `/api/families/${ben}/attachments/${up.data.id}`, { token: admin });
    log(`bs A3.2: a second delete -> ${again.status} ${again.data?.title ?? ''}`);
    eq(again.status, 404, 'second delete 404');
  });

  await s.proof('A3.3', 'Refusals: .exe renamed .pdf 400 AttachmentContentMismatch; .exe 400 AttachmentTypeNotAllowed; 11 MB 413 AttachmentTooLarge (exactly 10 MB uploads); no file 400; a 151-character title 400; Storekeeper (View, no Manage) 403 on upload but 200 on the list', async () => {
    const t = await caseType('رفض');
    const ben = await beneficiary([t]);
    const fake = await upload(admin, ben, 'fake.pdf', EXE);
    eq(fake.status, 400, 'exe as pdf');
    eq(fake.data?.title, 'Beneficiary.AttachmentContentMismatch', 'mismatch code');
    const exe = await upload(admin, ben, 'tool.exe', EXE);
    eq(exe.status, 400, 'exe');
    eq(exe.data?.title, 'Beneficiary.AttachmentTypeNotAllowed', 'type code');
    const big = await upload(admin, ben, 'big.pdf', Buffer.concat([PDF, Buffer.alloc(11 * 1024 * 1024, 0x20)]));
    eq(big.status, 413, '11 MB');
    eq(big.data?.title, 'Beneficiary.AttachmentTooLarge', '11 MB code');
    const edge = Buffer.concat([PDF, Buffer.alloc(10 * 1024 * 1024 - PDF.length, 0x20)]);
    eq((await upload(admin, ben, 'حد الحجم.pdf', edge)).status, 200, 'exactly 10 MB');
    const noFile = new FormData();
    noFile.append('title', 'بلا ملف');
    const nf = await fetch(`${API_URL}/api/families/${ben}/attachments`, { method: 'POST', headers: { Authorization: `Bearer ${admin}` }, body: noFile });
    const nfBody = await nf.json();
    log(`bs A3.3: no file -> ${nf.status} ${nfBody.title} «${nfBody.detail}»`);
    eq(nf.status, 400, 'no file');
    eq(nfBody.title, 'Beneficiary.AttachmentFileRequired', 'no file code');
    const long = await upload(admin, ben, 'طويل.png', PNG, 'ع'.repeat(151));
    eq(long.status, 400, '151-character title');
    const ok150 = await upload(admin, ben, 'حد.png', PNG, 'ع'.repeat(150));
    eq(ok150.status, 200, '150-character title');
    const keeper = await userToken(admin, roleUser('Storekeeper'));
    const denied = await upload(keeper, ben, 'x.png', PNG);
    eq(denied.status, 403, 'Storekeeper upload');
    const seen = await api('GET', `/api/families/${ben}/attachments`, keeper);
    log(`bs A3.3: Storekeeper sees ${seen.length} attachment(s)`);
    eq(seen.length, 2, 'Storekeeper reads the list');
  });

  await s.proof('A3.4', 'The cap: 50 attachments upload, the 51st is 409 Beneficiary.AttachmentLimit', async () => {
    const t = await caseType('حد المرفقات');
    const ben = await beneficiary([t]);
    for (let i = 1; i <= 50; i += 1) {
      const r = await upload(admin, ben, `${i}.png`, PNG, `مرفق ${i}`);
      if (r.status !== 200) eq(r.status, 200, `upload ${i}`);
    }
    const over = await upload(admin, ben, '51.png', PNG, 'مرفق 51');
    log(`bs A3.4: count ${sql1(`select count(*) from ben."Attachments" where "FamilyId"='${ben}'`)}; 51st -> ${over.status} ${over.data?.title}`);
    eq(over.status, 409, '51st');
    eq(over.data?.title, 'Beneficiary.AttachmentLimit', 'limit code');
  });

  await s.proof('A3.6', 'The new file types: webp, doc, xls, docx (a ZIP with word/document.xml), xlsx (xl/workbook.xml) upload with their content types; a bare ZIP named .docx and an xlsx named .docx are 400 AttachmentContentMismatch', async () => {
    const t = await caseType('أنواع');
    const ben = await beneficiary([t]);
    const b64 = (x) => Buffer.from(x, 'base64');
    const DOCX = b64('UEsDBBQAAAAAAIIFUV0rhCYSBAAAAAQAAAARAAAAd29yZC9kb2N1bWVudC54bWw8eC8+UEsDBBQAAAAAAIIFUV3HHBc8CAAAAAgAAAATAAAAW0NvbnRlbnRfVHlwZXNdLnhtbDxUeXBlcy8+UEsBAhQDFAAAAAAAggVRXSuEJhIEAAAABAAAABEAAAAAAAAAAAAAAIABAAAAAHdvcmQvZG9jdW1lbnQueG1sUEsBAhQDFAAAAAAAggVRXcccFzwIAAAACAAAABMAAAAAAAAAAAAAAIABMwAAAFtDb250ZW50X1R5cGVzXS54bWxQSwUGAAAAAAIAAgCAAAAAbAAAAAAA');
    const XLSX = b64('UEsDBBQAAAAAAIIFUV0rhCYSBAAAAAQAAAAPAAAAeGwvd29ya2Jvb2sueG1sPHgvPlBLAwQUAAAAAACCBVFdxxwXPAgAAAAIAAAAEwAAAFtDb250ZW50X1R5cGVzXS54bWw8VHlwZXMvPlBLAQIUAxQAAAAAAIIFUV0rhCYSBAAAAAQAAAAPAAAAAAAAAAAAAACAAQAAAAB4bC93b3JrYm9vay54bWxQSwECFAMUAAAAAACCBVFdxxwXPAgAAAAIAAAAEwAAAAAAAAAAAAAAgAExAAAAW0NvbnRlbnRfVHlwZXNdLnhtbFBLBQYAAAAAAgACAH4AAABqAAAAAAA=');
    const BARE = b64('UEsDBBQAAAAAAIIFUV0rhCYSBAAAAAQAAAAJAAAAb3RoZXIueG1sPHgvPlBLAwQUAAAAAACCBVFdxxwXPAgAAAAIAAAAEwAAAFtDb250ZW50X1R5cGVzXS54bWw8VHlwZXMvPlBLAQIUAxQAAAAAAIIFUV0rhCYSBAAAAAQAAAAJAAAAAAAAAAAAAACAAQAAAABvdGhlci54bWxQSwECFAMUAAAAAACCBVFdxxwXPAgAAAAIAAAAEwAAAAAAAAAAAAAAgAErAAAAW0NvbnRlbnRfVHlwZXNdLnhtbFBLBQYAAAAAAgACAHgAAABkAAAAAAA=');
    const OLE = Buffer.concat([Buffer.from('D0CF11E0A1B11AE1', 'hex'), Buffer.alloc(100)]);
    const WEBP = Buffer.concat([Buffer.from('RIFF'), Buffer.from([0x24, 0, 0, 0]), Buffer.from('WEBPVP8 '), Buffer.alloc(20)]);
    const good = [['صورة.webp', WEBP, 'image/webp', true], ['تقرير.doc', OLE, 'application/msword', false], ['جدول.xls', OLE, 'application/vnd.ms-excel', false],
      ['تقرير.docx', DOCX, 'application/vnd.openxmlformats-officedocument.wordprocessingml.document', false],
      ['جدول.xlsx', XLSX, 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet', false]];
    for (const [name, bytes] of good) eq((await upload(admin, ben, name, bytes)).status, 200, name);
    const list = await api('GET', `/api/families/${ben}/attachments`, admin);
    for (const [name, , type, image] of good) {
      const a = list.find((x) => x.originalName === name);
      log(`bs A3.6: ${name} -> ${a.contentType} isImage=${a.isImage}`);
      eq(a.contentType, type, `${name} content type`);
      eq(a.isImage, image, `${name} isImage`);
    }
    for (const [name, bytes] of [['zip.docx', BARE], ['sheet.docx', XLSX], ['word.xlsx', DOCX], ['ole.pdf', OLE]]) {
      const r = await upload(admin, ben, name, bytes);
      eq(r.status, 400, name);
      eq(r.data?.title, 'Beneficiary.AttachmentContentMismatch', `${name} code`);
    }
  });

  await s.proof('A3.5', `Catalog ${EXPECTED_CATALOG} with the two attachment permissions; Seed.BeneficiaryAttachmentsV1 present; every role holding Beneficiaries.View holds Attachments.View (RR: but the Auditor and the SponsorshipOfficer), every role holding .Update holds .Manage`, async () => {
    const catalog = await api('GET', '/api/permissions/catalog', admin);
    const att = catalog.filter((p) => p.permission.startsWith('Inventory.Beneficiaries.Attachments.')).map((p) => `${p.permission}:${p.labelAr}`);
    log(`bs A3.5: catalog ${catalog.length}; ${att.join(' ; ')}; marker: ${sql1(`select "Description" from hr.settings where "Key"='Seed.BeneficiaryAttachmentsV1'`)}`);
    eq(catalog.length, EXPECTED_CATALOG, 'catalog');
    eq(att.length, 2, 'two attachment permissions');
    const missing = sql1(`select count(*) from hr."AspNetRoleClaims" h
      where h."ClaimType"='permissions' and h."ClaimValue" in ('Inventory.Beneficiaries.View','Inventory.Beneficiaries.Update')
        -- RR: these two read families without their personal attachments, on purpose (RoleCatalog)
        and h."RoleId" not in (select "Id" from hr."AspNetRoles" where "Name" in ('Auditor','SponsorshipOfficer'))
        and not exists (select 1 from hr."AspNetRoleClaims" g where g."RoleId"=h."RoleId" and g."ClaimType"='permissions'
          and g."ClaimValue" = case h."ClaimValue" when 'Inventory.Beneficiaries.View' then 'Inventory.Beneficiaries.Attachments.View'
                                                   else 'Inventory.Beneficiaries.Attachments.Manage' end)`);
    log(`bs A3.5: roles with View/Update but missing the matching attachment permission: ${missing}`);
    eq(missing, '0', 'every holder granted');
  });

  // ---------------- A4 ----------------
  const del = (id, token = admin) => request('DELETE', `/api/families/${id}`, { token });
  const deactivate = (id) => api('PUT', `/api/families/${id}/active`, admin, { isActive: false }, [204]);
  const GEN = FUND.general();
  const cash = await createAccount(admin, { nameAr: `KPROOF-BS خزينة ${f.tag}`, fundId: GEN, opening: 1000 });
  const loanPlaces = await loanSetup(f, admin, 'BS');
  let nid = 0;
  const nationalId = () => `2${String(parseInt(f.tag, 36) % 1e9).padStart(9, '0')}${String(7000 + (++nid)).padStart(4, '0')}`;
  const A4P = await f.product('BS-A4');
  // PNK/KV2 (review 2026-12-16): /api/meals answers 410 and the fixture has no kitchen; the meal-line link proofs are retired.
  const meal = await f.meal('BS-A4', [[A4P, 1]]).catch(() => null);
  const bsProduct = A4P; // INV2-S4: the product the draft entries name
  const links = {
    sponsorship: async (ben) => api('POST', '/api/finance/sponsorships', admin, {
      sponsorSupplierId: f.ids.donor, familyId: ben, fundId: null, categoryId: null, amount: 100, preset: 'Monthly', intervalUnit: null,
      intervalCount: null, startDate: today(), endDate: today(), purpose: `KPROOF-BS ${f.tag}`, notes: null }, [201]),
    expensePayee: async (ben, expected = [201]) => request('POST', '/api/finance/expenses', { token: admin, body: {
      date: today(), amount: 10, accountId: cash, categoryId: categoryId('GENERAL-EXP'), paymentMethod: null, payeeSupplierId: null, payeeFamilyId: ben,
      payeeText: null, reference: null, notes: 'KPROOF-BS', kitchenId: null, seasonId: null, productionOrderId: null } }),
    borrower: async (ben) => request('POST', '/api/finance/borrowers', { token: admin, body: {
      fullName: `KPROOF-BS مقترض ${f.tag}-${nid}`, nationalId: nationalId(), phone: null, centerId: loanPlaces.center, villageId: loanPlaces.village, familyId: ben, notes: null } }),
    // INV2-S4: Draft stock entries (Issue/Family, Receipt/FamilyReturn) on a product that is always there.
    distribution: async (ben) => f.familyIssue(ben, [[bsProduct, 1]], { submit: false, raw: true }),
    return: async (ben) => f.familyReturn(ben, [[bsProduct, 1]], { submit: false, raw: true }),
    mealLine: async (ben) => {
      const d = (await api('POST', '/api/meal-distributions', f.tokens.km, { kitchenId: f.ids.kitchen, date: today(), mode: 'Beneficiaries', recipientNote: 'KPROOF-BS' })).id;
      return request('POST', `/api/meal-distributions/${d}/lines`, { token: f.tokens.km, body: { mealId: meal, qty: 1, familyId: ben } });
    },
  };
  const kindOf = { sponsorship: 'كفالات', expensePayee: 'مستندات صرف للمستفيد', borrower: 'مقترضون', distribution: 'توزيعات', return: 'مرتجعات', mealLine: 'وجبات موزعة' };

  await s.proof('A4.1', 'Refusals before any probe: an unknown id 404, an active beneficiary 409 Beneficiary.Active, InventoryManager (no Delete) 403', async () => {
    const t = await caseType('حذف نشط');
    const ben = await beneficiary([t]);
    const missing = await del('01a14800-0000-7000-8000-0000000000ff');
    log(`bs A4.1: unknown -> ${missing.status} ${missing.data?.title}`);
    eq(missing.status, 404, 'unknown');
    await expectError('DELETE', `/api/families/${ben}`, admin, undefined, 409, 'Beneficiary.Active');
    await deactivate(ben);
    const im = await userToken(admin, roleUser('InventoryManager'));
    const denied = await del(ben, im);
    log(`bs A4.1: InventoryManager -> ${denied.status}`);
    eq(denied.status, 403, 'InventoryManager');
  });

  await s.proof('A4.2', 'One 409 Beneficiary.InUse per probe: a beneficiary linked once by each path (sponsorship, expense payee, borrower, distribution, return, meal line), then deactivated, cannot be deleted - the Arabic list names that link', async () => {
    const t = await caseType('حذف مرتبط');
    for (const [name, link] of Object.entries(links)) {
      const ben = await beneficiary([t]);
      const r = await link(ben);
      eq([200, 201].includes(r.status ?? 201), true, `${name} link created (${r.status ?? 201} ${r.data?.title ?? ''})`);
      await deactivate(ben);
      const body = await expectError('DELETE', `/api/families/${ben}`, admin, undefined, 409, 'Beneficiary.InUse');
      log(`bs A4.2: ${name} -> «${body.detail}» usages ${JSON.stringify(body.usages)}`);
      ok(body.detail.includes(`${kindOf[name]}: 1`), `${name}: «${kindOf[name]}: 1» in the message`);
      eq(body.usages.length, 1, `${name}: one usage row`);
      eq(sql1(`select count(*) from ben."Families" where "Id"='${ben}'`), '1', `${name}: still there`);
    }
  });

  await s.proof('A4.3', 'Inactive and unlinked: 204 - the row, its 2 case-type links, its attachment row and file are gone; the Delete audit row holds the snapshot (case-type and priority names, the attachment\'s title/name/size, seven zero probe counts)', async () => {
    const [t1, t2] = [await caseType('حذف أ'), await caseType('حذف ب')];
    const ben = await beneficiary([t1, t2], high.id);
    const up = await upload(admin, ben, 'وثيقة.pdf', PDF, 'وثيقة الحذف');
    eq(up.status, 200, 'attachment');
    const path = sql1(`select "StoragePath" from ben."Attachments" where "Id"='${up.data.id}'`);
    await deactivate(ben);
    const r = await del(ben);
    eq(r.status, 204, 'delete');
    const left = sql1(`select (select count(*) from ben."Families" where "Id"='${ben}') || ' ' ||
      (select count(*) from ben."FamilyCaseTypes" where "FamilyId"='${ben}') || ' ' ||
      (select count(*) from ben."Attachments" where "FamilyId"='${ben}')`);
    const full = root ? join(root, path) : null;
    log(`bs A4.3: row/links/attachments left = ${left}; file ${full ?? '(root not set)'} exists: ${full ? existsSync(full) : '-'}`);
    eq(left, '0 0 0', 'all rows gone');
    if (full) ok(!existsSync(full), 'file gone');
    const snap = JSON.parse(sql1(`select old_values->'deleteSnapshot' from shared.audit_logs where entity_name in ('Family','Beneficiary') and entity_id='${ben}' and action=3`));
    const deletes = sql1(`select string_agg(entity_name || ':' || action, ',' order by entity_name) from shared.audit_logs
      where action=3 and (entity_id='${ben}' or entity_id like '${ben},%' or entity_id='${up.data.id}')`);
    log(`bs A4.3: audit Delete rows ${deletes}`);
    log(`bs A4.3: snapshot ${JSON.stringify(snap)}`);
    eq(snap.caseTypesAr.length, 2, 'two case-type names');
    eq(snap.priorityAr, 'عالية', 'priority name');
    eq(snap.attachments[0].title, 'وثيقة الحذف', 'attachment title');
    eq(snap.attachments[0].sizeBytes, PDF.length, 'attachment size');
    eq(snap.usages.length, 8, 'eight probe counts (LR added the lendings probe; PTY rule 10 the party account row)');
    ok(snap.usages.every((u) => u.count === 0), 'every probe count is 0');
    ok(deletes.includes('Attachment:3') && deletes.includes('FamilyCaseType:3'), 'each removed row has its own Delete row'); // FC A1: the renamed entities
    const history = sql1(`select count(*) from shared.audit_logs where entity_id='${ben}' and action in (1,2)`);
    log(`bs A4.3: earlier audit rows about the beneficiary kept: ${history}`);
    ok(Number(history) >= 2, 'history kept');
  });

  await s.proof('A4.4', 'Every new link to an INACTIVE beneficiary is refused: distribution create and header change (Distribution.BeneficiaryInactive), return (Return.BeneficiaryInactive), meal line (MealDistribution.BeneficiaryInactive), expense payee (Finance.BeneficiaryInactive), borrower create and update (Finance.BeneficiaryInactive), sponsorship (Sponsorship.BeneficiaryInactive); an unknown beneficiary on a borrower 404', async () => {
    const t = await caseType('ربط غير نشط');
    const ben = await beneficiary([t]);
    const live = await beneficiary([t]);
    await deactivate(ben);
    const expect409 = (r, code, what) => { log(`bs A4.4: ${what} -> ${r.status} ${r.data?.title}`); eq(r.status, 409, what); eq(r.data?.title, code, `${what} code`); };
    // INV2-S4: the stock-entry code (StockEntry.FamilyInactive) replaces Distribution./Return.BeneficiaryInactive.
    expect409(await links.distribution(ben), 'StockEntry.FamilyInactive', 'distribution');
    const d = (await links.distribution(live)).data.id;
    const header = { entryType: 'Issue', purpose: 'Family', postingDate: today(), sourceWarehouseId: f.ids.main, targetWarehouseId: null, supplierId: null, familyId: ben,
      beneficiaryId: null, kitchenId: null, kitchenRequestId: null, purchaseOrderId: null, sourceEntryId: null, stockSource: 'Any', stockSourceSupplierId: null, reason: null, referenceNumber: null, notes: null };
    expect409(await request('PUT', `/api/inventory/stock-entries/${d}`, { token: admin, body: { header, lines: [{ productId: bsProduct, quantity: 1 }] } }),
      'StockEntry.FamilyInactive', 'distribution header change');
    expect409(await links.return(ben), 'StockEntry.FamilyInactive', 'return');
    expect409(await links.mealLine(ben), 'MealDistribution.BeneficiaryInactive', 'meal line');
    expect409(await links.expensePayee(ben), 'Finance.BeneficiaryInactive', 'expense payee');
    expect409(await links.borrower(ben), 'Finance.BeneficiaryInactive', 'borrower');
    const b = (await links.borrower(null)).data.id;
    const upd = await request('PUT', `/api/finance/borrowers/${b}`, { token: admin, body: {
      fullName: `KPROOF-BS مقترض ${f.tag}-u`, nationalId: sql1(`select "NationalId" from fin."Borrowers" where "Id"='${b}'`), phone: null,
      centerId: loanPlaces.center, villageId: loanPlaces.village, familyId: ben, notes: null } });
    expect409(upd, 'Finance.BeneficiaryInactive', 'borrower update');
    const unknown = await links.borrower('01a14800-0000-7000-8000-0000000000fe');
    log(`bs A4.4: borrower with an unknown beneficiary -> ${unknown.status} ${unknown.data?.title}`);
    eq(unknown.status, 404, 'borrower unknown beneficiary');
    expect409(await request('POST', '/api/finance/sponsorships', { token: admin, body: {
      sponsorSupplierId: f.ids.donor, familyId: ben, fundId: null, categoryId: null, amount: 100, preset: 'Monthly', intervalUnit: null,
      intervalCount: null, startDate: today(), endDate: today(), purpose: `KPROOF-BS ${f.tag}`, notes: null } }), 'Sponsorship.BeneficiaryInactive', 'sponsorship');
  });

  await s.proof('A4.5', 'The race guard: while a session holds the delete lock (exclusive advisory key of the beneficiary) a distribution create for it waits, and goes through once the lock is released', async () => {
    const t = await caseType('قفل');
    const ben = await beneficiary([t]);
    const hex = ben.replace(/-/g, '').slice(20);
    const key = (0x424Cn << 48n) | BigInt(`0x${hex}`);
    const args = ['-U', 'postgres', '-d', DB, '-Atc', `begin; select pg_advisory_xact_lock(${key}); select pg_sleep(3); commit;`];
    const holder = MODE === 'LOCAL'
      ? spawn('docker', ['exec', PG_CONTAINER, 'psql', ...args])
      : spawn('psql', ['-h', 'localhost', '-p', '5544', ...args], { env: process.env });
    const held = new Promise((resolve) => holder.on('exit', resolve));
    for (let i = 0; i < 40 && sql1(`select count(*) from pg_locks where locktype='advisory' and granted and ((classid::bigint << 32) | objid::bigint) = ${key}`) === '0'; i += 1) {
      await new Promise((r) => setTimeout(r, 100));
    }
    const started = Date.now();
    const r = await links.distribution(ben);
    const waited = Date.now() - started;
    await held;
    log(`bs A4.5: key ${key}; distribution create -> ${r.status} after ${waited} ms (the holder slept 3000 ms)`);
    eq(r.status, 201, 'create went through');
    ok(waited >= 1500, 'it waited for the delete lock');
  });

  await s.proof('A4.6', `Catalog ${EXPECTED_CATALOG}; Inventory.Beneficiaries.Delete is held by Admin only; Seed.BeneficiaryDeleteV1 present`, async () => {
    const catalog = await api('GET', '/api/permissions/catalog', admin);
    const p = catalog.find((x) => x.permission === 'Inventory.Beneficiaries.Delete');
    const holders = sql1(`select string_agg(r."Name", ',' order by r."Name") from hr."AspNetRoleClaims" c join hr."AspNetRoles" r on r."Id"=c."RoleId"
      where c."ClaimType"='permissions' and c."ClaimValue"='Inventory.Beneficiaries.Delete'`);
    log(`bs A4.6: catalog ${catalog.length}; ${p?.permission} «${p?.labelAr}» dangerous=${p?.isDangerous}; held by ${holders}; marker: ${sql1(`select "Description" from hr.settings where "Key"='Seed.BeneficiaryDeleteV1'`)}`);
    eq(catalog.length, EXPECTED_CATALOG, 'catalog');
    eq(p?.isDangerous, true, 'dangerous');
    eq(holders, 'Admin', 'Admin only');
  });

  // ---------------- A5 ----------------
  const addMonths = (iso, n) => {
    const [y, m, d] = iso.split('-').map(Number);
    const first = new Date(Date.UTC(y, m - 1 + n, 1));
    const last = new Date(Date.UTC(first.getUTCFullYear(), first.getUTCMonth() + 1, 0)).getUTCDate();
    return `${first.getUTCFullYear()}-${String(first.getUTCMonth() + 1).padStart(2, '0')}-${String(Math.min(d, last)).padStart(2, '0')}`;
  };
  const addDays = (iso, n) => new Date(Date.parse(`${iso}T00:00:00Z`) + n * 86400000).toISOString().slice(0, 10);
  const spT = await caseType('كفالة');
  const sponsorship = async ({ amount = 1000, preset = 'Monthly', start = today(), end = null, activate = true } = {}) => {
    const ben = await beneficiary([spT]);
    const id = (await api('POST', '/api/finance/sponsorships', admin, {
      sponsorSupplierId: f.ids.donor, familyId: ben, fundId: null, categoryId: null, amount, preset, intervalUnit: null, intervalCount: null,
      startDate: start, endDate: end, purpose: `KPROOF-BS كفالة ${f.tag}`, notes: null }, [201])).id;
    if (activate) await api('POST', `/api/finance/sponsorships/${id}/activate`, admin, undefined, [204]);
    return id;
  };
  const sdetail = (id) => api('GET', `/api/finance/sponsorships/${id}`, admin);
  const rowCount = (id) => Number(sql1(`select count(*) from fin."SponsorshipInstallments" where "SponsorshipId" = '${id}'`));
  const lastStart = (id) => sql1(`select max("PeriodStart") from fin."SponsorshipInstallments" where "SponsorshipId" = '${id}'`);
  const paidList = (id) => sql1(`select string_agg("PaidAmount"::text, ',' order by "SeqNo") from fin."SponsorshipInstallments" where "SponsorshipId" = '${id}'`);
  const spPay = async (id, amount, date = today()) =>
    (await api('POST', `/api/finance/sponsorships/${id}/payments`, admin, { amount, date, accountId: cash, paymentMethod: null, reference: null, notes: null }, [201])).id;
  const consistent = (label) => {
    const problems = sql(`${readFileSync(join(REPO, 'scripts/kproof/sql/fin_sponsorship_check.sql'), 'utf8')}`);
    eq(problems, '', `${label}: fin_sponsorship_check.sql`);
  };
  // A shift of every date of one sponsorship back by n days (simulates n days passing; dev data only, tagged).
  const shiftBack = (id, n) => sql(`update fin."Sponsorships" set "StartDate" = "StartDate" - ${n} where "Id" = '${id}';
    update fin."SponsorshipInstallments" set "PeriodStart" = "PeriodStart" - ${n}, "PeriodEnd" = "PeriodEnd" - ${n}, "DueDate" = "DueDate" - ${n}
    where "SponsorshipId" = '${id}'`);

  await s.proof('A5.1', 'An open-ended monthly sponsorship (no endDate) gets the rolling window: every period starting up to today + 12 months; isOpenEnded; only the started period counts in the totals', async () => {
    const id = await sponsorship({ amount: 1000 });
    const d = await sdetail(id);
    const horizon = addMonths(today(), 12);
    log(`bs A5.1: rows ${rowCount(id)} (${d.installments[0].periodStart} … ${lastStart(id)}, horizon ${horizon}); endDate ${d.endDate}; isOpenEnded ${d.isOpenEnded}; totals ${JSON.stringify(d.totals)}`);
    eq(d.endDate, null, 'no end date');
    eq(d.isOpenEnded, true, 'isOpenEnded');
    eq(rowCount(id), 13, 'periods 0..12 (the 13th starts exactly at today + 12 months)');
    eq(lastStart(id), horizon, 'the last period starts at the horizon');
    eq(d.totals.expected, 1000, 'expected: the started period only');
    eq(d.totals.remaining, 1000, 'remaining: the started period only');
    eq(sql1(`select "IsOpenEnded" from fin."Sponsorships" where "Id" = '${id}'`), 't', 'stored generated column');
  });

  await s.proof('A5.2', 'A closed-ended sponsorship behaves as before: the whole schedule to its end date, isOpenEnded false, nothing past the end', async () => {
    const end = addMonths(today(), 5);
    const id = await sponsorship({ amount: 300, end });
    const d = await sdetail(id);
    log(`bs A5.2: rows ${rowCount(id)}, endDate ${d.endDate}, isOpenEnded ${d.isOpenEnded}, last period ${lastStart(id)}, expected ${d.totals.expected}`);
    eq(d.endDate, end, 'end date kept');
    eq(d.isOpenEnded, false, 'not open-ended');
    eq(rowCount(id), 6, 'months 0..5');
    eq(d.totals.expected, 1800, 'every period counts (6 × 300)');
  });

  await s.proof('A5.3', 'R4 MakeOpenEnded: a closed-ended sponsorship with 3 months left becomes open-ended - the end date goes and the schedule reaches 12 months ahead; amend changes only the amount', async () => {
    const id = await sponsorship({ amount: 500, end: addMonths(today(), 2) });
    eq(rowCount(id), 3, '3 months before');
    await api('POST', `/api/finance/sponsorships/${id}/amend`, admin, { amount: 600, effectiveDate: addDays(today(), 1), makeOpenEnded: true }, [204]);
    const d = await sdetail(id);
    log(`bs A5.3: rows ${rowCount(id)}, endDate ${d.endDate}, isOpenEnded ${d.isOpenEnded}, expected ${sql1(`select string_agg("ExpectedAmount"::text, ',' order by "SeqNo") from fin."SponsorshipInstallments" where "SponsorshipId" = '${id}'`)}`);
    eq(d.endDate, null, 'end date removed');
    eq(d.isOpenEnded, true, 'open-ended');
    eq(rowCount(id), 13, '12 months ahead');
    eq(lastStart(id), addMonths(today(), 12), 'to the horizon');
    eq(d.installments[0].expectedAmount, 500, 'the started period keeps 500');
    ok(d.installments.slice(1).every((i) => i.expectedAmount === 600), 'every later period expects the new 600');
  });

  await s.proof('A5.4', 'R2 Resume extends: a weekly open-ended sponsorship suspended while two weeks pass (dates shifted back) gains exactly two weeks on Resume', async () => {
    const id = await sponsorship({ amount: 100, preset: 'Weekly' });
    const before = rowCount(id);
    await api('POST', `/api/finance/sponsorships/${id}/suspend`, admin, { fromDate: today() }, [204]);
    shiftBack(id, 14);
    await api('POST', `/api/finance/sponsorships/${id}/resume`, admin, undefined, [204]);
    const after = rowCount(id);
    log(`bs A5.4: rows ${before} → ${after}; last period ${lastStart(id)} (horizon ${addMonths(today(), 12)})`);
    eq(after - before, 2, 'two weeks added');
    ok(lastStart(id) <= addMonths(today(), 12) && addDays(lastStart(id), 7) > addMonths(today(), 12), 'the window ends at the horizon');
  });

  await s.proof('A5.5', 'BS-A9 (D1, replaces the A5 rule): 1,500 on 1,000/month with only this month started → this month 1,000, next month 500 (an advance), nothing left as income, no credit row', async () => {
    const id = await sponsorship({ amount: 1000 });
    const p = await spPay(id, 1500);
    await approve(admin, p, [200]);
    const credit = sql1(`select count(*) from fin."SponsorshipAllocations" where "TransactionId" = '${p}' and "InstallmentId" is null`);
    const allocated = sql1(`select coalesce(sum("Amount"), 0) from fin."SponsorshipAllocations" where "TransactionId" = '${p}' and not "IsReversed"`);
    log(`bs A5.5: paid ${paidList(id).split(',').slice(0, 3).join(',')}…; allocated ${allocated}; credit rows ${credit}`);
    eq(paidList(id).split(',').slice(0, 2).join(','), '1000.00,500.00', 'this month paid, 500 ahead into next month');
    eq(allocated, '1500.00', 'the whole payment allocated');
    eq(credit, '0', 'no credit row');
    consistent('A5.5');
  });

  await s.proof('A5.6', 'R5 partly paid first: started a month ago, 600 then 1,000 → last month 1,000 (400 topped up), this month 600', async () => {
    const id = await sponsorship({ amount: 1000, start: addMonths(today(), -1) });
    await approve(admin, await spPay(id, 600), [200]);
    eq(paidList(id).split(',').slice(0, 2).join(','), '600.00,0.00', 'after 600');
    await approve(admin, await spPay(id, 1000), [200]);
    log(`bs A5.6: paid ${paidList(id).split(',').slice(0, 3).join(',')}…`);
    eq(paidList(id).split(',').slice(0, 2).join(','), '1000.00,600.00', 'after 1,000: 400 to the partly paid one, 600 to this month');
    consistent('A5.6');
  });

  await s.proof('A5.7', 'R5 a payment dated in the future → 400 Finance.FutureDate (the existing rule; it is the allocation’s as-of date)', async () => {
    const id = await sponsorship({ amount: 1000 });
    await expectError('POST', `/api/finance/sponsorships/${id}/payments`, admin,
      { amount: 1000, date: addDays(today(), 1), accountId: cash, paymentMethod: null, reference: null, notes: null }, 400, 'Finance.FutureDate');
  });

  // BS-A9: the money definitions behind the dashboard and R-S1/R-S3, as SQL (approved, by document date, reversals on their own date).
  const sqlTotals = (where) => sql1(`select
      coalesce(sum(case when t."Type" = 1 and t."SponsorshipId" is not null then t."Amount"
                        when t."Type" = 5 and o."Type" = 1 and o."SponsorshipId" is not null then -t."Amount" else 0 end), 0) || ' ' ||
      coalesce(sum(case when t."Type" = 2 and t."PayeeFamilyId" in (select "FamilyId" from fin."Sponsorships" where "Status" <> 1) then t."Amount"
                        when t."Type" = 5 and o."Type" = 2 and o."PayeeFamilyId" in (select "FamilyId" from fin."Sponsorships" where "Status" <> 1) then -t."Amount" else 0 end), 0)
      from fin."FinancialTransactions" t left join fin."FinancialTransactions" o on o."Id" = t."ReversesTransactionId"
      where t."Status" = 3 ${where}`).split(' ').map(Number);

  await s.proof('A5.8', 'Dashboard money (BS-A9 shape): collectedInRange and paidOutInRange = SQL for a given range; an out-of-scope fund 404; a fund with nothing → zeros and []; from > to → 400', async () => {
    const sid = await sponsorship({ amount: 250 });
    const ben = sql1(`select "FamilyId" from fin."Sponsorships" where "Id" = '${sid}'`);
    const exp = (await api('POST', '/api/finance/expenses', admin, {
      date: today(), amount: 40, accountId: cash, categoryId: categoryId('GENERAL-EXP'), paymentMethod: null, payeeSupplierId: null, payeeFamilyId: ben,
      payeeText: null, reference: null, notes: 'KPROOF-BS', kitchenId: null, seasonId: null, productionOrderId: null }, [201])).id;
    await api('POST', `/api/finance/transactions/${exp}/submit`, admin, undefined, [204]);
    await approve(admin, exp, [200]);
    const from = addDays(today(), -30);
    const ranged = await api('GET', `/api/finance/sponsorships/dashboard?from=${from}&to=${today()}`, admin);
    const [rc, rp] = sqlTotals(`and t."Date" between '${from}' and '${today()}'`);
    log(`bs A5.8: range ${from}..${today()}: collected ${ranged.collectedInRange} / paid out ${ranged.paidOutInRange}; SQL ${rc} / ${rp}`);
    eq(ranged.collectedInRange, rc, 'collectedInRange = SQL');
    eq(ranged.paidOutInRange, rp, 'paidOutInRange = SQL');
    ok(ranged.paidOutInRange >= 40, 'the sponsored payee expense counts');
    await expectError('GET', '/api/finance/sponsorships/dashboard?fundId=01a14800-0000-7000-8000-0000000000fd', admin, undefined, 404, 'Finance.FundNotFound');
    const empty = await api('GET', `/api/finance/sponsorships/dashboard?fundId=${FUND.loan()}`, admin);
    log(`bs A5.8: loan fund -> ${JSON.stringify(empty)}`);
    ok(empty.paidOutInRange === 0 && empty.collectedInRange === 0 && empty.currentMonth.required === 0 && empty.lateEarlierMonths === 0
      && empty.sponsors.length === 0 && empty.sponsorsTotal === 0, 'an empty fund: zeros and []');
    await expectError('GET', `/api/finance/sponsorships/dashboard?from=${today()}&to=${from}`, admin, undefined, 400);
  });

  await s.proof('A5.9', 'The daily job (AMS_BS_FAST_JOB=1 only): two runs add nothing; a week shifted back adds exactly one row; 20 shifts raced against payment approvals - every approval 200, every row added, zero 40P01', async () => {
    if (process.env.AMS_BS_FAST_JOB !== '1') {
      log('bs A5.9: skipped - set AMS_BS_FAST_JOB=1 with the API booted with Finance__SponsorshipScheduleJobTickSeconds=1 and Finance__SponsorshipScheduleJobIntervalMinutes=0');
      return;
    }
    const wait = (ms) => new Promise((r) => setTimeout(r, ms));
    const runs = () => apiLogCount('SponsorshipScheduleJob:');
    const id = await sponsorship({ amount: 100, preset: 'Weekly' });
    const rows0 = rowCount(id);
    const r0 = runs();
    await wait(3500);
    log(`bs A5.9: rows ${rows0} → ${rowCount(id)} across ${runs() - r0} job runs`);
    ok(runs() - r0 >= 2, 'the job ran at least twice');
    eq(rowCount(id), rows0, 'two runs add nothing');
    shiftBack(id, 7);
    await wait(2500);
    log(`bs A5.9: after one week shifted back: rows ${rowCount(id)}`);
    eq(rowCount(id), rows0 + 1, 'exactly one week added');
    const deadlocks = apiLogCount('40P01');
    const statuses = [];
    for (let i = 0; i < 20; i += 1) {
      const p = await spPay(id, 10);
      shiftBack(id, 7);
      statuses.push((await request('POST', `/api/finance/transactions/${p}/approve`, { token: admin })).status);
      await wait(400);
    }
    await wait(2500);
    log(`bs A5.9: 20 rounds: approvals ${[...new Set(statuses)].join(',')}; rows ${rowCount(id)} (expected ${rows0 + 21}); 40P01 ${deadlocks} → ${apiLogCount('40P01')}`);
    ok(statuses.every((x) => x === 200), 'every approval 200');
    eq(rowCount(id), rows0 + 21, 'every shifted week added');
    eq(apiLogCount('40P01') - deadlocks, 0, 'zero 40P01');
    consistent('A5.9');
  });

  // ---------------- A8 (review fixes) / A9 (late rule, dashboard, reports) ----------------
  const ctx = {};
  const wait = (ms) => new Promise((r) => setTimeout(r, ms));
  const daysBetween = (a, b) => Math.round((Date.parse(`${b}T00:00:00Z`) - Date.parse(`${a}T00:00:00Z`)) / 86400000);
  const monthStart = `${today().slice(0, 8)}01`;
  const ISO = /\b\d{4}-\d{2}-\d{2}\b/;
  const DMY = /\b\d{2}\/\d{2}\/\d{4}\b/;
  const csvOf = async (path) => {
    const res = await fetch(`${API_URL}${path}`, { headers: { Authorization: `Bearer ${admin}` } });
    return { status: res.status, text: (await res.text()).replace(/^﻿/, '') };
  };
  const late = (id) => sql1(`select count(*) || ' ' || coalesce(sum("ExpectedAmount" - "PaidAmount"), 0) from fin."SponsorshipInstallments"
    where "SponsorshipId" = '${id}' and "State" = 1 and "PeriodStart" <= '${today()}' and "DueDate" <= '${today()}' and "PaidAmount" < "ExpectedAmount"`);

  await s.proof('A8.1', 'M5 (AMS_BS_JOB_RETRY=1 only): one sponsorship failing to extend (an injected SeqNo collision) is logged with its id and counted; every other candidate is still extended; the run is retried within RetryMinutes, not the interval; once fixed it is extended', async () => {
    if (process.env.AMS_BS_JOB_RETRY !== '1') {
      log('bs A8.1: skipped - set AMS_BS_JOB_RETRY=1 with the API booted with Finance__SponsorshipScheduleJobTickSeconds=1, Finance__SponsorshipScheduleJobIntervalMinutes=2 and Finance__SponsorshipScheduleJobRetryMinutes=0');
      return;
    }
    const x = await sponsorship({ amount: 100, preset: 'Weekly' });
    const y = await sponsorship({ amount: 100, preset: 'Weekly' });
    const n = rowCount(x);
    const yRows = rowCount(y);
    // P7: the injected row starts today (<= the horizon), so x stays a job candidate; SeqNo n+2 collides with the job's first new row.
    sql(`insert into fin."SponsorshipInstallments" ("Id","SponsorshipId","SeqNo","PeriodStart","PeriodEnd","DueDate","ExpectedAmount","PaidAmount","State","IsActive","CreatedAtUtc")
      values (gen_random_uuid(), '${x}', ${n + 2}, '${today()}', '${today()}', '${today()}', 100, 0, 1, true, now())`);
    shiftBack(x, 14);
    shiftBack(y, 7);
    const failedText = `extension failed for sponsorship ${x}`;
    for (let i = 0; i < 180 && apiLogCount(failedText) === 0; i += 1) await wait(1000);
    const failures1 = apiLogCount(failedText);
    await wait(4000);
    const failures2 = apiLogCount(failedText);
    log(`bs A8.1: x ${x} rows ${n} (+1 injected); y ${y} rows ${yRows} → ${rowCount(y)}; failure lines ${failures1} → ${failures2} in 4 s; runs with failures ${apiLogCount('1 failure(s)')}`);
    ok(failures1 >= 1, 'the failure is logged with the sponsorship id');
    eq(rowCount(y), yRows + 1, 'the other candidate was extended in the same run');
    ok(failures2 > failures1, 'retried within RetryMinutes (0), not after the 2-minute interval');
    ok(apiLogCount('1 failure(s)') >= 1, 'LogRun counts the failure');
    sql(`delete from fin."SponsorshipInstallments" where "SponsorshipId" = '${x}' and "SeqNo" = ${n + 2} and "PaidAmount" = 0 and "PeriodEnd" = "PeriodStart"`);
    for (let i = 0; i < 20 && rowCount(x) < n + 2; i += 1) await wait(1000);
    const failures3 = apiLogCount(failedText);
    await wait(4000);
    log(`bs A8.1: after removing the injected row: x rows ${rowCount(x)}; failure lines ${failures3} → ${apiLogCount(failedText)}`);
    eq(rowCount(x), n + 2, 'x extended by its two weeks once fixed');
    eq(apiLogCount(failedText), failures3, 'no more failures');
    consistent('A8.1');
  });

  await s.proof('A8.2', 'M3: an inactive beneficiary whose only link is a cancelled sponsorship → 409 Beneficiary.InUse «كفالات: 1 (منها 1 ملغاة)»; the usages extension carries cancelled 1', async () => {
    const sid = await sponsorship({ amount: 100 });
    const ben = sql1(`select "FamilyId" from fin."Sponsorships" where "Id" = '${sid}'`);
    await api('POST', `/api/finance/sponsorships/${sid}/cancel`, admin, { reason: 'KPROOF-BS إلغاء' }, [204]);
    await deactivate(ben);
    const r = await del(ben);
    log(`bs A8.2: ${r.status} ${r.data?.title} «${r.data?.detail}» usages ${JSON.stringify(r.data?.usages)}`);
    eq(r.status, 409, '409');
    eq(r.data?.title, 'Beneficiary.InUse', 'code');
    ok(r.data?.detail?.includes('كفالات: 1 (منها 1 ملغاة)'), 'the detail names the cancelled share');
    eq(r.data?.usages?.[0]?.cancelled, 1, 'usages.cancelled');
  });

  await s.proof('A8.3', 'L-A: an upload waits while a delete holds the beneficiary key, then succeeds (200); after a delete committed first the upload is 404 - never a 500', async () => {
    const t = await caseType('رفع');
    const ben = await beneficiary([t]);
    const hex = ben.replace(/-/g, '').slice(20);
    const key = (0x424Cn << 48n) | BigInt(`0x${hex}`);
    const args = ['-U', 'postgres', '-d', DB, '-Atc', `begin; select pg_advisory_xact_lock(${key}); select pg_sleep(3); commit;`];
    const holder = MODE === 'LOCAL'
      ? spawn('docker', ['exec', PG_CONTAINER, 'psql', ...args])
      : spawn('psql', ['-h', 'localhost', '-p', '5544', ...args], { env: process.env });
    const held = new Promise((resolve) => holder.on('exit', resolve));
    for (let i = 0; i < 40 && sql1(`select count(*) from pg_locks where locktype='advisory' and granted and ((classid::bigint << 32) | objid::bigint) = ${key}`) === '0'; i += 1) {
      await wait(100);
    }
    const started = Date.now();
    const r = await upload(admin, ben, 'قفل.png', PNG);
    const waited = Date.now() - started;
    await held;
    log(`bs A8.3: upload under the held key -> ${r.status} after ${waited} ms; file on disk ${r.data?.id ? existsSync(join(root, sql1(`select "StoragePath" from ben."Attachments" where "Id" = '${r.data.id}'`))) : '-'}`);
    eq(r.status, 200, 'the upload went through');
    ok(waited >= 1500, 'it waited for the delete key');
    const gone = await beneficiary([t]);
    await deactivate(gone);
    eq((await del(gone)).status, 204, 'deleted first');
    const late404 = await upload(admin, gone, 'متأخر.png', PNG);
    log(`bs A8.3: upload after the delete -> ${late404.status} ${late404.data?.title}`);
    eq(late404.status, 404, '404, not 500');
    eq(late404.data?.title, 'Beneficiary.NotFound', 'Beneficiary.NotFound');
  });

  await s.proof('A8.4', 'L6: the sponsorships CSV grouped by sponsorship has start date, end date (dd/MM/yyyy) and «مفتوحة» columns', async () => {
    const id = await sponsorship({ amount: 120 });
    const number = sql1(`select "Number" from fin."Sponsorships" where "Id" = '${id}'`);
    const { status, text } = await csvOf('/api/finance/reports/sponsorships?groupBy=sponsorship&format=csv');
    const lines = text.split(/\r?\n/);
    const row = lines.find((l) => l.includes(number)) ?? '';
    log(`bs A8.4: ${status}; header «${lines[0]}»; row «${row}»`);
    eq(status, 200, 'CSV');
    // SPM (S5): two monthly-model columns are APPENDED after these three; the three keep their positions (11-13).
    const head = lines[0].split(',');
    ok(head.slice(10, 13).join(',') === 'تاريخ البدء,تاريخ الانتهاء,مفتوحة', 'the three columns');
    ok(row.split(',').slice(10, 13).join(',') === `${today().split('-').reverse().join('/')},,نعم`, 'start dd/MM/yyyy, no end, open-ended نعم');
    ok(!ISO.test(text), 'no ISO date');
  });

  await s.proof('A8.5', 'M1: the release checklist exists (backup + FullNameEn CSV before migrating; deploy with web BS-W0b, W1…W6; bs_snap dropped after)', async () => {
    const file = join(REPO, 'deploy/BS-RELEASE-CHECKLIST.md');
    const text = readFileSync(file, 'utf8');
    log(`bs A8.5: ${file}: ${text.split('\n').filter((l) => /^## |^\d\. /.test(l)).join(' | ')}`);
    ok(text.includes('pg_dump') && text.includes('FullNameEn') && text.includes('BS-W0b') && text.includes('DROP SCHEMA bs_snap CASCADE'), 'the three steps');
  });

  const shiftToMonth = (id, k) => shiftBack(id, daysBetween(addMonths(today(), -k), today()));

  await s.proof('A9.1', 'D1 advance + P1: closed-ended 12 × 1,000, pay 6,000 in month 1 → months 1-6 paid, late 0, Advance 5,000, Remaining 6,000, rate 100 %; open-ended twin → Remaining 0; two months on → still not late; month 7 started unpaid → late', async () => {
    const closed = await sponsorship({ amount: 1000, end: addMonths(today(), 11) });
    const open = await sponsorship({ amount: 1000 });
    const pc = await spPay(closed, 6000);
    await approve(admin, pc, [200]);
    await approve(admin, await spPay(open, 6000), [200]);
    const c = await sdetail(closed);
    const o = await sdetail(open);
    log(`bs A9.1: closed paid ${paidList(closed)}; totals ${JSON.stringify(c.totals)}; SQL late ${late(closed)}`);
    log(`bs A9.1: open paid ${paidList(open).split(',').slice(0, 8).join(',')}…; totals ${JSON.stringify(o.totals)}`);
    eq(paidList(closed).split(',').slice(0, 7).join(','), '1000.00,1000.00,1000.00,1000.00,1000.00,1000.00,0.00', 'months 1-6 paid');
    eq(c.totals.overdueCount, 0, 'nothing late');
    eq(late(closed), '0 0', 'SQL: nothing late');
    eq(c.totals.advance, 5000, 'Advance 5,000');
    eq(c.totals.remaining, 6000, 'P1: Remaining 6,000 (not 11,000)');
    eq(c.totals.collectionRate, 100, 'rate 100 %');
    eq(o.totals.advance, 5000, 'open-ended Advance 5,000');
    eq(o.totals.remaining, 0, 'P1: open-ended Remaining 0');
    eq(o.totals.collectionRate, 100, 'open-ended rate 100 %');
    ctx.closedPayment = pc;
    ctx.closed = closed;
    shiftToMonth(closed, 2);
    const c2 = await sdetail(closed);
    log(`bs A9.1: two months on: started ${sql1(`select count(*) from fin."SponsorshipInstallments" where "SponsorshipId" = '${closed}' and "PeriodStart" <= '${today()}'`)}; late ${c2.totals.overdueCount}; SQL ${late(closed)}`);
    eq(c2.totals.overdueCount, 0, 'still nothing late');
    shiftBack(closed, daysBetween(addMonths(today(), -6), today()) - daysBetween(addMonths(today(), -2), today()));
    const c7 = await sdetail(closed);
    log(`bs A9.1: month 7 started: late ${c7.totals.overdueCount} / ${c7.totals.overdue}; SQL ${late(closed)}; 7th isOverdue ${c7.installments[6].isOverdue}`);
    eq(c7.totals.overdueCount, 1, 'month 7 is late');
    eq(late(closed), `1 1000.00`, 'SQL: one late row, 1,000');
    eq(c7.installments[6].isOverdue, true, 'the 7th installment is flagged');
  });

  await s.proof('A9.2', 'D1 partial: pay 600 in month 1 → month 1 late from day 1 (grace 0) with 400 remaining; month 2 not late before it starts', async () => {
    const id = await sponsorship({ amount: 1000, end: addMonths(today(), 2) });
    await approve(admin, await spPay(id, 600), [200]);
    const d = await sdetail(id);
    log(`bs A9.2: paid ${paidList(id)}; late ${d.totals.overdueCount} / ${d.totals.overdue}; flags ${d.installments.map((i) => i.isOverdue).join(',')}; SQL ${late(id)}`);
    eq(d.installments[0].isOverdue, true, 'month 1 late (due today, grace 0)');
    eq(d.totals.overdue, 400, '400 late');
    eq(d.installments[1].isOverdue, false, 'month 2 not late');
    eq(late(id), '1 400.00', 'SQL');
  });

  await s.proof('A9.3', 'D1b + P2: open-ended - 18 months paid → 18 rows, nothing left as income; 70 months paid → 1 started + 60 ahead = 61 paid, 9,000 stays income; a Suspended open-ended sponsorship grows nothing (the leftover is income)', async () => {
    const a = await sponsorship({ amount: 1000 });
    const pa = await spPay(a, 18000);
    await approve(admin, pa, [200]);
    const allocated = (p) => sql1(`select coalesce(sum("Amount"), 0) from fin."SponsorshipAllocations" where "TransactionId" = '${p}' and not "IsReversed"`);
    log(`bs A9.3: 18 months: rows ${rowCount(a)}, paid rows ${sql1(`select count(*) from fin."SponsorshipInstallments" where "SponsorshipId" = '${a}' and "PaidAmount" = "ExpectedAmount"`)}, allocated ${allocated(pa)}`);
    eq(rowCount(a), 18, 'the schedule grew past 13 to 18');
    eq(allocated(pa), '18000.00', 'nothing left as income');
    const b = await sponsorship({ amount: 1000 });
    const pb = await spPay(b, 70000);
    await approve(admin, pb, [200]);
    const ahead = sql1(`select count(*) from fin."SponsorshipInstallments" where "SponsorshipId" = '${b}' and "PeriodStart" > '${today()}'`);
    log(`bs A9.3: 70 months: rows ${rowCount(b)}, ahead ${ahead}, allocated ${allocated(pb)} → income left ${70000 - Number(allocated(pb))}`);
    eq(rowCount(b), 61, '61 rows');
    eq(ahead, '60', '60 ahead');
    eq(allocated(pb), '61000.00', '61 paid');
    const c = await sponsorship({ amount: 1000 });
    await api('POST', `/api/finance/sponsorships/${c}/suspend`, admin, { fromDate: today() }, [204]);
    const before = rowCount(c);
    const pc = await spPay(c, 3000);
    await approve(admin, pc, [200]);
    log(`bs A9.3: suspended: rows ${before} → ${rowCount(c)}, allocated ${allocated(pc)}`);
    eq(rowCount(c), before, 'P2: no new rows on a Suspended sponsorship');
    eq(allocated(pc), '0', 'P2: the leftover is income');
    consistent('A9.3');
  });

  await s.proof('A9.4', 'Reversing the 6,000 advance payment → every installment back to 0; fin_sponsorship_check 0 rows', async () => {
    const rev = await reverse(admin, ctx.closedPayment);
    await approve(admin, rev, [200]);
    log(`bs A9.4: paid ${paidList(ctx.closed)}`);
    ok(paidList(ctx.closed).split(',').every((x) => x === '0.00'), 'all back to 0');
    consistent('A9.4');
  });

  const donor2 = (await api('POST', '/api/suppliers', admin, { nameAr: `KPROOF-BS كافل ثلاثي ${f.tag}`, supplierType: 'DonorIndividual', phone: '01000000123', email: 'kproof-bs@example.org', address: null, contactPerson: null, taxNumber: null, notes: 'KPROOF-BS' })).id;
  const sponsorDueSql = (sponsor, ms) => {
    const me = addDays(addMonths(ms, 1), -1);
    return sql1(`with g as (select coalesce((select "GraceDays" from fin."SponsorSettings" where "SupplierId" = '${sponsor}'),
        (select "Value"::int from fin."Settings" where "Key" = 'Finance.SponsorshipGraceDays')) as grace),
      r as (select i.*, s."Status" as ss from fin."SponsorshipInstallments" i join fin."Sponsorships" s on s."Id" = i."SponsorshipId"
        where s."SponsorSupplierId" = '${sponsor}' and s."Model" = 1 and s."Status" in (2, 3, 5) and i."State" = 1)
      select coalesce(sum(case when "DueDate" between '${ms}' and '${me}' then "ExpectedAmount" else 0 end), 0) || ' ' ||
        coalesce(sum(case when "DueDate" between '${ms}' and '${me}' then "PaidAmount" else 0 end), 0) || ' ' ||
        coalesce(sum(case when "DueDate" < '${ms}' and "PeriodStart" <= '${today()}' and "DueDate" + (select grace from g) <= '${today()}'
          and "PaidAmount" < "ExpectedAmount" then "ExpectedAmount" - "PaidAmount" else 0 end), 0) || ' ' ||
        coalesce(sum(case when "PeriodStart" > '${today()}' and ss = 2 then "PaidAmount" else 0 end), 0) from r`).split(' ').map(Number);
  };

  await s.proof('A9.5', 'Dashboard (§2.2): defaults 1 Jan → today; lastMonth, currentMonth, lateEarlierMonths, the range totals each = SQL; a sponsor with 3 sponsorships = SQL; sorted by totalDue; names and phones present', async () => {
    const mk = async (amount) => {
      const ben = await beneficiary([spT]);
      const id = (await api('POST', '/api/finance/sponsorships', admin, {
        sponsorSupplierId: donor2, familyId: ben, fundId: null, categoryId: null, amount, preset: 'Monthly', intervalUnit: null, intervalCount: null,
        startDate: addMonths(today(), -2), endDate: addMonths(today(), 3), purpose: `KPROOF-BS ثلاثي ${f.tag}`, notes: null }, [201])).id;
      await api('POST', `/api/finance/sponsorships/${id}/activate`, admin, undefined, [204]);
      return id;
    };
    const [s1, s2] = [await mk(300), await mk(300), await mk(300)];
    await approve(admin, await spPay(s1, 300), [200]);
    await approve(admin, await spPay(s2, 1500), [200]);
    const dash = await api('GET', '/api/finance/sponsorships/dashboard', admin);
    eq(dash.range.from, `${today().slice(0, 4)}-01-01`, 'from = 1 January');
    eq(dash.range.to, today(), 'to = today');
    const [rc, rp] = sqlTotals(`and t."Date" between '${dash.range.from}' and '${dash.range.to}'`);
    const lm = dash.lastMonth;
    const [lc, lp] = sqlTotals(`and t."Date" between '${lm.monthStart}' and '${lm.monthEnd}'`);
    const me = addDays(addMonths(monthStart, 1), -1);
    const cm = sql1(`select coalesce(sum(i."ExpectedAmount"), 0) || ' ' || coalesce(sum(i."PaidAmount"), 0) || ' ' || count(distinct s."Id") || ' ' || count(distinct s."SponsorSupplierId")
      from fin."SponsorshipInstallments" i join fin."Sponsorships" s on s."Id" = i."SponsorshipId"
      where s."Model" = 1 and s."Status" in (2, 3, 5) and i."State" = 1 and i."DueDate" between '${monthStart}' and '${me}'`).split(' ').map(Number);
    const le = Number(sql1(`select coalesce(sum(i."ExpectedAmount" - i."PaidAmount"), 0) from fin."SponsorshipInstallments" i join fin."Sponsorships" s on s."Id" = i."SponsorshipId"
      left join fin."SponsorSettings" ss on ss."SupplierId" = s."SponsorSupplierId"
      where s."Model" = 1 and s."Status" in (2, 3, 5) and i."State" = 1 and i."DueDate" < '${monthStart}' and i."PeriodStart" <= '${today()}' and i."PaidAmount" < i."ExpectedAmount"
        and i."DueDate" + coalesce(ss."GraceDays", (select "Value"::int from fin."Settings" where "Key" = 'Finance.SponsorshipGraceDays')) <= '${today()}'`));
    log(`bs A9.5: range ${JSON.stringify(dash.range)} paidOut ${dash.paidOutInRange} (SQL ${rp}) collected ${dash.collectedInRange} (SQL ${rc})`);
    log(`bs A9.5: lastMonth ${JSON.stringify(lm)} SQL ${lc} / ${lp}; currentMonth ${JSON.stringify(dash.currentMonth)} SQL ${cm.join(' ')}; lateEarlier ${dash.lateEarlierMonths} SQL ${le}`);
    eq(dash.paidOutInRange, rp, 'paidOutInRange = SQL');
    eq(dash.collectedInRange, rc, 'collectedInRange = SQL');
    eq(lm.monthStart, addMonths(monthStart, -1), 'last month');
    eq(lm.paidOut, lp, 'lastMonth.paidOut = SQL');
    eq(lm.collected, lc, 'lastMonth.collected = SQL');
    eq(dash.currentMonth.required, cm[0], 'currentMonth.required = SQL');
    eq(dash.currentMonth.collected, cm[1], 'currentMonth.collected = SQL');
    eq(dash.currentMonth.remaining, cm[0] - cm[1], 'remaining');
    eq(dash.currentMonth.sponsorships, cm[2], 'sponsorships = SQL');
    eq(dash.currentMonth.sponsors, cm[3], 'sponsors = SQL');
    eq(dash.lateEarlierMonths, le, 'lateEarlierMonths = SQL');
    const due = await api('GET', `/api/finance/reports/sponsorships/sponsors-due`, admin);
    const mine = due.rows.find((x) => x.sponsorSupplierId === donor2);
    const [req, paid, lateE, adv] = sponsorDueSql(donor2, monthStart);
    log(`bs A9.5: sponsor ${JSON.stringify(mine)}; SQL required ${req} paid ${paid} late ${lateE} advance ${adv}`);
    eq(mine?.sponsorships, 3, '3 sponsorships');
    eq(mine?.requiredThisMonth, req, 'requiredThisMonth = SQL');
    eq(mine?.paidThisMonth, paid, 'paidThisMonth = SQL');
    eq(mine?.lateEarlierMonths, lateE, 'lateEarlierMonths = SQL');
    eq(mine?.advance, adv, 'advance = SQL');
    eq(mine?.totalDue, req - paid + lateE, 'totalDue');
    eq(mine?.phone, '01000000123', 'phone');
    eq(mine?.lastPaymentDate, today(), 'last payment');
    const totals = dash.sponsors.map((x) => x.totalDue);
    ok(totals.every((v, i) => i === 0 || totals[i - 1] >= v), 'sorted by totalDue');
    ok(dash.sponsors.length <= 20 && dash.sponsors.every((x) => x.sponsorNameAr), 'at most 20, every row named');
    eq(dash.sponsorsTotal, due.rows.length, 'sponsorsTotal = R-S2 default count');
    eq(JSON.stringify(dash.sponsors.map((x) => x.sponsorSupplierId)), JSON.stringify(due.rows.slice(0, 20).map((x) => x.sponsorSupplierId)), 'the dashboard 20 = R-S2 first 20');
    ctx.dash = dash;
  });

  await s.proof('A9.6', 'Reports R-S1..R-S4: R-S1 this month = currentMonth and its totals = the range totals; R-S2 total = Σ rows; R-S3 total = paidOutInRange = SQL; every CSV dd/MM/yyyy, no ISO; an out-of-scope fund 404; bad month / too-long range 400', async () => {
    const dash = ctx.dash;
    const monthly = await api('GET', '/api/finance/reports/sponsorships/monthly', admin);
    const cur = monthly.rows.find((x) => x.monthStart === monthStart);
    log(`bs A9.6: R-S1 ${monthly.rows.length} months; this month ${JSON.stringify(cur)}; total ${JSON.stringify(monthly.total)}; note «${monthly.note}»`);
    eq(cur.required, dash.currentMonth.required, 'R-S1 this month required = dashboard');
    eq(cur.collectedForMonth, dash.currentMonth.collected, 'R-S1 collectedForMonth = dashboard collected');
    eq(monthly.total.paidOut, dash.paidOutInRange, 'R-S1 paid out total = paidOutInRange');
    eq(monthly.total.cashReceived, dash.collectedInRange, 'R-S1 cash received total = collectedInRange');
    ok(monthly.note.length > 0, 'the P5 note');
    const due = await api('GET', '/api/finance/reports/sponsorships/sponsors-due', admin);
    eq(due.total.totalDue, due.rows.reduce((a, x) => a + x.totalDue, 0), 'R-S2 total = Σ rows');
    const paidOut = await api('GET', '/api/finance/reports/sponsorships/paid-out', admin);
    const [, rp] = sqlTotals(`and t."Date" between '${dash.range.from}' and '${dash.range.to}'`);
    log(`bs A9.6: R-S2 ${due.rows.length} rows, total due ${due.total.totalDue}; R-S3 ${paidOut.rows.length} rows, total ${paidOut.total} (SQL ${rp}); by month ${JSON.stringify(paidOut.byMonth)}`);
    eq(paidOut.total, rp, 'R-S3 total = SQL');
    eq(paidOut.total, dash.paidOutInRange, 'R-S3 total = paidOutInRange');
    eq(paidOut.byMonth.reduce((a, x) => a + x.amount, 0), paidOut.total, 'month subtotals add up');
    const aging = await api('GET', '/api/finance/reports/overdue-aging', admin);
    ok(aging.rows.every((x) => x.sponsorSupplierId && 'sponsorPhone' in x), 'R-S4 rows carry the sponsor id and phone');
    for (const path of ['/api/finance/reports/sponsorships/monthly', '/api/finance/reports/sponsorships/sponsors-due', '/api/finance/reports/sponsorships/paid-out', '/api/finance/reports/overdue-aging']) {
      const { status, text } = await csvOf(`${path}?format=csv`);
      log(`bs A9.6: ${path} CSV ${status}: «${text.split(/\r?\n/).slice(0, 2).join(' / ')}»`);
      eq(status, 200, `${path} CSV`);
      ok(!ISO.test(text), `${path}: no ISO date`);
      ok(DMY.test(text) || path.endsWith('overdue-aging'), `${path}: dd/MM/yyyy`);
      await expectError('GET', `${path}?fundId=01a14800-0000-7000-8000-0000000000fd`, admin, undefined, 404, 'Finance.FundNotFound');
    }
    await expectError('GET', '/api/finance/reports/sponsorships/sponsors-due?month=2026-13', admin, undefined, 400);
    await expectError('GET', `/api/finance/reports/sponsorships/sponsors-due?month=${addMonths(monthStart, 13).slice(0, 7)}`, admin, undefined, 400, 'Finance.ReportMonthOutOfRange');
    await api('GET', `/api/finance/reports/sponsorships/sponsors-due?month=${addMonths(monthStart, 12).slice(0, 7)}`, admin);
    await expectError('GET', `/api/finance/reports/sponsorships/monthly?from=2010-01-01&to=${today()}`, admin, undefined, 400, 'Finance.ReportRangeTooLong');
    await expectError('GET', `/api/finance/sponsorships/dashboard?from=2010-01-01&to=${today()}`, admin, undefined, 400, 'Finance.ReportRangeTooLong');
  });

  await s.proof('A9.7', 'D1a grace: the global default is 0 after the migration; the migration statement turns 7 into 0 and leaves a custom 5 alone (run on a temp copy)', async () => {
    const value = sql1(`select "Value" from fin."Settings" where "Key" = 'Finance.SponsorshipGraceDays'`);
    const migration = readFileSync(join(REPO, 'src/Modules/Finance/Finance.Infrastructure/Persistence/Migrations/20261017130929_BSA9SponsorGraceZero.cs'), 'utf8');
    const statement = migration.match(/"""(UPDATE fin\."Settings"[^]*?;)"""/)[1].replace('fin."Settings"', 'grace_copy');
    const run = (start) => sql(`create temp table grace_copy as select * from fin."Settings" where "Key" = 'Finance.SponsorshipGraceDays';
      update grace_copy set "Value" = '${start}'; ${statement} select "Value" from grace_copy;`).trim().split('\n').pop();
    const [from7, from5] = [run('7'), run('5')];
    log(`bs A9.7: global ${value}; migration statement on a copy: 7 → ${from7}, 5 → ${from5}`);
    eq(value, '0', 'global 0');
    eq(from7, '0', '7 becomes 0');
    eq(from5, '5', 'a custom value stays');
  });

  await s.proof('A9.8', 'Regression: a closed-ended sponsorship\'s schedule is built exactly as before (6 monthly rows to its end date, due = start); FIFO on it stays within the schedule', async () => {
    const end = addMonths(today(), 5);
    const id = await sponsorship({ amount: 300, end });
    const rows = sql(`select "SeqNo" || ':' || "PeriodStart" || '..' || "PeriodEnd" || ':' || "DueDate" from fin."SponsorshipInstallments" where "SponsorshipId" = '${id}' order by "SeqNo"`).split('\n');
    log(`bs A9.8: ${rows.join(' | ')}`);
    eq(rows.length, 6, '6 rows');
    ok(rows.every((r, k) => r.startsWith(`${k + 1}:${addMonths(today(), k)}..`) && r.endsWith(`:${addMonths(today(), k)}`)), 'starts and due dates monthly from today');
    ok(rows[5].includes(`..${end}:`), 'the last one ends on the end date');
    const p = await spPay(id, 2400);
    await approve(admin, p, [200]);
    log(`bs A9.8: paid ${paidList(id)}; allocated ${sql1(`select sum("Amount") from fin."SponsorshipAllocations" where "TransactionId" = '${p}' and not "IsReversed"`)}`);
    eq(paidList(id), '300.00,300.00,300.00,300.00,300.00,300.00', 'all six paid; the 600 rest stays income');
    consistent('A9.8');
  });

  // ---------------- A6 ----------------
  await s.proof('A6.1', 'R11: all 16 text/csv endpoints - no ISO yyyy-MM-dd anywhere in the body; the 15 with a date show dd/MM/yyyy (stamps dd/MM/yyyy HH:mm; the sponsorships CSV gained its dates in BS-A8/L6), the 1 without (extras) shows none; a JSON read keeps ISO', async () => {
    const from = addDays(today(), -30);
    const to = today();
    const order = sql1(`select "Id" from kit."ProductionOrders" where "Status" = 4 order by "CreatedAtUtc" desc limit 1`)
      || sql1(`select "Id" from kit."ProductionOrders" order by "CreatedAtUtc" desc limit 1`);
    const F = '/api/finance';
    const routes = [
      [`/api/kitchen/reports/production/${order}/csv?section=timeline`, true],
      ['/api/kitchen-reports/extras?format=csv', false],
      // RAP (2026-12): the asset register CSV left with fixed assets.
      [`${F}/entries?format=csv`, true],
      [`${F}/loans?format=csv`, true],
      [`${F}/reports/fund-statement?fundId=${GEN}&from=${from}&to=${to}&format=csv`, true],
      [`${F}/reports/account-statement?accountId=${cash}&from=${from}&to=${to}&format=csv`, true],
      [`${F}/reports/balances?format=csv`, true],
      [`${F}/reports/cash-movement?from=${from}&to=${to}&format=csv`, true],
      [`${F}/reports/bank-movement?from=${from}&to=${to}&format=csv`, true],
      [`${F}/reports/income-expense?from=${from}&to=${to}&format=csv`, true],
      [`${F}/reports/kitchen?from=${from}&to=${to}&format=csv`, true],
      [`${F}/reports/sponsorships?format=csv`, true], // BS-A8 (L6): grouped by sponsorship it now carries start/end dates
      [`${F}/reports/overdue-aging?format=csv`, true],
      [`${F}/reports/register?from=${from}&to=${to}&format=csv`, true],
      [`${F}/reports/position?format=csv`, true],
    ];
    const ISO = /\b\d{4}-\d{2}-\d{2}\b/g;
    const DMY = /\b\d{2}\/\d{2}\/\d{4}\b/g;
    for (const [path, hasDates] of routes) {
      const res = await fetch(`${API_URL}${path}`, { headers: { Authorization: `Bearer ${admin}` } });
      const text = (await res.text()).replace(/^﻿/, '');
      const iso = text.match(ISO) ?? [];
      const dmy = text.match(DMY) ?? [];
      const sample = dmy.slice(0, 2).join(' ');
      const stamp = (text.match(/\b\d{2}\/\d{2}\/\d{4} \d{2}:\d{2}\b/) ?? [''])[0];
      log(`bs A6.1: ${res.status} ${res.headers.get('content-type')} ${path.split('?')[0]} - ISO ${iso.length}, dd/MM/yyyy ${dmy.length} (${sample}${stamp ? `; stamp ${stamp}` : ''})`);
      eq(res.status, 200, `${path} 200`);
      ok((res.headers.get('content-type') ?? '').startsWith('text/csv'), `${path} text/csv`);
      eq(iso.length, 0, `${path}: no ISO date`);
      if (hasDates) ok(dmy.length > 0, `${path}: dd/MM/yyyy dates`);
      else eq(dmy.length, 0, `${path}: no date cell`);
    }
    for (const section of ['quantities', 'ingredients', 'cost', 'money', 'people', 'documents']) {
      const res = await fetch(`${API_URL}/api/kitchen/reports/production/${order}/csv?section=${section}`, { headers: { Authorization: `Bearer ${admin}` } });
      const iso = (await res.text()).match(ISO) ?? [];
      log(`bs A6.1: R1 section ${section} ${res.status} - ISO ${iso.length}`);
      eq(res.status, 200, `R1 ${section} 200`);
      eq(iso.length, 0, `R1 ${section}: no ISO date`);
    }
    const json = await sdetail(await sponsorship({ amount: 10 }));
    log(`bs A6.1: JSON sponsorship startDate ${json.startDate}, installments[0].dueDate ${json.installments[0].dueDate}`);
    ok(/^\d{4}-\d{2}-\d{2}$/.test(json.startDate), 'JSON stays ISO');
  });

  return s.results;
}
