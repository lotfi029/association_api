// RVF (the Beneficiaries / Sponsorships / Inventory review fixes): one proof per fixed finding. Each makes its own KPROOF
// data through the API (fresh fund, sponsors, households already in the database) and checks the API against psql.
// Run it once against the unfixed API first - every proof must fail there.
//
//  P1 sponsorships
//   1.1  H1: a sponsor with ONE monthly sponsorship lists 1 sponsorship and its own amount (never twice)
//   1.2  H2: reversing a payment that «خصم من الرصيد» used cancels that credit (note «أُلغي بعكس الدفعة …»); the balance
//        never goes below zero; the preview names the credit first
//   1.3  H3: two concurrent «خصم من الرصيد» spending the whole balance - exactly one wins, no 40P01
//   1.4  H4: an Open unpaid installment left on a monthly row is never late or owed (aging, dues, sponsor list)
//   1.5  a sponsor with an open sponsorship can't become a Vendor (409 Supplier.HasSponsorships)
//   1.6  arrears: unpaid earlier months carry forward (month row, dashboard, sponsors list)
//   1.7  ending a sponsorship cancels the credit of a month it no longer needs; its money is back in the balance
//   1.8  a last month outside 2000-2100 is a 400, never a 500
//  P2 beneficiaries
//   2.1  H5: a need line a sponsorship points at can't be deleted (409 NeedLine.Linked naming the SPN_)
//   2.2  gap: it can't be closed while that sponsorship runs (409 NeedLine.HasLiveUsage)
//   2.3  H6: /lendings/need-links hides a medical line from a reader without Members.Health
//   2.4  gap: a Waiting line that becomes «مكفول» takes back the family waiting mark it set
//   2.5  a need document note over 300 is a 400; an unparsable date is a 400
//   2.6  a family edit and a need-line add at the same time: both succeed, no 40P01
//   2.7  a merge moves the source family's own open need into the target
//  P3 inventory movements
//   3.1  a family issue dated a month ago never takes a batch expired as of today (FEFO as of today)
//   3.2  no stock moves into an inactive warehouse (409 Warehouse.Inactive)
//   3.3  a party the purpose does not use is refused (400 StockEntry.PartyNotAllowed)
//   3.4  the person who entered a count's quantities can't submit it over the threshold, the creator neither
//   3.5  an unlinked family return is capped by what the family was issued (409 StockEntry.ExceedsIssuedQuantity)
//   3.6  a transfer into a kitchen store carries the store's season
//  P4 inventory master data, lending, purchase orders
//   4.1  a purchase order into an inactive warehouse is refused (409 Warehouse.Inactive)
//   4.2  a warehouse with stock can't be deactivated (409 Warehouse.HasOpenItems)
//   4.3  a contribution kind rename is saved; the last routing kind can't be switched off
//   4.4  a keeper must be an existing, active employee
//   4.5  a new item can't go into an inactive category
//   4.6  an item with stock in a kitchen store can't become lendable (409 Product.LendableKitchenStoreStock)
//   4.7  an unknown warehouse kind is a 400
import { api, eq, fail, familyHead, log, ok, request, sql1, suite, userToken } from './lib.mjs';
import { createAccount, expectError, apiLogCount } from './finlib.mjs';

const pad = (n) => String(n).padStart(2, '0');
const monthOf = (d) => `${d.slice(0, 7)}-01`;
function addMonths(m, k) { const [y, mo] = m.split('-').map(Number); const t = new Date(Date.UTC(y, mo - 1 + k, 1)); return `${t.getUTCFullYear()}-${pad(t.getUTCMonth() + 1)}-01`; }
const num = (v) => Number(v ?? 0);

/** The sponsor's balance across every fund (counted payments − counted credits), the SQL twin of OrgWideBalanceAsync. */
function sqlOrgBalance(sponsor) {
  const counted = `t."Status" = 3 and not exists (select 1 from fin."FinancialTransactions" r where r."ReversesTransactionId" = t."Id" and r."Status" = 3)`;
  const pay = num(sql1(`select coalesce(sum(t."Amount"), 0) from fin."FinancialTransactions" t where t."IsSponsorPayment" and t."Type" = 1 and t."SourceSupplierId" = '${sponsor}' and ${counted}`));
  const cr = num(sql1(`select coalesce(sum(k."Amount"), 0) from fin."SponsorMonthCredits" k left join fin."FinancialTransactions" t on t."Id" = k."TransactionId"
    where not k."IsCancelled" and k."SupplierId" = '${sponsor}' and (k."Source" <> 1 or (${counted}))`));
  return pay - cr;
}

