// CSV-1 (BS-A6: dd/MM/yyyy dates): the CSV format (dd/MM/yyyy dates, local time stamps, Arabic enums and booleans, the formula guard unchanged) and the
// sponsorship list's totals over the whole filter.
//   (a) Finance: the register, the fund statement and the sponsorships report CSV - BOM, date cells ^\d{4}-\d{2}-\d{2},
//       no Latin enum / boolean word, the register's stamps in Cairo local time (psql), a text cell starting with = still
//       prefixed with '.
//   (b) Kitchen: every R1 section of a produced order still opens (200, BOM, parses) with no Latin enum name (N1: the
//       regex is built from every name KitchenCsvLabels covers, plus the Finance list); meals-by-sponsor has no server CSV -
//       the web builds it from the export read (`export=true`), which still answers.
//   (c) Totals: a fresh sponsor with 3 sponsorships, `size=1` -> one item, totalCount 3, and `totals` = psql over all 3.
// API-POLISH (R-1, R-2), more of (b):
//   6. the produced order of (b): the R1 JSON timeline / ingredient batches and the CSV timeline / documents / ingredients
//      carry no system literal (`created|materials in|migrated|(none)` and every other note the code writes) and no
//      Latin-only note; «أُنشئ» «أُطلق الأمر» «وصلت المواد» and «بدون دفعة» appear.
//   7. every note kind stored in kit."ProductionOrderStatusHistory" (psql), one order each, through the R1 JSON as admin;
//      an order whose only row is the SE-A2 `migrated` one reads «منقول من النظام السابق» and stays `timelineIncomplete`.
//   8. a missing meal batch: 404 `MealBatch.NotFound`, Arabic `detail` (no Accept-Language), English with `en`.
// Non-admin users: kproof.accountant, kproof.financemanager, kproof.kitchenmanager.
import { randomUUID } from 'node:crypto';
import { API_URL } from '../../lib/ams-client.mjs';
import { api, dayOffset, eq, log, ok, sql, sql1, suite, today } from './lib.mjs';
import { approve, assertConsistent, createAccount, expense, financeFixture, FUND, income, submit } from './finlib.mjs';

const FINANCE_WORDS = ['Income', 'Expense', 'Approved', 'Draft', 'True', 'False'];
/** (a) The prompt's regex. */
export const FINANCE_LATIN = new RegExp(`\\b(${FINANCE_WORDS.join('|')})\\b`);
/** N1: every enum name KitchenCsvLabels maps (statuses, estimate sources, timeline kinds, purposes, document kinds). */
const KITCHEN_WORDS = [
  'Draft', 'Confirmed', 'Cancelled', 'Dispatched', 'Received', 'Pending', 'Submitted', 'PartiallyIssued', 'Issued', 'Rejected', 'Closed',
  'Produced', 'Approved', 'Active', 'Paused', 'Completed', 'AwaitingMaterials', 'Ready', 'MaterialsRejected', 'AwaitingPurchase', 'Sent', 'InProgress',
  'PartiallyReceived', 'ClosedShort', 'Planned', 'PendingApproval', 'Catalogue', 'LastReceipt', 'None', 'Status', 'RequestSubmitted',
  'DeliveryIssued', 'DeliveryReceived', 'PurchaseSent', 'PurchaseReceived', 'Manual', 'Initial', 'TopUp', 'ReRequest', 'MaterialRequest',
  'KitchenDelivery', 'PurchaseOrder', 'StockReceipt', 'MealBatch', 'MealDistribution',
];
export const KITCHEN_LATIN = new RegExp(`\\b(${[...new Set([...KITCHEN_WORDS, ...FINANCE_WORDS])].join('|')})\\b`);
// BS-A6 (A8): CSV dates are dd/MM/yyyy and stamps dd/MM/yyyy HH:mm (were ISO under CSV-1).
const DATE = /^\d{2}\/\d{2}\/\d{4}$/;
const STAMP = /^\d{2}\/\d{2}\/\d{4} \d{2}:\d{2}$/;
/** ISO yyyy-MM-dd → dd/MM/yyyy (the CSV display form). */
export const dmy = (iso) => iso.split('-').reverse().join('/');
const R1_SECTIONS = ['quantities', 'ingredients', 'cost', 'money', 'timeline', 'people', 'documents'];
/** API-POLISH (R-1): the prompt's four literals, plus every other note the code writes into the order status history
 *  (ProductionOrder, PlanReleaseService, TopUpService, PurchaseOrderCancelledHandler). */
