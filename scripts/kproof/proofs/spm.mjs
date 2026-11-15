// SPM (plan §6 rules, run prompt S2): sponsorships by month. Each proof makes its own KPROOF data through the API
// (a fresh fund with an account - so the month totals of THAT fund are exactly this run's - sponsors, a sponsorable need
// root, Monthly sponsorships) and checks the API against psql. "Today" is moved with the Development-only ?today= / ?now=.
//
//   1  R9: shown month at the 19th and the 21st x paid/unpaid - per sponsor and for the dashboard (one fund)
//   2  S4: the 20th 23:30 Cairo (21:30Z) is still day 20; 00:30 on the 21st (22:30Z) is day 21
//   3  R7/R8: dashboard KPIs = Σ sponsor rows = SQL (required, paid capped, remaining, balances) for 2 months
//   4  R7: المتاح = paid + balances; «بلا كافل» = the SQL definition (non-cancelled sponsorable line, no active sponsorship)
//   5  R6/M3: split limits - month part > payment (400), > available (400); a pending credit reserves the month
//   6  D-3: a credit counts only after its payment is approved («قيد الاعتماد» before)
//   7  M3: a rejected payment's credit is void and frees the month
//   8  D-3: a reversed payment's credit stops counting and its money leaves the balance
//   9  «خصم من الرصيد» (≤ balance, ≤ available) and «إلغاء الحساب» returns it to the balance
//  10  D-7: pause / resume / end months, and amend from a month keeps the earlier month's amount
//  11  R1/R2/M1: coverage per need line (1,200 of 1,500, then a 2nd sponsor 300 on the «مكفول» line -> 100 %)
//  12  R5: the need status changes ONLY with markNeedSponsored (InProgress «مكفول»), never otherwise
//  13  M6: redaction - the Storekeeper reads /sponsors/{id} with null money and gets 403 on the month reads
//  14  M6/S8: Health - a dev-only role without Members.Health (scripts/spm/dev-role.mjs) never sees a sensitive line
//  15  S7: a fixed SQL command count for /month/sponsors whatever the page size (run on a quiet API - AMS_SPM_QUIET=1)
//  16  M4: the legacy payment route refuses a Monthly sponsorship (409 Sponsorship.ModelMonthly)
//  17  «الفرد» on a Monthly sponsorship (FAM-A3 rules kept): a person of another household 409 MemberNotInFamily; a person of
//      the household is stored and read back (the famw3 member proof's monthly successor)
import { api, eq, fail, log, ok, request, sql1, suite } from './lib.mjs';
import { createAccount, expectError, apiLogCount } from './finlib.mjs';
import { ensureDevRole } from '../../spm/dev-role.mjs';

const pad = (n) => String(n).padStart(2, '0');
function monthOf(d) { return `${d.slice(0, 7)}-01`; }
function addMonths(m, k) { const [y, mo] = m.split('-').map(Number); const t = new Date(Date.UTC(y, mo - 1 + k, 1)); return `${t.getUTCFullYear()}-${pad(t.getUTCMonth() + 1)}-01`; }
const num = (v) => Number(v ?? 0);

