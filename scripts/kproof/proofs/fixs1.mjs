// FIX-S1: the sponsorship reports R-S1 … R-S4, the finance dashboard's overdue tile and the «الكفالات» overdue badge read
// the Monthly model (SponsorMonthRules), not only the legacy installments. One KPROOF fund (so its figures are this run's
// only), one sponsor, one Monthly sponsorship started two months ago: the first month paid, the previous month left unpaid
// (late), the current month paid. The late month must show with the sponsor's month screen's figures in:
//
//   1  the sponsor's month screen (the reference): previous month required = remaining = the amount, paid 0; arrears = it
//   2  R-S1 sponsorships/monthly: the previous month's Monthly part (required, collected 0, remaining, unpaid now)
//   3  R-S2 sponsorships/sponsors-due: a Model-2 row for the sponsor (previous month, and «متأخر سابق» in the current month)
//   4  R-S3 sponsorships/paid-out: an approved expense to the sponsored family is a row with model 2
//   5  R-S4 overdue-aging: a Model-2 row for the late month, outstanding = the amount, bucket from the grace
//   6  the overdue badge (/sponsorships/overdue-count) for the fund = 1 late month; org-wide it equals the dashboard tile
import { api, eq, log, ok, request, sql1, suite } from './lib.mjs';
import { approve, categoryId, createAccount, submit } from './finlib.mjs';

const pad = (n) => String(n).padStart(2, '0');
const monthOf = (d) => `${d.slice(0, 7)}-01`;
function addMonths(m, k) { const [y, mo] = m.split('-').map(Number); const t = new Date(Date.UTC(y, mo - 1 + k, 1)); return `${t.getUTCFullYear()}-${pad(t.getUTCMonth() + 1)}-01`; }