export const SYSTEM_LATIN = new RegExp([
  'created', 'materials in', 'migrated', '\\(none\\)', 'released', 'purchase requested', 'request rejected', 're-requested',
  'purchase order cancelled', 'nothing to request', 'top-up',
  // KX (X-D12): ProductionOrder.ReopenForExtra writes `extra KXR_…`.
  'extra KXR_',
].join('|'));
/** The web's `arabicNote` test: a note with no Arabic letter is hidden there - here it is a missed literal. */
const ARABIC = /[؀-ۿ]/;

/** A note / batch value: null, or Arabic with no system literal. */
function arabicOrNull(value, what) {
  if (value == null || value === '') return;
  ok(!SYSTEM_LATIN.test(value), `${what} «${value}»: no system literal`);
  ok(ARABIC.test(value), `${what} «${value}»: has Arabic text`);
}

/** R1 JSON of an order: every timeline note and every consumed batch number checked; returns the notes. */
function checkR1Json(report, what) {
  const notes = report.time.events.map((e) => e.note).filter((n) => n != null);
  for (const n of notes) arabicOrNull(n, `${what} timeline note`);
  const m = JSON.stringify(report.time.events).match(SYSTEM_LATIN);
  ok(!m, `${what} JSON timeline: no system literal${m ? ` (found «${m[0]}»)` : ''}`);
  const batches = report.ingredients.flatMap((i) => i.batches.map((b) => b.batchNumber));
  for (const b of batches) ok(b !== '(none)', `${what} ingredient batch is not «(none)»`);
  return { notes, batches };
}

/** RFC 4180 rows (quoted cells, doubled quotes, CRLF or LF). */
export function parseCsv(text) {
  const rows = [];
  let row = [];
  let cell = '';
  let quoted = false;
  for (let i = 0; i < text.length; i += 1) {
    const c = text[i];
    if (quoted) {
      if (c === '"' && text[i + 1] === '"') { cell += '"'; i += 1; } else if (c === '"') quoted = false; else cell += c;
    } else if (c === '"') quoted = true;
    else if (c === ',') { row.push(cell); cell = ''; } else if (c === '\n') { row.push(cell.replace(/\r$/, '')); rows.push(row); row = []; cell = ''; } else cell += c;
  }
  if (cell || row.length) { row.push(cell); rows.push(row); }
  return rows;
}

/** GET a CSV; 200, UTF-8 BOM; returns { text, rows }. */
async function csv(path, token) {
  const res = await fetch(`${API_URL}${path}`, { headers: { Authorization: `Bearer ${token}` } });
  const bytes = Buffer.from(await res.arrayBuffer());
  eq(res.status, 200, `${path} status`);
  ok(bytes[0] === 0xef && bytes[1] === 0xbb && bytes[2] === 0xbf, `${path}: starts with the UTF-8 BOM`);
  const text = bytes.subarray(3).toString('utf8');
  return { text, rows: parseCsv(text) };
}

function noLatin(text, regex, what) {
  const m = text.match(regex);
  ok(!m, `${what}: no Latin enum / boolean word${m ? ` (found «${m[0]}»)` : ''}`);
}