/** SQL twin of SponsorMonthRules.AmountIn summed per sponsor (fund-filtered), and the counted credits. */
function sqlRequired(m, fundId, sponsor = null) {
  return num(sql1(`
    with s as (select * from fin."Sponsorships" where "Model" = 2 and "Status" <> 1 and "FundId" = '${fundId}' ${sponsor ? `and "SponsorSupplierId" = '${sponsor}'` : ''}),
    act as (select s."Id" from s where s."StartMonth" <= '${m}' and (s."EndMonth" is null or '${m}' <= s."EndMonth")
      and not exists (select 1 from fin."SponsorshipPauses" p where p."SponsorshipId" = s."Id" and '${m}' >= p."FromMonth" and (p."ToMonth" is null or '${m}' <= p."ToMonth")))
    select coalesce(sum((select x."Amount" from fin."SponsorshipAmounts" x where x."SponsorshipId" = a."Id" and x."FromMonth" <= '${m}' order by x."FromMonth" desc limit 1)), 0) from act a`));
}
function sqlPaid(m, fundId, sponsor) {
  return num(sql1(`select coalesce(sum(k."Amount"), 0) from fin."SponsorMonthCredits" k left join fin."FinancialTransactions" t on t."Id" = k."TransactionId"
    where not k."IsCancelled" and k."FundId" = '${fundId}' and k."SupplierId" = '${sponsor}' and k."Month" = '${m}'
      and (k."Source" <> 1 or (t."Status" = 3 and not exists (select 1 from fin."FinancialTransactions" r where r."ReversesTransactionId" = t."Id" and r."Status" = 3)))`));
}
function sqlBalance(fundId, sponsor) {
  const pay = num(sql1(`select coalesce(sum(t."Amount"), 0) from fin."FinancialTransactions" t where t."IsSponsorPayment" and t."Type" = 1 and t."Status" = 3
    and t."FundId" = '${fundId}' and t."SourceSupplierId" = '${sponsor}' and not exists (select 1 from fin."FinancialTransactions" r where r."ReversesTransactionId" = t."Id" and r."Status" = 3)`));
  const cr = num(sql1(`select coalesce(sum(k."Amount"), 0) from fin."SponsorMonthCredits" k left join fin."FinancialTransactions" t on t."Id" = k."TransactionId"
    where not k."IsCancelled" and k."FundId" = '${fundId}' and k."SupplierId" = '${sponsor}'
      and (k."Source" <> 1 or (t."Status" = 3 and not exists (select 1 from fin."FinancialTransactions" r where r."ReversesTransactionId" = t."Id" and r."Status" = 3)))`));
  return pay - cr;
}