export default async function rvf(f) {
  const s = suite('rvf');
  const admin = f.tokens.admin;
  const tag = `RVF${Date.now().toString(36).toUpperCase()}`;
  const today = sql1(`select (now() at time zone 'Africa/Cairo')::date`);
  const cur = monthOf(today);
  const next = addMonths(cur, 1);

  // ── P1 sponsorships ─────────────────────────────────────────────────────────────────────────────────────────────────
  const fundId = (await api('POST', '/api/finance/funds', admin, { code: `RV${Date.now().toString(36).slice(-6).toUpperCase()}`, nameAr: `KPROOF-صندوق ${tag}`, notes: 'KPROOF rvf' }, [201])).id;
  const account = await createAccount(admin, { nameAr: `KPROOF-خزينة ${tag}`, fundId, date: `${cur.slice(0, 8)}01` });
  const sponsor = async (label) => (await api('POST', '/api/suppliers', admin, {
    nameAr: `KPROOF-كافل ${label} ${tag}`, supplierType: 'DonorIndividual', phone: '01000000' + String(Math.floor(Math.random() * 900) + 100),
    email: null, address: null, contactPerson: null, taxNumber: null, notes: 'KPROOF rvf' }, [201])).id;
  const families = sql1(`select string_agg("Id"::text, ',') from (select "Id" from ben."Families" where "Status" = 1 and "MergedIntoId" is null order by "CreatedAtUtc" desc limit 6) x`).split(',');
  if (families.length < 3) fail('need three active households');
  const sponsorship = async (sup, family, amount, extra = {}) => (await api('POST', '/api/finance/sponsorships', admin, {
    model: 2, sponsorSupplierId: sup, familyId: family, beneficiaryId: null, fundId, categoryId: null, monthlyAmount: amount,
    startMonth: cur, endMonth: null, needLineId: null, markNeedSponsored: false, notes: 'KPROOF rvf', ...extra }, [201]));
  const pay = async (sup, amount, month, monthAmount) => (await api('POST', `/api/finance/sponsors/${sup}/payments`, admin, {
    amount, date: today, accountId: account, paymentMethod: 'Cash', reference: null, notes: 'KPROOF rvf', month, monthAmount }, [201]));
  const approve = async (tx) => { const d = await api('GET', `/api/finance/transactions/${tx}`, admin); if (d?.status === 'Draft') await api('POST', `/api/finance/transactions/${tx}/submit`, admin, undefined, [204]); };
  const row = async (sup, q = '') => (await api('GET', `/api/finance/sponsors/${sup}/month${q}`, admin)).sponsor;
  const listRow = async (sup) => (await api('GET', `/api/finance/sponsors?search=${encodeURIComponent(tag)}`, admin)).find((r) => r.id === sup);

  await s.proof('1.1', 'H1: one monthly sponsorship lists once in /api/finance/sponsors', async () => {
    const A = await sponsor('H1');
    await sponsorship(A, families[0], 1200);
    const r = await listRow(A);
    ok(r, 'the sponsor is in the list');
    eq(r.activeSponsorships, 1, 'active sponsorships'); eq(num(r.monthlyCommitment), 1200, 'monthly commitment'); eq(num(r.requiredThisMonth), 1200, 'required this month');
    log(`  sponsors list: ${r.activeSponsorships} sponsorship, commitment ${r.monthlyCommitment}, required ${r.requiredThisMonth}`);
  });

  await s.proof('1.2', 'H2: reversing a payment «خصم من الرصيد» used cancels the credit; the balance stays ≥ 0', async () => {
    const B = await sponsor('H2');
    await sponsorship(B, families[1], 1000);
    const p = await pay(B, 1000, null, 0);
    await approve(p.transactionId);
    const { id: creditId } = await api('POST', `/api/finance/sponsors/${B}/apply-balance`, admin, { month: next, amount: 1000, fundId }, [201]);
    eq(num((await row(B, `?month=${next}`)).paid), 1000, 'next month paid from the balance');
    const impact = await api('GET', `/api/finance/transactions/${p.transactionId}/sponsor-reversal-impact`, admin);
    ok(impact.isSponsorPayment, 'preview: a sponsor payment');
    eq(impact.creditsToCancel.map((c) => c.creditId).join(), creditId, 'preview names the credit');
    const rev = await api('POST', `/api/finance/transactions/${p.transactionId}/reverse`, admin, { reason: 'KPROOF rvf reverse' }, [200, 201]);
    const revId = rev.id ?? rev;
    await approve(revId);
    const credit = sql1(`select "IsCancelled"::text || '|' || coalesce("CancelReason", '') from fin."SponsorMonthCredits" where "Id" = '${creditId}'`);
    const revNumber = sql1(`select "Number" from fin."FinancialTransactions" where "Id" = '${revId}'`);
    eq(credit, `true|أُلغي بعكس الدفعة ${revNumber}`, 'the credit is cancelled with the note');
    eq(sqlOrgBalance(B), 0, 'org-wide balance 0, never negative');
    eq(num((await row(B, `?month=${next}`)).paid), 0, 'next month is unpaid again');
  });

  await s.proof('1.3', 'H3: two concurrent «خصم من الرصيد» of the whole balance - exactly one wins, no 40P01', async () => {
    const C = await sponsor('H3');
    await sponsorship(C, families[2], 800);
    const p = await pay(C, 800, null, 0);
    await approve(p.transactionId);
    const deadlocksBefore = process.env.AMS_API_LOG ? apiLogCount('40P01') : 0;
    const body = { month: next, amount: 800, fundId };
    const both = await Promise.all([1, 2].map(() => request('POST', `/api/finance/sponsors/${C}/apply-balance`, { token: admin, body })));
    const codes = both.map((r) => r.status).sort();
    eq(codes.join(','), '201,400', `statuses ${codes}`);
    eq(both.find((r) => r.status === 400).data.title, 'Sponsorship.AmountExceedsBalance', 'the loser is refused on the balance');
    eq(sqlOrgBalance(C), 0, 'balance exactly 0');
    if (process.env.AMS_API_LOG) eq(apiLogCount('40P01') - deadlocksBefore, 0, 'no 40P01 in the API log');
  });

  await s.proof('1.4', 'H4: an Open unpaid installment on a monthly row is never late or owed', async () => {
    const D = await sponsor('H4');
    const sp = await sponsorship(D, families[0], 500);
    const past = addMonths(cur, -2);
    // a converted row's leftover: an Open unpaid installment due two months ago (KPROOF data, kept - BR-007)
    sql1(`insert into fin."SponsorshipInstallments" ("Id","SponsorshipId","SeqNo","PeriodStart","PeriodEnd","DueDate","ExpectedAmount","PaidAmount","State","IsActive","CreatedAtUtc")
      values (gen_random_uuid(), '${sp.id}', 1, '${past}', '${past}'::date + interval '1 month' - interval '1 day', '${past}', 500, 0, 1, true, now()) returning 1`);
    const aging = await api('GET', `/api/finance/reports/overdue-aging?sponsorId=${D}`, admin);
    const agingRows = Array.isArray(aging) ? aging : (aging.rows ?? aging.items ?? []);
    eq(agingRows.length, 0, 'overdue-aging lists nothing for the sponsor');
    const dues = await api('GET', `/api/finance/sponsors/${D}/dues`, admin);
    eq(dues.items.length, 0, 'no legacy dues');
    const r = await listRow(D);
    eq(num(r.lateEarlierMonths), 0, 'the old installment adds nothing to the earlier months');
    eq(num(r.totalDue), 500, 'total due = this month only');
    eq(num(r.activeSponsorships), 1, 'one sponsorship');
  });

  await s.proof('1.5', 'a sponsor with an open sponsorship can\'t become a Vendor', async () => {
    const E = await sponsor('VENDOR');
    const sp = await sponsorship(E, families[1], 300);
    const body = { nameAr: `KPROOF-كافل VENDOR ${tag}`, supplierType: 'Vendor', phone: null, email: null, address: null, contactPerson: null, taxNumber: null, notes: 'KPROOF rvf' };
    await expectError('PUT', `/api/suppliers/${E}`, admin, body, 409, 'Supplier.HasSponsorships');
    const r = await request('PUT', `/api/suppliers/${E}`, { token: admin, body });
    ok(r.data.detail.includes(sp.number), `the message names ${sp.number}: «${r.data.detail}»`);
  });

  await s.proof('1.6', 'arrears: unpaid earlier months carry forward', async () => {
    const G = await sponsor('ARREARS');
    await sponsorship(G, families[2], 400, { startMonth: addMonths(cur, -2) });
    const m = await row(G, `?month=${cur}`);
    eq(num(m.arrears), 800, 'month row: two unpaid earlier months');
    const r = await listRow(G);
    eq(num(r.lateEarlierMonths), 800, 'sponsors list: earlier months');
    eq(num(r.totalDue), 1200, 'sponsors list: total due = this month + arrears');
    ok(r.isLate, 'late');
    const dash = await api('GET', `/api/finance/sponsorships/month?fundId=${fundId}&month=${cur}`, admin);
    ok(num(dash.arrears) >= 800 && num(dash.sponsorsWithArrears) >= 1, `dashboard arrears ${dash.arrears}, sponsors ${dash.sponsorsWithArrears}`);
    const p = await pay(G, 400, addMonths(cur, -2), 400);
    await approve(p.transactionId);
    eq(num((await row(G, `?month=${cur}`)).arrears), 400, 'a paid earlier month leaves the arrears');
  });

  await s.proof('1.7', 'ending a sponsorship cancels the credit of a month it no longer needs', async () => {
    const H = await sponsor('TRIM');
    const sp = await sponsorship(H, families[0], 600);
    const p = await pay(H, 600, null, 0);
    await approve(p.transactionId);
    const { id: creditId } = await api('POST', `/api/finance/sponsors/${H}/apply-balance`, admin, { month: next, amount: 600, fundId }, [201]);
    await api('POST', `/api/finance/sponsorships/${sp.id}/end?lastMonth=${cur}`, admin, { reason: 'KPROOF rvf end' }, [204]);
    const credit = sql1(`select "IsCancelled"::text || '|' || coalesce("CancelReason", '') from fin."SponsorMonthCredits" where "Id" = '${creditId}'`);
    ok(credit.startsWith('true|') && credit.includes(sp.number), `next month's credit cancelled: ${credit}`);
    eq(sqlOrgBalance(H), 600, 'the money is back in the balance');
  });

  await s.proof('1.8', 'a last month outside 2000-2100 is a 400', async () => {
    const I = await sponsor('MONTH');
    const sp = await sponsorship(I, families[1], 100);
    const r = await request('POST', `/api/finance/sponsorships/${sp.id}/cancel?lastMonth=0001-01-01`, { token: admin, body: { reason: 'KPROOF rvf' } });
    eq(r.status, 400, `status ${r.status} ${r.data?.title ?? ''}`);
  });

  // ── P2 beneficiaries ────────────────────────────────────────────────────────────────────────────────────────────────
  const gov = sql1(`select "Id" from ben."Governorates" where "Code"='01'`);
  const caseType = sql1(`select "Id" from ben."CaseTypes" where "IsActive" order by "CreatedAtUtc" limit 1`);
  const register = async (name) => (await api('POST', '/api/families', admin, {
    family: { nameAr: name, caseTypeIds: [caseType], governorateId: gov }, head: familyHead(`${name} رب`), beneficiaries: [] }, [201])).id;
  const root = (await api('POST', '/api/need-categories', admin, { parentId: null, nameAr: `KPROOF-كفالة ${tag}`, target: 'Family', isSensitive: false,
    minAge: null, socialStatusIds: [], isSelectable: true, defaultUnit: null, defaultUnitCost: null, sortOrder: 950, isSponsorable: true }, [201])).id
    ?? sql1(`select "Id" from ben."NeedCategories" where "NameAr" = 'KPROOF-كفالة ${tag}'`);
  const sponsorNeed = async (family, amount = 500) => (await api('POST', `/api/families/${family}/sponsorship-needs`, admin,
    { categoryId: root, beneficiaryId: null, monthlyAmount: amount, priority: 'Normal' }, [201])).lineId;

  await s.proof('2.1', 'H5: a need line a sponsorship points at can\'t be deleted', async () => {
    const fam = await register(`KPROOF-RVF حذف بند ${tag}`);
    const line = await sponsorNeed(fam);
    await api('POST', `/api/need-lines/${line}/status`, admin, { status: 'Open', note: null }, [204]); // a delete needs an Open line
    const sp = await sponsorship(await sponsor('LINE'), fam, 500, { needLineId: line });
    await expectError('DELETE', `/api/need-lines/${line}`, admin, undefined, 409, 'NeedLine.Linked');
    const r = await request('DELETE', `/api/need-lines/${line}`, { token: admin });
    ok(r.data.detail.includes(sp.number), `the message names ${sp.number}: «${r.data.detail}»`);
    eq(sql1(`select count(*) from ben."NeedLines" where "Id" = '${line}'`), '1', 'the line is still there');
  });

  await s.proof('2.2', 'gap: a line a running sponsorship points at can\'t be closed', async () => {
    const fam = await register(`KPROOF-RVF إغلاق بند ${tag}`);
    const line = await sponsorNeed(fam);
    const sp = await sponsorship(await sponsor('CLOSE'), fam, 500, { needLineId: line });
    await expectError('POST', `/api/need-lines/${line}/status`, admin, { status: 'Fulfilled', note: null }, 409, 'NeedLine.HasLiveUsage');
    await api('POST', `/api/finance/sponsorships/${sp.id}/end?lastMonth=${cur}`, admin, { reason: 'KPROOF rvf end' }, [204]);
    await api('POST', `/api/need-lines/${line}/status`, admin, { status: 'Fulfilled', note: null }, [204]);
  });

  await s.proof('2.3', 'H6: need-links hides a medical line from a reader without Members.Health', async () => {
    const row = sql1(`select n."FamilyId" || '|' || l."Id" from inv."Lendings" s join ben."NeedLines" l on l."Id" = s."NeedLineId"
      join ben."Needs" n on n."Id" = l."NeedId" join ben."NeedCategories" c on c."Id" = n."CategoryId" where c."IsSensitive" limit 1`);
    if (!row) fail('no lending on a medical need line in this database (run the lending proofs first)');
    const [fam, line] = row.split('|');
    const viewerId = sql1(`select "Id" from hr."AspNetUsers" where "UserName" = 'kproof.benviewer'`);
    if (!viewerId) fail('kproof.benviewer is missing (node tools/proofs/lending/benviewer.mjs)');
    const token = await userToken(admin, { id: viewerId, userName: 'kproof.benviewer' });
    const links = await api('GET', `/api/families/${fam}/lendings/need-links`, token);
    ok(!links.some((l) => l.needLineId === line), 'the medical line is not in the links');
    const all = await api('GET', `/api/families/${fam}/lendings/need-links`, admin);
    ok(all.some((l) => l.needLineId === line), 'the admin (Health) still sees it');
  });

  await s.proof('2.4', 'gap: a Waiting line that becomes «مكفول» takes back the family waiting mark it set', async () => {
    const fam = await register(`KPROOF-RVF انتظار ${tag}`);
    const line = await sponsorNeed(fam);
    await api('POST', `/api/need-lines/${line}/status`, admin, { status: 'Waiting', note: 'لا يوجد كافل', markFamilyWaiting: true }, [204]);
    eq(sql1(`select "Status" from ben."Families" where "Id" = '${fam}'`), '2', 'the family is waiting');
    await sponsorship(await sponsor('WAIT'), fam, 500, { needLineId: line, markNeedSponsored: true });
    let status = '';
    for (let i = 0; i < 40 && status !== '1'; i++) { await new Promise((r) => setTimeout(r, 500)); status = sql1(`select "Status" from ben."Families" where "Id" = '${fam}'`); }
    eq(sql1(`select "Status" from ben."NeedLines" where "Id" = '${line}'`), '3', 'the line is «مكفول»');
    eq(status, '1', 'the family is active again');
  });

  await s.proof('2.5', 'a need document note over 300 or a bad date is a 400', async () => {
    const fam = await register(`KPROOF-RVF مستند ${tag}`);
    const line = await sponsorNeed(fam);
    const needId = sql1(`select "NeedId" from ben."NeedLines" where "Id" = '${line}'`);
    const docType = sql1(`select "Id" from ben."DocumentTypes" where "IsActive" order by "CreatedAtUtc" limit 1`);
    const send = async (fields) => {
      const form = new FormData();
      form.append('file', new Blob([Buffer.from('%PDF-1.4\n1 0 obj<<>>endobj\ntrailer<<>>\n%%EOF\n')], { type: 'application/pdf' }), 'kproof-rvf.pdf');
      form.append('documentTypeId', docType);
      for (const [k, v] of Object.entries(fields)) form.append(k, v);
      const res = await fetch(`${process.env.AMS_API_URL ?? 'http://localhost:5280'}/api/needs/${needId}/documents`, { method: 'POST', headers: { Authorization: `Bearer ${admin}` }, body: form });
      return res.status;
    };
    eq(await send({ note: 'م'.repeat(301) }), 400, 'a 301-character note');
    eq(await send({ documentDate: 'not-a-date' }), 400, 'an unparsable date');
    eq(await send({ note: 'KPROOF', documentDate: today }), 200, 'a good one still uploads');
  });

  await s.proof('2.6', 'a family edit and a need-line add at once: both succeed, no 40P01', async () => {
    const fam = await register(`KPROOF-RVF تزامن ${tag}`);
    const before = process.env.AMS_API_LOG ? apiLogCount('40P01') : 0;
    const put = { nameAr: `KPROOF-RVF تزامن ${tag}`, phone: null, declaredHouseholdSize: null, address: null, notes: 'KPROOF rvf concurrent',
      caseTypeIds: [caseType], priorityId: null, incomeStatusId: null, monthlyIncome: null, incomeSources: null, governorateId: gov };
    const [a, b] = await Promise.all([
      request('PUT', `/api/families/${fam}`, { token: admin, body: put }),
      request('POST', `/api/families/${fam}/sponsorship-needs`, { token: admin, body: { categoryId: root, beneficiaryId: null, monthlyAmount: 100, priority: 'Normal' } }),
    ]);
    ok([200, 204].includes(a.status), `family edit -> ${a.status} ${a.data?.title ?? ''}`);
    eq(b.status, 201, `need add -> ${b.status} ${b.data?.title ?? ''}`);
    if (process.env.AMS_API_LOG) eq(apiLogCount('40P01') - before, 0, 'no 40P01');
  });

  await s.proof('2.7', 'a merge moves the source family\'s own open need into the target', async () => {
    const target = await register(`KPROOF-RVF دمج أ ${tag}`);
    const source = await register(`KPROOF-RVF دمج ب ${tag}`);
    const line = await sponsorNeed(source, 300);
    const head = (await api('GET', `/api/families/${source}/beneficiaries`, admin)).find((p) => p.isHead).id;
    await api('POST', `/api/families/${source}/merge`, admin, { intoFamilyId: target, relations: [{ beneficiaryId: head, relation: 'Brother' }], reasonKind: 'Other', reasonText: 'KPROOF rvf merge' }, [204]);
    eq(sql1(`select n."FamilyId" from ben."NeedLines" l join ben."Needs" n on n."Id" = l."NeedId" where l."Id" = '${line}'`), target, 'the open need is on the target');
  });

  // ── P3 inventory movements ──────────────────────────────────────────────────────────────────────────────────────────
  const daysFrom = (n) => sql1(`select ((now() at time zone 'Africa/Cairo')::date + ${n})::text`);
  const SE = '/api/inventory/stock-entries';

  await s.proof('3.1', 'a back-dated family issue never takes a batch expired as of today', async () => {
    const p = await f.product('FEFO', { tracked: true });
    await f.receipt(f.ids.main, [[p, 5, 1, `RVF-OLD-${tag}`, daysFrom(-5)], [p, 5, 1, `RVF-NEW-${tag}`, daysFrom(60)]], { supplierId: f.ids.donor });
    const issue = await f.entry({ entryType: 'Issue', purpose: 'Family', postingDate: daysFrom(-30), sourceWarehouseId: f.ids.main, familyId: f.ids.beneficiary, stockSource: 'Any' }, [[p, 3]]);
    const batches = sql1(`select string_agg(b."BatchNumber", ',') from inv."StockEntryItems" i join inv."ProductBatches" b on b."Id" = i."BatchId" where i."EntryId" = '${issue.id}'`);
    eq(batches, `RVF-NEW-${tag}`, 'the in-date batch is issued, never the one expired since');
  });

  await s.proof('3.2', 'no stock moves into an inactive warehouse', async () => {
    // a fresh KPROOF warehouse, deactivated (kept, BR-007)
    const inactive = await api('POST', '/api/inventory/warehouses', admin, { code: `RVF${Date.now().toString(36).slice(-5).toUpperCase()}`,
      nameAr: `KPROOF-مخزن موقوف ${tag}`, warehouseType: 'Main', address: null, notes: 'KPROOF rvf' }, [201]).then((r) => r.id ?? r);
    await api('PUT', `/api/inventory/warehouses/${inactive}/active`, admin, { isActive: false }, [204]);
    const p = await f.product('INACTIVE');
    const r = await f.entry({ entryType: 'Receipt', purpose: 'Donation', targetWarehouseId: inactive, supplierId: f.ids.donor }, [[p, 1]], { raw: true });
    eq(r.status, 409, `status (${r.data?.title})`); eq(r.data?.title, 'Warehouse.Inactive', 'code');
  });

  await s.proof('3.3', 'a party the purpose does not use is refused', async () => {
    const p = await f.product('PARTY');
    const r = await f.entry({ entryType: 'Transfer', purpose: 'Transfer', sourceWarehouseId: f.ids.main, targetWarehouseId: f.ids.store, familyId: f.ids.beneficiary }, [[p, 1]], { submit: false, raw: true });
    eq(r.status, 400, `status (${r.data?.title})`); eq(r.data?.title, 'StockEntry.PartyNotAllowed', 'code');
  });

  await s.proof('3.4', 'whoever entered a count\'s quantities can\'t submit it over the threshold', async () => {
    const p = await f.product('COUNT');
    await f.receipt(f.ids.main, [[p, 5]], { supplierId: f.ids.donor });
    await api('PUT', '/api/inventory/settings/Inventory.AdjustmentApprovalThreshold', admin, { value: '1' }, [204]);
    try {
      const c = await api('POST', '/api/inventory/stock-counts', f.tokens.im, { warehouseId: f.ids.main, countDate: today, isOpening: false, reason: 'Periodic', reasonText: 'KPROOF rvf', notes: null }, [201]);
      const items = (await api('GET', `/api/inventory/stock-counts/${c.id}`, admin)).items;
      const it = items.find((i) => i.productId === p);
      await api('PUT', `/api/inventory/stock-counts/${c.id}`, admin, { countDate: today, reason: 'Periodic', reasonText: 'KPROOF rvf', notes: null,
        lines: [it ? { itemId: it.id, countedQuantity: 2 } : { productId: p, batchId: null, countedQuantity: 2 }], removeItemIds: null }, [204]);
      const r = await request('POST', `/api/inventory/stock-counts/${c.id}/submit`, { token: admin });
      eq(r.data?.title, 'StockCount.CannotSubmitOwnCount', `the admin entered the quantities -> ${r.status} ${r.data?.title}`);
      const r2 = await request('POST', `/api/inventory/stock-counts/${c.id}/submit`, { token: f.tokens.im });
      eq(r2.data?.title, 'StockCount.CannotSubmitOwnCount', `the creator -> ${r2.status} ${r2.data?.title}`);
    } finally {
      await api('PUT', '/api/inventory/settings/Inventory.AdjustmentApprovalThreshold', admin, { value: '0' }, [204]);
    }
  });

  await s.proof('3.5', 'an unlinked family return is capped by what the family was issued', async () => {
    const fam = await register(`KPROOF-RVF مرتجع ${tag}`);
    const p = await f.product('RETURN');
    await f.receipt(f.ids.main, [[p, 10]], { supplierId: f.ids.donor });
    await f.familyIssue(fam, [[p, 3]]);
    const r = await f.familyReturn(fam, [[p, 4]], { raw: true });
    eq(r.status, 409, `4 of 3 issued -> ${r.status} ${r.data?.title}`); eq(r.data?.title, 'StockEntry.ExceedsIssuedQuantity', 'code');
    await f.familyReturn(fam, [[p, 3]]);
    const again = await f.familyReturn(fam, [[p, 1]], { raw: true });
    eq(again.status, 409, `nothing left to return -> ${again.status}`);
  });

  await s.proof('3.6', 'a transfer into a kitchen store carries the store\'s season', async () => {
    const p = await f.product('SEASON');
    await f.receipt(f.ids.main, [[p, 2]], { supplierId: f.ids.donor });
    const t = await f.entry({ entryType: 'Transfer', purpose: 'Transfer', sourceWarehouseId: f.ids.main, targetWarehouseId: f.ids.store }, [[p, 1]]);
    eq(sql1(`select coalesce("SeasonId"::text, '') from inv."StockEntries" where "Id" = '${t.id}'`), f.ids.season, 'the store\'s active season');
  });

  // ── P4 master data, lending, purchase orders ────────────────────────────────────────────────────────────────────────
  const newWarehouse = async (label, active = true) => {
    const id = await api('POST', '/api/inventory/warehouses', admin, { code: `RV${Date.now().toString(36).slice(-6).toUpperCase()}`,
      nameAr: `KPROOF-مخزن ${label} ${tag}`, warehouseType: 'Main', address: null, notes: 'KPROOF rvf' }, [201]).then((r) => r.id ?? r);
    if (!active) await api('PUT', `/api/inventory/warehouses/${id}/active`, admin, { isActive: false }, [204]);
    return id;
  };

  await s.proof('4.1', 'a purchase order into an inactive warehouse is refused', async () => {
    const off = await newWarehouse('PO', false);
    await expectError('POST', '/api/inventory/purchase-orders', admin, { warehouseId: off, supplierId: f.ids.vendor, notes: 'KPROOF rvf' }, 409, 'Warehouse.Inactive');
  });

  await s.proof('4.2', 'a warehouse with stock can\'t be deactivated', async () => {
    const w = await newWarehouse('STOCK');
    const p = await f.product('HOLD');
    await f.receipt(w, [[p, 1]], { supplierId: f.ids.donor });
    await expectError('PUT', `/api/inventory/warehouses/${w}/active`, admin, { isActive: false }, 409, 'Warehouse.HasOpenItems');
    const empty = await newWarehouse('EMPTY');
    await api('PUT', `/api/inventory/warehouses/${empty}/active`, admin, { isActive: false }, [204]);
  });

  await s.proof('4.3', 'a contribution kind rename is saved; the last routing kind can\'t be switched off', async () => {
    const id = (await api('POST', '/api/inventory/contribution-kinds', admin, { nameAr: `KPROOF-نوع ${tag}`, routesToInventory: false }, [201])).id;
    await api('PUT', `/api/inventory/contribution-kinds/${id}`, admin, { nameAr: `KPROOF-نوع معدّل ${tag}`, isActive: true }, [204]);
    eq(sql1(`select "NameAr" from inv."ContributionKinds" where "Id" = '${id}'`), `KPROOF-نوع معدّل ${tag}`, 'the new name is stored');
    await api('PUT', `/api/inventory/contribution-kinds/${id}`, admin, { nameAr: `KPROOF-نوع معدّل ${tag}`, isActive: false }, [204]);
    const routing = sql1(`select string_agg("Id"::text || ':' || "NameAr", ',') from inv."ContributionKinds" where "IsActive" and "RoutesToInventory"`).split(',');
    if (routing.length === 1) {
      const [only, name] = routing[0].split(':');
      await expectError('PUT', `/api/inventory/contribution-kinds/${only}`, admin, { nameAr: name, isActive: false }, 409, 'ContributionKind.LastRouting');
    } else {
      log(`  ${routing.length} active routing kinds - the last-kind refusal is not reachable on this database`);
    }
  });

  await s.proof('4.4', 'a keeper must be an existing, active employee', async () => {
    await expectError('POST', `/api/inventory/warehouses/${f.ids.main}/keepers`, admin, { employeeId: '01a10000-0000-7000-8000-000000000000' }, 404, 'Warehouse.KeeperEmployeeNotFound');
  });

  await s.proof('4.5', 'a new item can\'t go into an inactive category', async () => {
    const cat = (await api('POST', '/api/inventory/categories', admin, { nameAr: `KPROOF-تصنيف موقوف ${tag}`, parentCategoryId: null }, [201])).id;
    await api('PUT', `/api/inventory/categories/${cat}/active`, admin, { isActive: false }, [204]);
    const r = await request('POST', '/api/inventory/products', { token: admin, body: { sku: null, nameAr: `KPROOF-صنف ${tag}`, categoryId: cat,
      unitOfMeasureId: f.ids.unit, isBatchTracked: false, shelfLifeDays: null, description: null } });
    ok(r.status >= 400 && r.status < 500 && r.data?.title === 'Product.CategoryNotFound', `refused: ${r.status} ${r.data?.title}`);
  });

  await s.proof('4.6', 'an item with stock in a kitchen store can\'t become lendable', async () => {
    const p = await f.product('LENDSTORE');
    await f.storeReceipt([[p, 2]], { supplierId: f.ids.donor });
    await expectError('PUT', `/api/inventory/products/${p}/lendable`, admin, { isLendable: true, defaultLoanDays: 30, registerExisting: true }, 409, 'Product.LendableKitchenStoreStock');
    eq(sql1(`select "IsLendable"::text from inv."Products" where "Id" = '${p}'`), 'false', 'the item stays not lendable');
  });

  await s.proof('4.7', 'an unknown warehouse kind is a 400', async () => {
    eq((await request('GET', '/api/inventory/warehouses?kind=Nope', { token: admin })).status, 400, 'warehouses');
    eq((await request('GET', '/api/inventory/warehouses/mine?kind=Nope', { token: admin })).status, 400, 'mine');
  });

  return s.results;
}
