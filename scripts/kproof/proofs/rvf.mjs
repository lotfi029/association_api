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
import { api, eq, fail, log, ok, request, sql1, suite } from './lib.mjs';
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
  const approve = (tx) => api('POST', `/api/finance/transactions/${tx}/approve`, admin, undefined, [200, 204]);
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

  return s.results;
}