export default async function spm(f) {
  const s = suite('spm');
  const admin = f.tokens.admin;
  const tag = `SPM${Date.now().toString(36).toUpperCase()}`;
  const today = sql1(`select (now() at time zone 'Africa/Cairo')::date`);
  const cur = monthOf(today);
  const next = addMonths(cur, 1);
  const d = (day) => `${cur.slice(0, 8)}${pad(day)}`;

  // an isolated fund + cash account, so this fund's month totals are this run's only
  const fundId = (await api('POST', '/api/finance/funds', admin, { code: `SP${Date.now().toString(36).slice(-6).toUpperCase()}`, nameAr: `KPROOF-صندوق كفالات ${tag}`, notes: 'KPROOF spm' }, [201])).id;
  const account = await createAccount(admin, { nameAr: `KPROOF-خزينة ${tag}`, fundId, date: d(1) });
  const sponsor = async (label) => (await api('POST', '/api/suppliers', admin, {
    nameAr: `KPROOF-كافل ${label} ${tag}`, supplierType: 'DonorIndividual', phone: '01000000' + String(Math.floor(Math.random() * 900) + 100),
    email: null, address: null, contactPerson: null, taxNumber: null, notes: 'KPROOF spm' }, [201])).id;
  const families = sql1(`select string_agg("Id"::text, ',') from (select "Id" from ben."Families" where "Status" = 1 and "MergedIntoId" is null order by "CreatedAtUtc" desc limit 4) x`).split(',');
  if (families.length < 2) fail('need two active households');
  const sponsorship = async (sup, family, amount, extra = {}) => (await api('POST', '/api/finance/sponsorships', admin, {
    model: 2, sponsorSupplierId: sup, familyId: family, beneficiaryId: null, fundId, categoryId: null, monthlyAmount: amount,
    startMonth: cur, endMonth: null, needLineId: null, markNeedSponsored: false, notes: 'KPROOF spm', ...extra }, [201]));
  const pay = async (sup, amount, month, monthAmount, expected = [201]) => {
    const r = await request('POST', `/api/finance/sponsors/${sup}/payments`, { token: admin, body: {
      amount, date: today, accountId: account, paymentMethod: 'Cash', reference: null, notes: 'KPROOF spm', month, monthAmount } });
    if (!expected.includes(r.status)) fail(`payment -> ${r.status} ${r.data?.title ?? ''}`);
    return r.data;
  };
  const approve = (tx) => api('POST', `/api/finance/transactions/${tx}/approve`, admin, undefined, [200, 204]);
  const row = async (sup, q = '') => (await api('GET', `/api/finance/sponsors/${sup}/month${q}`, admin)).sponsor;
  const dash = (q = '') => api('GET', `/api/finance/sponsorships/month?fundId=${fundId}${q}`, admin);

  const A = await sponsor('A');
  const B = await sponsor('B');
  const sA = await sponsorship(A, families[0], 1200);
  const sB = await sponsorship(B, families[1], 300);
  log(`  fund ${fundId}, sponsors A ${A} (1200, ${sA.number}), B ${B} (300, ${sB.number}); current month ${cur}`);

  await s.proof('1', 'R9: the shown month at the 19th / 21st x paid / unpaid, per sponsor and for the dashboard', async () => {
    const a19 = await row(A, `?today=${d(19)}`);
    const a21 = await row(A, `?today=${d(21)}`);
    eq(a19.month, cur, 'A at the 19th (unpaid): current'); eq(a19.monthKind, 'Current', 'kind');
    eq(a21.month, cur, 'A at the 21st (unpaid): stays'); eq(a21.monthKind, 'Stay', 'kind');
    ok(a21.reasonAr.startsWith('يبقى'), `reason «${a21.reasonAr}»`);
    const p = await pay(A, 1200, cur, 1200);
    await approve(p.transactionId);
    const a21p = await row(A, `?today=${d(21)}`);
    const a19p = await row(A, `?today=${d(19)}`);
    eq(a21p.month, next, 'A at the 21st (paid): next month'); eq(a21p.monthKind, 'Next', 'kind');
    ok(a21p.paidMonthAr && a21p.reasonAr.startsWith('يُعرض'), `next reason «${a21p.reasonAr}», paid «${a21p.paidMonthAr}»`);
    eq(a19p.month, cur, 'A at the 19th (paid): still current');
    const b21 = await row(B, `?today=${d(21)}`);
    eq(b21.month, cur, 'B (unpaid) at the 21st: current');
    const dash21 = await dash(`&today=${d(21)}`);
    eq(dash21.kind, 'Stay', 'dashboard at the 21st with B unpaid: stays'); eq(dash21.month, cur, 'dashboard month');
    const pb = await pay(B, 300, cur, 300);
    await approve(pb.transactionId);
    const dash21b = await dash(`&today=${d(21)}`);
    eq(dash21b.kind, 'Next', 'dashboard at the 21st, everyone paid: next'); eq(dash21b.month, next, 'dashboard month next');
    const dash19 = await dash(`&today=${d(19)}`);
    eq(dash19.kind, 'Current', 'dashboard at the 19th: current');
    log(`  A 19 ${a19.monthKind}/${a19.month}, A 21 ${a21.monthKind} -> paid ${a21p.monthKind}/${a21p.month}; dashboard 21 ${dash21.kind} -> ${dash21b.kind} «${dash21b.reasonAr}»`);
  });

  await s.proof('2', 'S4: the 20th 23:30 Cairo is still day 20; 00:30 on the 21st is day 21 (org-local date, never UTC)', async () => {
    const before = await dash(`&now=${d(20)}T21:30:00Z`);
    const after = await dash(`&now=${d(20)}T22:30:00Z`);
    eq(before.kind, 'Current', '20th 23:30 Cairo (21:30Z) is ≤ 20');
    eq(after.kind, 'Next', '21st 00:30 Cairo (22:30Z) is > 20 (and everyone paid)');
  });

  await s.proof('3', 'R7/R8: dashboard KPIs = Σ rows = SQL for 2 months', async () => {
    for (const m of [cur, next]) {
      const k = await dash(`&month=${m}`);
      const rows = await api('GET', `/api/finance/sponsorships/month/sponsors?fundId=${fundId}&month=${m}&pageSize=200`, admin);
      const req = sqlRequired(m, fundId);
      const paid = [A, B].reduce((t, x) => t + Math.min(sqlPaid(m, fundId, x), sqlRequired(m, fundId, x)), 0);
      eq(num(k.required), req, `${m} required = SQL`);
      eq(num(k.required), rows.reduce((t, r) => t + num(r.required), 0), `${m} required = Σ rows`);
      eq(num(k.paid), paid, `${m} paid (capped) = SQL`);
      eq(num(k.remaining), rows.reduce((t, r) => t + num(r.remaining), 0), `${m} remaining = Σ rows`);
      eq(num(k.remaining), req - paid, `${m} remaining = SQL`);
      eq(num(k.balances), [A, B].reduce((t, x) => t + Math.max(sqlBalance(fundId, x), 0), 0), `${m} balances = SQL`);
      log(`  ${m}: required ${k.required}, paid ${k.paid}, remaining ${k.remaining}, balances ${k.balances}, households ${k.householdsWithSponsors}`);
    }
  });

  await s.proof('4', 'R7: المتاح = paid + balances; «بلا كافل» = SQL definition', async () => {
    const k = await dash();
    eq(num(k.available), num(k.paid) + num(k.balances), 'available = paid + balances');
    const m = k.month;
    const expected = num(sql1(`
      with needs as (select distinct n."FamilyId" from ben."NeedLines" l join ben."Needs" n on n."Id" = l."NeedId" join ben."NeedCategories" r on r."Id" = n."CategoryId"
                     where r."IsSponsorable" and l."Status" <> 5),
      act as (select distinct s."FamilyId" from fin."Sponsorships" s where (s."Model" = 1 and s."Status" = 2)
                or (s."Model" = 2 and s."Status" <> 1 and s."StartMonth" <= '${m}' and (s."EndMonth" is null or '${m}' <= s."EndMonth")
                    and not exists (select 1 from fin."SponsorshipPauses" p where p."SponsorshipId" = s."Id" and '${m}' >= p."FromMonth" and (p."ToMonth" is null or '${m}' <= p."ToMonth"))))
      select count(*) from needs where "FamilyId" not in (select "FamilyId" from act)`));
    eq(num(k.householdsWithoutSponsor), expected, 'households without a sponsor = SQL (admin: Health)');
    eq(num(k.waitingLines), num(sql1(`select count(*) from ben."NeedLines" l join ben."Needs" n on n."Id" = l."NeedId" join ben."NeedCategories" r on r."Id" = n."CategoryId" where r."IsSponsorable" and l."Status" = 2`)), 'waiting lines = SQL');
  });

  let cpay;
  const C = await sponsor('C');
  await sponsorship(C, families[2] ?? families[0], 1000);
  await s.proof('5', 'R6/M3: split limits - the month part ≤ payment, ≤ available; a pending credit reserves the month', async () => {
    await expectError('POST', `/api/finance/sponsors/${C}/payments`, admin, { amount: 500, date: today, accountId: account, paymentMethod: 'Cash', month: cur, monthAmount: 600 }, 400, 'Sponsorship.AmountExceedsPayment');
    await expectError('POST', `/api/finance/sponsors/${C}/payments`, admin, { amount: 5000, date: today, accountId: account, paymentMethod: 'Cash', month: cur, monthAmount: 1001 }, 400, 'Sponsorship.AmountExceedsRemaining');
    const p = await pay(C, 2000, cur, 600); // pending
    await expectError('POST', `/api/finance/sponsors/${C}/payments`, admin, { amount: 500, date: today, accountId: account, paymentMethod: 'Cash', month: cur, monthAmount: 500 }, 400, 'Sponsorship.AmountExceedsRemaining');
    const r = await row(C, `?month=${cur}`);
    eq(num(r.pendingCredits), 600, 'pending credit 600'); eq(num(r.available), 400, 'available = 1000 − 600 pending');
    cpay = p;
  });

  await s.proof('6', 'D-3: the credit counts only after approval («قيد الاعتماد» before)', async () => {
    const before = await row(C, `?month=${cur}`);
    eq(num(before.paid), 0, 'paid 0 while pending'); eq(num(before.pendingPayments), 2000, 'pending payment 2000'); eq(num(before.balance), 0, 'balance 0 while pending');
    await approve(cpay.transactionId);
    const after = await row(C, `?month=${cur}`);
    eq(num(after.paid), 600, 'paid 600 after approval'); eq(num(after.balance), 1400, 'balance 2000 − 600'); eq(num(after.balance), sqlBalance(fundId, C), 'balance = SQL');
  });

  await s.proof('7', 'M3: a rejected payment\'s credit is void and frees the month', async () => {
    const p = await pay(C, 300, cur, 300);
    eq(num((await row(C, `?month=${cur}`)).available), 100, 'available 100 with 300 pending');
    await api('POST', `/api/finance/transactions/${p.transactionId}/reject`, admin, { reason: 'KPROOF spm reject' }, [200, 204]);
    const r = await row(C, `?month=${cur}`);
    eq(num(r.pendingCredits), 0, 'no pending'); eq(num(r.available), 400, 'month freed (available 400)'); eq(num(r.paid), 600, 'paid unchanged');
  });

  await s.proof('8', 'D-3: a reversed payment\'s credit stops counting and its money leaves the balance', async () => {
    const p = await pay(C, 400, cur, 400);
    await approve(p.transactionId);
    const before = await row(C, `?month=${cur}`);
    eq(num(before.paid), 1000, 'paid 1000'); eq(num(before.balance), 1400, 'balance 1400');
    const rev = await api('POST', `/api/finance/transactions/${p.transactionId}/reverse`, admin, { reason: 'KPROOF spm reverse' }, [200, 201]);
    await approve(rev.id ?? rev);
    const after = await row(C, `?month=${cur}`);
    eq(num(after.paid), 600, 'paid back to 600'); eq(num(after.balance), 1400, 'balance unchanged (payment and its credit both gone)');
    eq(num(after.paid), sqlPaid(cur, fundId, C), 'paid = SQL');
  });

  await s.proof('9', '«خصم من الرصيد» ≤ balance and ≤ available; «إلغاء الحساب» returns it to the balance', async () => {
    await expectError('POST', `/api/finance/sponsors/${C}/apply-balance`, admin, { month: next, amount: 1500, fundId }, 400, 'Sponsorship.AmountExceedsBalance');
    await expectError('POST', `/api/finance/sponsors/${C}/apply-balance`, admin, { month: cur, amount: 500, fundId }, 400, 'Sponsorship.AmountExceedsRemaining');
    const { id } = await api('POST', `/api/finance/sponsors/${C}/apply-balance`, admin, { month: next, amount: 800, fundId }, [201]);
    const r = await row(C, `?month=${next}`);
    eq(num(r.paid), 800, 'next month paid 800 from the balance'); eq(num(r.remaining), 200, 'next month remaining 200'); eq(num(r.balance), 600, 'balance 1400 − 800');
    const ledger = await api('GET', `/api/finance/sponsors/${C}/ledger?pageSize=50`, admin);
    ok(ledger.some((l) => l.id === id && l.source === 'Balance' && l.canCancel), 'the credit is in «حركة الرصيد», cancellable');
    await api('POST', `/api/finance/sponsor-credits/${id}/cancel`, admin, undefined, [204]);
    await expectError('POST', `/api/finance/sponsor-credits/${id}/cancel`, admin, undefined, 409, 'Sponsorship.CreditCancelled');
    const r2 = await row(C, `?month=${next}`);
    eq(num(r2.paid), 0, 'cancelled: next month paid 0'); eq(num(r2.balance), 1400, 'back in the balance');
    const top = (await api('GET', `/api/finance/sponsors/${C}/ledger?pageSize=1`, admin))[0];
    eq(num(top.balanceAfter), 1400, 'ledger balance after the newest line = balance');
  });

  await s.proof('10', 'D-7: pause / resume / end by month; amend from a month keeps the earlier month', async () => {
    const D = await sponsor('D');
    const sp = await sponsorship(D, families[3] ?? families[1], 500);
    await api('POST', `/api/finance/sponsorships/${sp.id}/amend`, admin, { amount: 700, effectiveDate: next, makeOpenEnded: null }, [204]);
    eq(num((await row(D, `?month=${cur}`)).required), 500, 'current month keeps 500');
    eq(num((await row(D, `?month=${next}`)).required), 700, 'next month 700');
    await api('POST', `/api/finance/sponsorships/${sp.id}/suspend`, admin, { fromDate: next }, [204]);
    eq(num((await row(D, `?month=${next}`)).required), 0, 'paused next month: 0');
    eq(num((await row(D, `?month=${cur}`)).required), 500, 'the current month still counts');
    await api('POST', `/api/finance/sponsorships/${sp.id}/resume?month=${addMonths(cur, 2)}`, admin, {}, [204]);
    eq(num((await row(D, `?month=${next}`)).required), 0, 'resumed from +2: next month stays paused');
    eq(num((await row(D, `?month=${addMonths(cur, 2)}`)).required), 700, '+2 counts again');
    await api('POST', `/api/finance/sponsorships/${sp.id}/end?lastMonth=${addMonths(cur, 2)}`, admin, { reason: 'KPROOF spm end' }, [204]);
    eq(num((await row(D, `?month=${addMonths(cur, 3)}`)).required), 0, 'after the end month: 0');
    eq(num((await row(D, `?month=${addMonths(cur, 2)}`)).required), 700, 'the end month counts');
    eq(sqlRequired(addMonths(cur, 2), fundId, D), 700, 'SQL agrees');
  });

  // a sponsorable root (+ a sensitive one for proof 14), and a «بند كفالة» on a household
  const root = (await api('POST', '/api/need-categories', admin, { parentId: null, nameAr: `KPROOF-كفالة يتيم ${tag}`, target: 'Family', isSensitive: false,
    minAge: null, socialStatusIds: [], isSelectable: true, defaultUnit: null, defaultUnitCost: null, sortOrder: 900, isSponsorable: true }, [201])).id ?? null;
  const rootId = root ?? sql1(`select "Id" from ben."NeedCategories" where "NameAr" = 'KPROOF-كفالة يتيم ${tag}'`);
  const fam = families[0];
  const need = async (amount, category = rootId, family = fam) => (await api('POST', `/api/families/${family}/sponsorship-needs`, admin, { categoryId: category, beneficiaryId: null, monthlyAmount: amount, priority: 'Normal' }, [201])).lineId;
  const lineStatus = (id) => sql1(`select "Status" from ben."NeedLines" where "Id" = '${id}'`);
  const waitStatus = async (id, want) => { for (let i = 0; i < 30; i++) { if (lineStatus(id) === want) return; await new Promise((r) => setTimeout(r, 500)); } };

  await s.proof('11', 'R1/R2/M1: coverage per need line - 1,200 of 1,500, then a 2nd sponsor 300 on the «مكفول» line', async () => {
    const line = await need(1500);
    eq(lineStatus(line), '2', 'saved «انتظار» (Waiting = 2)');
    const E = await sponsor('E');
    const spE = await sponsorship(E, fam, 1200, { needLineId: line, markNeedSponsored: true });
    await waitStatus(line, '3');
    eq(lineStatus(line), '3', 'marked «مكفول» (InProgress = 3) by the checkbox');
    let n = (await api('GET', `/api/families/${fam}/sponsorship-needs`, admin)).find((x) => x.line.id === line);
    eq(num(n.covered), 1200, 'covered 1,200'); eq(num(n.uncovered), 300, 'uncovered 300');
    const F = await sponsor('F');
    const spF = await sponsorship(F, fam, 300, { needLineId: line, markNeedSponsored: true }); // M1: an «مكفول» line still takes a sponsor
    n = (await api('GET', `/api/families/${fam}/sponsorship-needs`, admin)).find((x) => x.line.id === line);
    eq(num(n.covered), 1500, 'covered 1,500 (100 %)'); eq(num(n.uncovered), 0, 'nothing uncovered'); eq(n.sponsorships.length, 2, 'two linked sponsorships');
    const fl = (await api('GET', `/api/finance/sponsorship-needs/family/${fam}`, admin)).find((x) => x.lineId === line);
    eq(num(fl.covered), 1500, 'the Finance-gated read agrees');
    // RVF (gap): the line can't be closed while a sponsorship on it runs - end both first.
    await expectError('POST', `/api/need-lines/${line}/status`, admin, { status: 'Cancelled', note: 'KPROOF spm', markBeneficiaryWaiting: false, markFamilyWaiting: false }, 409, 'NeedLine.HasLiveUsage');
    for (const sp of [spE, spF]) await api('POST', `/api/finance/sponsorships/${sp.id}/end?lastMonth=${cur}`, admin, { reason: 'KPROOF spm end' }, [204]);
    await api('POST', `/api/need-lines/${line}/status`, admin, { status: 'Cancelled', note: 'KPROOF spm', markBeneficiaryWaiting: false, markFamilyWaiting: false }, [200, 204]);
    await expectError('POST', '/api/finance/sponsorships', admin, { model: 2, sponsorSupplierId: F, familyId: fam, beneficiaryId: null, fundId, categoryId: null, monthlyAmount: 10, startMonth: cur, endMonth: null, needLineId: line, markNeedSponsored: false, notes: null }, 409, 'Sponsorship.NeedClosed');
    await expectError('POST', '/api/finance/sponsorships', admin, { model: 2, sponsorSupplierId: F, familyId: families[1], beneficiaryId: null, fundId, categoryId: null, monthlyAmount: 10, startMonth: cur, endMonth: null, needLineId: line, markNeedSponsored: false, notes: null }, 409, 'Sponsorship.NeedNotInFamily');
  });

  await s.proof('12', 'R5: the need status changes only with the checkbox', async () => {
    const line = await need(400);
    const G = await sponsor('G');
    await sponsorship(G, fam, 400, { needLineId: line, markNeedSponsored: false });
    await new Promise((r) => setTimeout(r, 3000));
    eq(lineStatus(line), '2', 'still «انتظار» without the checkbox');
    const p = await pay(G, 400, cur, 400); await approve(p.transactionId);
    await new Promise((r) => setTimeout(r, 1500));
    eq(lineStatus(line), '2', 'a payment changes no need status');
  });

  await s.proof('13', 'M6: redaction - the Storekeeper sees no money and no month reads', async () => {
    const sk = f.tokens.sk;
    const one = await request('GET', `/api/finance/sponsors/${A}`, { token: sk });
    ok(one.status === 200 || one.status === 403, `storekeeper /sponsors/{id} -> ${one.status}`);
    if (one.status === 200) { eq(one.data.requiredThisMonth, null, 'money null'); eq(one.data.advance, null, 'balance null'); }
    eq((await request('GET', '/api/finance/sponsorships/month', { token: sk })).status, 403, 'dashboard 403');
    eq((await request('GET', `/api/finance/sponsors/${A}/month`, { token: sk })).status, 403, 'sponsor month 403');
    eq((await request('POST', `/api/finance/sponsors/${A}/payments`, { token: sk, body: {} })).status, 403, 'payment 403');
  });

  await s.proof('14', 'M6/S8: a role without Members.Health never sees a sensitive sponsorship line', async () => {
    const sens = (await api('POST', '/api/need-categories', admin, { parentId: null, nameAr: `KPROOF-كفالة علاج ${tag}`, target: 'Family', isSensitive: true,
      minAge: null, socialStatusIds: [], isSelectable: true, defaultUnit: null, defaultUnitCost: null, sortOrder: 901, isSponsorable: true }, [201])).id
      ?? sql1(`select "Id" from ben."NeedCategories" where "NameAr" = 'KPROOF-كفالة علاج ${tag}'`);
    const line = await need(900, sens, families[1]);
    const dev = await ensureDevRole(admin);
    const waitingDev = await api('GET', '/api/finance/sponsorship-needs/waiting?pageSize=200', dev.token);
    const waitingAdmin = await api('GET', '/api/finance/sponsorship-needs/waiting?pageSize=200', admin);
    ok(waitingAdmin.some((w) => w.lineId === line), 'admin (Health) sees the line');
    ok(!waitingDev.some((w) => w.lineId === line), 'the dev role (no Health) does not');
    ok(!JSON.stringify(waitingDev).includes('KPROOF-كفالة علاج'), 'no medical name anywhere in its waiting list');
    const kAdmin = await dash(); const kDev = await api('GET', '/api/finance/sponsorships/month', dev.token); // RVF-LOW (A3): a fund outside its scope is a 404 now; the household counts are org-wide
    eq(num(kAdmin.waitingLines) - num(kDev.waitingLines) >= 1, true, `waiting count excludes sensitive lines (${kAdmin.waitingLines} vs ${kDev.waitingLines})`);
    await expectError('POST', '/api/finance/sponsorships', dev.token, { model: 2, sponsorSupplierId: A, familyId: families[1], beneficiaryId: null, fundId, categoryId: null, monthlyAmount: 10, startMonth: cur, endMonth: null, needLineId: line, markNeedSponsored: false, notes: null }, 409, 'Sponsorship.NeedNotInFamily');
  });

  await s.proof('15', 'S7: /month/sponsors runs a fixed number of SQL commands whatever the page size (quiet API)', async () => {
    if (process.env.AMS_SPM_QUIET !== '1') { log('  skipped: set AMS_SPM_QUIET=1 on a quiet API (S7)'); return; }
    const count = async (size) => { const a = apiLogCount('Executed DbCommand'); await api('GET', `/api/finance/sponsorships/month/sponsors?pageSize=${size}`, admin); await new Promise((r) => setTimeout(r, 400)); return apiLogCount('Executed DbCommand') - a; };
    await count(5);
    const c5 = await count(5); const c50 = await count(50);
    log(`  commands: pageSize 5 -> ${c5}, pageSize 50 -> ${c50}`);
    eq(c5, c50, 'same command count');
  });

  await s.proof('16', 'M4: the legacy payment route refuses a Monthly sponsorship', async () => {
    await expectError('POST', `/api/finance/sponsorships/${sA.id}/payments`, admin, { amount: 10, date: today, accountId: account, paymentMethod: 'Cash' }, 409, 'Sponsorship.ModelMonthly');
  });

  await s.proof('17', '«الفرد»: a person of another household is refused, a person of the household is kept', async () => {
    const pick = (fam) => sql1(`select "Id" from ben."Beneficiaries" where "FamilyId" = '${fam}' and "Status" = 1 order by "BeneficiaryNumber" limit 1`);
    const mine = pick(families[1]);
    const other = pick(families[0]);
    if (!mine || !other) { log('  skipped: households without an active person'); return; }
    const H = await sponsor('H');
    await expectError('POST', '/api/finance/sponsorships', admin, { model: 2, sponsorSupplierId: H, familyId: families[1], beneficiaryId: other, fundId, categoryId: null,
      monthlyAmount: 100, startMonth: cur, endMonth: null, needLineId: null, markNeedSponsored: false, notes: null }, 409, 'Sponsorship.MemberNotInFamily');
    const ok1 = await sponsorship(H, families[1], 100, { beneficiaryId: mine });
    const d = await api('GET', `/api/finance/sponsorships/${ok1.id}`, admin);
    eq(d.member?.id, mine, 'the person is stored'); eq(d.model, 2, 'Monthly'); eq(num(d.monthlyAmount), 100, 'monthly amount');
  });

  return s.results;
}