export default async function csv1(f) {
  const s = suite('csv1');
  const { admin, km } = f.tokens;
  const fin = await financeFixture(f, { scoped: true });
  const acc = fin.tokens.accountant;
  const fm = fin.tokens.financemanager;
  const Rp = '/api/finance/reports';
  const num = (x) => Number(x);

  // ---- (a) data: a fresh fund, a cash box whose name looks like a formula, an approved income and a Draft expense ----
  const fund = (await api('POST', '/api/finance/funds', fm, { code: `CSV1${f.tag}`.slice(0, 20), nameAr: `KPROOF-صندوق CSV1 ${f.tag}`, notes: null }, [201])).id;
  const formulaName = `=KPROOF-CSV1 خزينة ${f.tag}`;
  const cash = await createAccount(fm, { nameAr: formulaName, fundId: fund, opening: 500, date: dayOffset(-5) });
  const inc = await income(acc, { accountId: cash, amount: 120, date: dayOffset(-2) });
  await submit(acc, inc);
  await approve(fm, inc);
  const exp = await expense(acc, { accountId: cash, amount: 30, date: dayOffset(-1) });
  const numberOf = (id) => sql1(`select "Number" from fin."FinancialTransactions" where "Id" = '${id}'`);
  log(`  fund ${fund}: cash «${formulaName}» opening 500, income ${numberOf(inc)} Approved, expense ${numberOf(exp)} Draft`);

  await s.proof(1, '(a) Register CSV: BOM, dd/MM/yyyy dates, Cairo-local dd/MM/yyyy HH:mm stamps (psql), Arabic type/status/booleans, no Latin word, the = cell prefixed', async () => {
    const { text, rows } = await csv(`${Rp}/register?fundId=${fund}&format=csv`, acc);
    log(`  register: ${rows.length - 1} rows; header ${rows[0].join(' | ')}`);
    noLatin(text, FINANCE_LATIN, 'register');
    const body = rows.slice(1).filter((r) => r.length > 1);
    eq(body.length, 2, 'two documents in the fresh fund');
    const stampCols = rows[0].map((h, i) => (h === 'في' ? i : -1)).filter((i) => i >= 0);
    eq(stampCols.length, 5, 'five «في» stamp columns');
    for (const r of body) {
      ok(DATE.test(r[3]), `date cell «${r[3]}» is dd/MM/yyyy`);
      for (const i of stampCols) if (r[i]) ok(STAMP.test(r[i]), `stamp cell «${r[i]}» is dd/MM/yyyy HH:mm`);
      ok(['نعم', 'لا'].includes(r[8]) && ['نعم', 'لا'].includes(r[9]), `booleans «${r[8]}» «${r[9]}»`);
      ok(r[6].startsWith(`'=KPROOF-CSV1`), `the account cell «${r[6]}» starts with an apostrophe`);
    }
    const incRow = body.find((r) => r[0] === numberOf(inc));
    const expRow = body.find((r) => r[0] === numberOf(exp));
    log(`  income row: ${incRow.join(' | ')}`);
    log(`  expense row: ${expRow.join(' | ')}`);
    eq(`${incRow[1]} ${incRow[2]}`, 'إيراد معتمد', 'income type and status in Arabic');
    eq(`${expRow[1]} ${expRow[2]}`, 'مصروف مسودة', 'expense type and status in Arabic');
    eq(incRow[3], dmy(dayOffset(-2)), 'income date');
    const local = sql1(`select to_char("CreatedAtUtc" at time zone 'Africa/Cairo', 'DD/MM/YYYY HH24:MI') || '|' ||
      to_char("ApprovedAtUtc" at time zone 'Africa/Cairo', 'DD/MM/YYYY HH24:MI') from fin."FinancialTransactions" where "Id" = '${inc}'`);
    eq(`${incRow[stampCols[0]]}|${incRow[stampCols[2]]}`, local, 'created / approved stamps = psql Cairo local time');
  });

  await s.proof(2, '(a) Fund statement CSV: BOM, dd/MM/yyyy from/to, the = account name prefixed, the account type in Arabic, no Latin word', async () => {
    const from = dayOffset(-7);
    const { text, rows } = await csv(`${Rp}/fund-statement?fundId=${fund}&from=${from}&to=${today()}&format=csv`, acc);
    log(`  first row: ${rows[0].join(' | ')}`);
    noLatin(text, FINANCE_LATIN, 'fund statement');
    ok(DATE.test(rows[0][3]) && DATE.test(rows[0][5]), `from/to cells «${rows[0][3]}» «${rows[0][5]}» are dd/MM/yyyy`);
    eq(`${rows[0][3]}..${rows[0][5]}`, `${dmy(from)}..${dmy(today())}`, 'the period');
    const account = rows.find((r) => r[1]?.includes('KPROOF-CSV1'));
    log(`  account row: ${account?.join(' | ')}`);
    ok(account && account[1].startsWith(`'=KPROOF-CSV1`), 'the formula-looking account name starts with an apostrophe');
    eq(account[2], 'خزينة نقدية', 'account type in Arabic');
  });

  await s.proof(3, '(a) Sponsorships report CSV: BOM, parses, no Latin word (it has no date cells)', async () => {
    const { text, rows } = await csv(`${Rp}/sponsorships?groupBy=sponsor&format=csv`, acc);
    log(`  ${rows.length} rows; header ${rows[0].join(' | ')}`);
    noLatin(text, FINANCE_LATIN, 'sponsorships report');
    eq(rows[0][0], 'الاسم', 'header');
    ok(rows.some((r) => r[0] === 'الإجمالي'), 'the total row');
  });

  let producedOrder = null; // (b)'s order, re-read by proof 6
  await s.proof(4, '(b) Kitchen: every R1 section of a produced order opens (200, BOM) with no Latin enum name; local timeline stamps; meals-by-sponsor export read', async () => {
    const V = await f.product('CSV1');
    await f.storeReceipt([[V, 20, 5]]);
    const M = await f.meal('CSV1', [[V, 1]], { sponsor: f.ids.donor });
    const rel = await f.release(await f.plan([[M, 10]]));
    await f.issueAndReceive(rel.materialRequestId);
    const o = rel.orderIds[0];
    producedOrder = o;
    await f.waitStatus(o, 5);
    await f.produce(o);
    const texts = {};
    for (const section of R1_SECTIONS) {
      const { text, rows } = await csv(`/api/kitchen/reports/production/${o}/csv?section=${section}`, km);
      texts[section] = rows;
      log(`  ${section}: ${rows.length} rows; ${rows.slice(0, 3).map((r) => r.join(' | ')).join(' // ')}`);
      noLatin(text, KITCHEN_LATIN, `R1 ${section}`);
    }
    const timeline = texts.timeline;
    eq(timeline[0][0], 'الوقت', 'timeline time header (local, no «(UTC)»)');
    const events = timeline.slice(1).filter((r) => r.length > 1);
    ok(events.length >= 4 && events.every((r) => STAMP.test(r[0])), `${events.length} events, every time dd/MM/yyyy HH:mm`);
    ok(events.some((r) => r[1] === 'تغيير الحالة') && events.some((r) => r[1] === 'طلب مواد' && r[4] === 'أولي'), 'timeline kinds and the request purpose in Arabic');
    ok(events.some((r) => r[1] === 'تغيير الحالة' && r[4] === 'تم الإنتاج'), 'a status change to «تم الإنتاج»');
    const first = sql1(`select to_char("AtUtc" at time zone 'Africa/Cairo', 'DD/MM/YYYY HH24:MI') from kit."ProductionOrderStatusHistory" where "OrderId" = '${o}' order by "AtUtc", "Id" limit 1`);
    ok(events.some((r) => r[1] === 'تغيير الحالة' && r[0] === first), `the order's first status event at ${first} (psql, Cairo local time)`);
    const docs = texts.documents.slice(1).filter((r) => r.length > 1);
    ok(docs.some((r) => r[0] === 'طلب مواد (أولي)') && docs.some((r) => r[0] === 'استلام من المخزن' && r[2] === 'مستلم'), `documents in Arabic: ${docs.map((r) => `${r[0]}/${r[2]}`).join(', ')}`);
    ok(docs.some((r) => r[0] === 'وجبات جاهزة'), 'the meal batch row');
    const mbs = await api('GET', `/api/kitchen/reports/meals-by-sponsor?kitchenId=${f.ids.kitchen}&page=0&pageSize=500&export=true`, km);
    log(`  meals-by-sponsor (export read): ${mbs.items.length} rows, total ${mbs.totalCount}`);
    ok(mbs.items.some((r) => r.sponsorSupplierId === f.ids.donor && r.ordersProduced >= 1), 'meals-by-sponsor export read answers with the donor row');
  });

  await s.proof(5, '(c) Sponsorship list totals: 3 sponsorships, size=1 -> 1 item, totalCount 3; totals = psql over all 3 (received, count, active, remaining, overdue)', async () => {
    const sponsor = (await api('POST', '/api/suppliers', admin, {
      nameAr: `KPROOF-كافل CSV1 ${f.tag}`, supplierType: 'DonorIndividual', phone: null, email: null, address: null,
      contactPerson: null, taxNumber: null, notes: 'KPROOF CSV-1' })).id;
    const box = await createAccount(fm, { nameAr: `KPROOF-CSV1 خزينة الكفالات ${f.tag}`, fundId: FUND.general(), opening: 0 });
    let n = 0;
    const create = async (amount, start, end) => (await api('POST', '/api/finance/sponsorships', acc, {
      sponsorSupplierId: sponsor, familyId: f.ids.beneficiary, fundId: null, categoryId: null, amount, preset: 'Monthly', intervalUnit: null,
      intervalCount: null, startDate: start, endDate: end, purpose: `KPROOF CSV1 ${f.tag}-${++n}`, notes: null }, [201])).id;
    const activate = (id) => api('POST', `/api/finance/sponsorships/${id}/activate`, acc, undefined, [204]);
    const s1 = await create(100, dayOffset(-70), dayOffset(60));
    await activate(s1);
    const pay = (await api('POST', `/api/finance/sponsorships/${s1}/payments`, acc, { amount: 150, date: today(), accountId: box, paymentMethod: null, reference: null, notes: null }, [201])).id;
    await approve(fm, pay);
    const s2 = await create(50, dayOffset(-40), dayOffset(30));
    await activate(s2);
    await create(80, today(), dayOffset(30)); // stays a Draft
    const page1 = await api('GET', `/api/finance/sponsorships?sponsorId=${sponsor}&size=1`, acc);
    const page2 = await api('GET', `/api/finance/sponsorships?sponsorId=${sponsor}&size=1&page=2`, acc);
    log(`  page 1: ${page1.items.length} item, totalCount ${page1.totalCount}, totals ${JSON.stringify(page1.totals)}`);
    eq(page1.items.length, 1, 'one item on the page');
    eq(page1.totalCount, 3, 'totalCount');
    eq(JSON.stringify(page2.totals), JSON.stringify(page1.totals), 'page 2 carries the same totals');
    const of = `from fin."SponsorshipInstallments" i join fin."Sponsorships" s on s."Id" = i."SponsorshipId" where s."SponsorSupplierId" = '${sponsor}'`;
    const received = num(sql1(`select coalesce(sum(i."PaidAmount"), 0) ${of}`));
    const remaining = num(sql1(`select coalesce(sum(case when i."State" = 1 then i."ExpectedAmount" else i."PaidAmount" end - i."PaidAmount"), 0) ${of}`));
    const grace = num(sql1(`select coalesce((select "GraceDays" from fin."SponsorSettings" where "SupplierId" = '${sponsor}'), (select "Value"::int from fin."Settings" where "Key" = 'Finance.SponsorshipGraceDays'))`));
    const overdueWhere = `and i."State" = 1 and i."PaidAmount" < i."ExpectedAmount" and i."DueDate" + ${grace} < '${today()}'::date`;
    const overdue = num(sql1(`select coalesce(sum(i."ExpectedAmount" - i."PaidAmount"), 0) ${of} ${overdueWhere}`));
    const overdueCount = num(sql1(`select count(distinct i."SponsorshipId") ${of} ${overdueWhere}`));
    const count = num(sql1(`select count(*) from fin."Sponsorships" where "SponsorSupplierId" = '${sponsor}'`));
    const active = num(sql1(`select count(*) from fin."Sponsorships" where "SponsorSupplierId" = '${sponsor}' and "Status" = 2`));
    log(`  psql: received ${received}, count ${count}, active ${active}, remaining ${remaining}, overdue ${overdue} over ${overdueCount} sponsorships (grace ${grace})`);
    ok(received > 0, 'something was received');
    eq(page1.totals.received, received, 'totals.received = psql Σ PaidAmount over all 3');
    eq(page1.totals.count, count, 'totals.count = psql');
    eq(page1.totals.active, active, 'totals.active = psql');
    eq(page1.totals.remaining, remaining, 'totals.remaining = psql');
    eq(page1.totals.overdue, overdue, 'totals.overdue = psql');
    eq(page1.totals.overdueCount, overdueCount, 'totals.overdueCount = psql (sponsorships with an overdue installment)');
    assertConsistent('csv1 (c)');
  });

  await s.proof(6, '(b) R-1: the produced order - R1 JSON timeline / batches and CSV timeline / documents / ingredients carry no system literal; Arabic notes and «بدون دفعة»; stored rows unchanged', async () => {
    ok(producedOrder, "proof 4's produced order exists");
    const o = producedOrder;
    const report = await api('GET', `/api/kitchen/reports/production/${o}`, km);
    const { notes, batches } = checkR1Json(report, 'R1');
    log(`  JSON timeline notes: ${notes.join(' / ')}; ingredient batches: ${batches.join(' / ')}`);
    for (const w of ['أُنشئ', 'أُطلق الأمر', 'وصلت المواد']) ok(notes.includes(w), `JSON timeline note «${w}»`);
    ok(batches.includes('بدون دفعة'), 'the untracked batch reads «بدون دفعة» in the JSON');
    const stored = sql(`select coalesce("Note", '') from kit."ProductionOrderStatusHistory" where "OrderId" = '${o}' order by "AtUtc", "Id"`).split('\n');
    log(`  stored notes (psql, never updated): ${stored.join(' / ')}`);
    ok(stored.includes('created') && stored.includes('materials in'), 'the stored rows keep their literals (BR-007: mapped on read only)');

    const sections = {};
    for (const section of ['timeline', 'documents', 'ingredients']) {
      const { text, rows } = await csv(`/api/kitchen/reports/production/${o}/csv?section=${section}`, km);
      const m = text.match(SYSTEM_LATIN);
      ok(!m, `R1 CSV ${section}: no system literal${m ? ` (found «${m[0]}»)` : ''}`);
      sections[section] = rows.slice(1).filter((r) => r.length > 1);
    }
    const csvNotes = sections.timeline.map((r) => r[6]).filter((n) => n);
    for (const n of csvNotes) arabicOrNull(n, 'CSV timeline note');
    log(`  CSV timeline notes: ${csvNotes.join(' / ')}`);
    for (const w of ['أُنشئ', 'أُطلق الأمر', 'وصلت المواد']) ok(csvNotes.includes(w), `CSV timeline note «${w}»`);
    const batchCells = sections.ingredients.map((r) => r[7]);
    log(`  CSV ingredient batches: ${batchCells.join(' // ')}`);
    ok(batchCells.some((c) => c.includes('بدون دفعة')), 'the untracked batch reads «بدون دفعة» in the CSV');
  });

  await s.proof(7, '(b) R-1: every stored note kind (psql), one order each, through the R1 JSON (admin); a lone SE-A2 `migrated` row reads «منقول من النظام السابق» and stays timelineIncomplete', async () => {
    const kinds = sql(`select k, (array_agg("OrderId"::text order by "AtUtc" desc))[1] from (
        select case when "Note" like 'top-up %' then 'top-up …' when "Note" like 'extra %' then 'extra …' else "Note" end k, "OrderId", "AtUtc"
        from kit."ProductionOrderStatusHistory" where "Note" is not null) x group by k order by k`)
      .split('\n').filter(Boolean).map((l) => l.split(' | '));
    log(`  ${kinds.length} stored note kinds: ${kinds.map(([k]) => k).join(', ')}`);
    ok(kinds.length >= 3, 'at least the created / released / materials-in kinds are stored');
    for (const [kind, order] of kinds) {
      const report = await api('GET', `/api/kitchen/reports/production/${order}`, admin);
      const { notes } = checkR1Json(report, `order ${order} (${kind})`);
      log(`  ${kind} -> order ${order}: ${notes.join(' / ')}`);
    }
    const lone = sql1(`select "OrderId" from kit."ProductionOrderStatusHistory" group by "OrderId"
      having count(*) = 1 and bool_and("FromStatus" is null and "Note" = 'migrated') limit 1`);
    if (!lone) {
      log('  no order whose only history row is the SE-A2 `migrated` one on this database - mapping checked above only');
      return;
    }
    const report = await api('GET', `/api/kitchen/reports/production/${lone}`, admin);
    const notes = report.time.events.map((e) => e.note).filter((n) => n != null);
    log(`  lone migrated order ${lone}: notes ${notes.join(' / ')}, timelineIncomplete ${report.time.timelineIncomplete}`);
    eq(notes.join('|'), 'منقول من النظام السابق', 'the migrated note in Arabic');
    eq(report.time.timelineIncomplete, true, 'timelineIncomplete (the raw `migrated` comparison still holds)');
  });

  await s.proof(8, 'R-2: a missing meal batch -> 404 MealBatch.NotFound, Arabic detail (no Accept-Language), English with Accept-Language: en', async () => {
    const id = randomUUID();
    const p = await api('GET', `/api/meal-batches/${id}`, km, undefined, [404]);
    log(`  default: ${p.title} «${p.detail}»`);
    eq(p.title, 'MealBatch.NotFound', 'title (the code)');
    eq(p.detail, 'لم يتم العثور على دفعة الوجبات.', 'Arabic detail');
    const res = await fetch(`${API_URL}/api/meal-batches/${id}`, { headers: { Authorization: `Bearer ${km}`, Accept: 'application/json', 'Accept-Language': 'en' } });
    const e = await res.json();
    log(`  en: ${res.status} ${e.title} «${e.detail}»`);
    eq(res.status, 404, 'en status');
    eq(e.detail, 'Meal batch was not found.', 'English detail');
  });

  return s.results;
}