export default async function fixs1(f) {
  const s = suite('fixs1');
  const admin = f.tokens.admin;
  const tag = `FS1${Date.now().toString(36).toUpperCase()}`;
  const today = sql1(`select (now() at time zone 'Africa/Cairo')::date`);
  const cur = monthOf(today);
  const prev = addMonths(cur, -1);
  const first = addMonths(cur, -2);
  const AMOUNT = 700;

  const fundId = (await api('POST', '/api/finance/funds', admin, { code: `S1${Date.now().toString(36).slice(-6).toUpperCase()}`, nameAr: `KPROOF-صندوق ${tag}`, notes: 'KPROOF fixs1' }, [201])).id;
  const account = await createAccount(admin, { nameAr: `KPROOF-خزينة ${tag}`, fundId, date: `${first.slice(0, 8)}01` });
  const sponsor = (await api('POST', '/api/suppliers', admin, {
    nameAr: `KPROOF-كافل متأخر ${tag}`, supplierType: 'DonorIndividual', phone: '01000000' + String(Math.floor(Math.random() * 900) + 100),
    email: null, address: null, contactPerson: null, taxNumber: null, notes: 'KPROOF fixs1' }, [201])).id;
  const family = sql1(`select "Id" from ben."Families" where "Status" = 1 and "MergedIntoId" is null order by "CreatedAtUtc" desc limit 1`);
  const sp = await api('POST', '/api/finance/sponsorships', admin, {
    model: 2, sponsorSupplierId: sponsor, familyId: family, beneficiaryId: null, fundId, categoryId: null, monthlyAmount: AMOUNT,
    startMonth: first, endMonth: null, needLineId: null, markNeedSponsored: false, notes: 'KPROOF fixs1' }, [201]);
  const pay = async (month) => {
    const r = await request('POST', `/api/finance/sponsors/${sponsor}/payments`, { token: admin, body: {
      amount: AMOUNT, date: today, accountId: account, paymentMethod: 'Cash', reference: null, notes: 'KPROOF fixs1', month, monthAmount: AMOUNT } });
    ok(r.status === 201, `payment ${month} -> ${r.status} ${r.data?.title ?? ''}`);
    await approve(admin, r.data.transactionId, [200, 204]);
  };
  await pay(first);
  await pay(cur);
  log(`  fund ${fundId}, sponsor ${sponsor}, ${sp.number} ${AMOUNT}/month from ${first}; paid ${first} and ${cur}, ${prev} left late`);
  const q = `fundId=${fundId}`;

  let screen;
  await s.proof('1', 'the sponsor month screen: the previous month is unpaid, and it is the current month\'s arrears', async () => {
    const p = (await api('GET', `/api/finance/sponsors/${sponsor}/month?month=${prev}`, admin)).sponsor;
    const c = (await api('GET', `/api/finance/sponsors/${sponsor}/month?month=${cur}`, admin)).sponsor;
    eq(Number(p.required), AMOUNT, 'previous required'); eq(Number(p.paid), 0, 'previous paid'); eq(Number(p.remaining), AMOUNT, 'previous remaining');
    eq(Number(c.remaining), 0, 'current month paid'); eq(Number(c.arrears), AMOUNT, 'current month arrears');
    screen = { required: Number(p.required), paid: Number(p.paid), remaining: Number(p.remaining), arrears: Number(c.arrears) };
  });

  await s.proof('2', 'R-S1: the previous month\'s Monthly part equals the screen', async () => {
    const r = await api('GET', `/api/finance/reports/sponsorships/monthly?from=${first}&to=${today}&${q}`, admin);
    const row = r.rows.find((x) => x.monthStart === prev);
    ok(row, 'previous month row');
    eq(Number(row.monthlyRequired), screen.required, 'monthlyRequired'); eq(Number(row.monthlyCollected), screen.paid, 'monthlyCollected');
    eq(Number(row.monthlyRemaining), screen.remaining, 'monthlyRemaining'); eq(Number(row.monthlyUnpaidNow), screen.remaining, 'monthlyUnpaidNow');
    eq(Number(row.required), screen.required, 'row required (fund has no legacy rows)'); eq(Number(row.unpaidNow), screen.remaining, 'row unpaidNow');
    eq(Number(r.total.monthlyRequired), 3 * AMOUNT, 'total required over three months');
    eq(Number(r.total.cashReceived), 2 * AMOUNT, 'cash received includes the Monthly sponsor payments');
  });

  await s.proof('3', 'R-S2: a Model-2 row for the sponsor, the previous month and the current month\'s late-earlier', async () => {
    const p = await api('GET', `/api/finance/reports/sponsorships/sponsors-due?month=${prev.slice(0, 7)}&${q}`, admin);
    const rp = p.rows.find((x) => x.sponsorSupplierId === sponsor && x.model === 2);
    ok(rp, 'Model-2 row in the previous month');
    eq(Number(rp.requiredThisMonth), screen.required, 'required'); eq(Number(rp.paidThisMonth), screen.paid, 'paid');
    eq(Number(rp.remainingThisMonth), screen.remaining, 'remaining');
    const c = await api('GET', `/api/finance/reports/sponsorships/sponsors-due?month=${cur.slice(0, 7)}&${q}`, admin);
    const rc = c.rows.find((x) => x.sponsorSupplierId === sponsor && x.model === 2);
    ok(rc, 'Model-2 row in the current month');
    eq(Number(rc.lateEarlierMonths), screen.arrears, 'late earlier = the screen\'s arrears'); eq(Number(rc.totalDue), screen.arrears, 'total due');
    eq(Number(c.total.totalDue), screen.arrears, 'report total');
  });

  await s.proof('4', 'R-S3: an approved expense to the sponsored family is a row with model 2', async () => {
    const r = await api('POST', '/api/finance/expenses', admin, {
      date: today, amount: 50, accountId: account, categoryId: categoryId('GENERAL-EXP'), paymentMethod: null, payeeSupplierId: null,
      payeeFamilyId: family, payeeText: null, reference: null, notes: 'KPROOF fixs1', kitchenId: null, seasonId: null, productionOrderId: null }, [201]);
    await submit(admin, r.id);
    await approve(admin, r.id, [200, 204]);
    const rep = await api('GET', `/api/finance/reports/sponsorships/paid-out?from=${first}&to=${today}&${q}`, admin);
    const row = rep.rows.find((x) => x.transactionId === r.id);
    ok(row, 'expense row'); eq(row.model, 2, 'row model'); eq(Number(rep.total), 50, 'total');
  });

  await s.proof('5', 'R-S4: a Model-2 row for the late month with the screen\'s remaining', async () => {
    const r = await api('GET', `/api/finance/reports/overdue-aging?sponsorId=${sponsor}&${q}`, admin);
    const rows = r.rows.filter((x) => x.model === 2);
    eq(rows.length, 1, 'one late month'); eq(rows[0].month, prev, 'the previous month');
    eq(Number(rows[0].outstanding), screen.remaining, 'outstanding'); eq(rows[0].sponsorshipNumber, sp.number, 'sponsorship number');
    eq(r.count, 1, 'count'); eq(Number(r.amount), screen.remaining, 'amount');
  });

  await s.proof('6', 'the badge for the fund = 1 late month; org-wide the badge equals the finance dashboard tile', async () => {
    const b = await api('GET', `/api/finance/sponsorships/overdue-count?${q}`, admin);
    eq(b.count, 1, 'fund badge count'); eq(b.sponsorMonths, 1, 'sponsor-months'); eq(Number(b.amount), screen.remaining, 'fund badge amount');
    const all = await api('GET', '/api/finance/sponsorships/overdue-count', admin);
    const d = await api('GET', '/api/finance/dashboard', admin);
    eq(d.overdueInstallments, all.count, 'tile count = badge'); eq(Number(d.overdueAmount), Number(all.amount), 'tile amount = badge');
    eq(d.overdueSponsorMonths, all.sponsorMonths, 'tile sponsor-months'); ok(d.overdueSponsorMonths >= 1, 'the tile counts a late Monthly month');
    log(`  org-wide: ${all.count} late (${all.installments} installments, ${all.sponsorMonths} sponsor-months), ${all.amount}`);
  });

  return s.results;
}
