// SPN phase 6 (the sponsorship engine): the dashboard, the four reports, the sponsor statement and their exports.
// Each run makes its own KPROOF sponsorship in a fund of its own. Standalone: `node spn5.mjs`.
//
//   1  dashboard: the sponsorship's row (required, collected, late); filter=late lists it; a bad filter is 400
//   2  sponsorship report: required, collected, spent, the need's due, the sponsor's balance
//   3  sponsor report: required and paid; hideNames shows «أسرة 1» and no family id
//   4  family report: due and received
//   5  overall report for the fund: required, collected, rate; months=3 gives three forecast months
//   6  sponsor statement: one member, its total and line; memberId + sponsorshipId together is 400
//   7  exports: csv (BOM + title), pdf, docx, xlsx; a bad format is 400; a user without Export is 403
import { pathToFileURL } from 'node:url';
import { adminToken, api, eq, fail, familyBody, familyHead, log, ok, sql1, suite, userToken, waitFor } from './lib.mjs';
import { createAccount, financeFixture, FUND, postSpnPayment } from './finlib.mjs';
import { ensureUser, expectError } from './finlib.mjs';
import { secondApprover } from './spn1.mjs';
import { pictures, zipParts } from './ziplib.mjs';

const BASE = process.env.AMS_API_URL ?? 'http://localhost:5280';

export default async function spn5(f) {
  const s = suite('spn5');
  const admin = f.tokens.admin;
  const tag = `SPR${Date.now().toString(36).toUpperCase()}`;
  const today = sql1(`select (now() at time zone 'Africa/Cairo')::date`);
  const start = sql1(`select ((now() at time zone 'Africa/Cairo')::date - interval '2 month')::date`);
  const monthly = sql1(`select "Id" from spn."DurationTypes" where "Unit" = 3 and "Every" = 1 and "IsActive" limit 1`) || fail('no monthly duration type');
  const other = await userToken(admin, await secondApprover(admin, tag));

  const social = sql1('select "Id" from ben."SocialStatuses" where "IsActive" order by "CreatedAtUtc" limit 1');
  const caseType = sql1('select "Id" from ben."CaseTypes" where "IsActive" order by "CreatedAtUtc" limit 1');
  const name = `KPROOF-SPR أسرة ${tag}`;
  const famId = (await api('POST', '/api/families', admin, familyBody({ fullNameAr: name, head: familyHead(name), socialStatusId: social, caseTypeIds: [caseType] }), [201])).id;
  const supplierId = (await api('POST', '/api/suppliers', admin, {
    nameAr: `KPROOF-كافل تقارير ${tag}`, supplierType: 'DonorIndividual', phone: '0104' + String(Math.floor(Math.random() * 9e6) + 1e6),
    email: null, address: null, contactPerson: null, taxNumber: null, notes: 'KPROOF spn5' }, [201])).id;

  // Fixture: one Direct sponsorship in its own fund, started two months ago, a cash need of 300 a month (3 dues = 900);
  // the sponsor pays 300; the first due is ordered and executed (300 spent).
  const a = (await api('POST', '/api/spn/sponsorships', admin, {
    type: 'Direct',
    sponsorship: { nameAr: `KPROOF-كفالة تقارير ${tag}`, targetFamilies: null, startDate: start, endDate: null, notes: null },
    sponsor: { supplierId, share: 'Full', paysIn: 'Cash', durationTypeId: null, amount: null, startDate: start, endDate: null, notes: null },
  }, [201])).id;
  const aDetail = await api('GET', `/api/spn/sponsorships/${a}`, admin);
  const fund = aDetail.sponsorship?.fundId ?? aDetail.fundId ?? fail('no fund on the sponsorship');
  await waitFor(() => sql1(`select 1 from fin."Funds" where "Id"='${fund}' and "IsActive"`), 'the new fund');
  const memberId = aDetail.members[0].id;
  const needId = (await api('POST', `/api/spn/families/${famId}/needs`, admin, {
    need: { beneficiaryId: null, titleAr: `KPROOF مصروف ${tag}`, kind: 'Repeating', nature: 'Cash',
      durationTypeId: monthly, dueDate: start, endDate: null, itemId: null, warehouseId: null, priceSource: 'Manual', notes: null },
    cost: { quantity: null, unitPrice: null, amount: 300 }, cashAlternative: null }, [201])).id;
  await api('POST', `/api/spn/needs/${needId}/submit`, admin, undefined, [200]);
  /* NOAPP: submit already activated need ${needId} */
  await api('POST', `/api/spn/sponsorships/${a}/activate`, admin, undefined, [204]);
  await api('POST', `/api/spn/sponsorships/${a}/assignments`, admin, { needId, memberId: null, fromDate: start }, [201]);
  const pay = (await api('POST', `/api/spn/sponsorships/${a}/payments`, admin, { memberId, amount: 300, paidOn: today, reference: `KPROOF ${tag}`, notes: null }, [201])).id;
  await api('POST', `/api/spn/payments/${pay}/confirm`, other, undefined, [204]);
  // An order is paid from the program's pocket, so the payment is posted in Finance first; the order counts as spent once its own expense is.
  const fm = (await financeFixture(f)).tokens.financemanager;
  const cash = await createAccount(fm, { nameAr: `KPROOF-SPR خزينة ${tag}`, fundId: FUND.general(), opening: 0 });
  await postSpnPayment(fm, pay, cash);
  const dueRows = (await api('GET', `/api/spn/due?sponsorshipId=${a}`, admin)).rows;
  eq(dueRows.length, 3, 'three dues in the fixture');
  const orderId = (await api('POST', '/api/spn/orders', admin, { sponsorshipId: a, kind: 'Cash', rows: [{ assignmentId: dueRows[0].assignmentId, day: dueRows[0].day }], notes: `KPROOF ${tag}` }, [201])).id;
  /* NOAPP: an order is executed straight from Prepared */
  await api('POST', `/api/spn/orders/${orderId}/execute`, other, undefined, [204]);
  await postSpnPayment(fm, orderId, cash);
  const number = sql1(`select "Number" from spn."Sponsorships" where "Id"='${a}'`);
  log(`  fixture: fund ${fund}, sponsorship ${number}, need ${needId}, order ${orderId}`);

  const range = `from=${start}&to=${today}`;

  await s.proof('1', 'dashboard: the row, filter=late, a bad filter', async () => {
    const d = await api('GET', `/api/spn/dashboard?fundId=${fund}`, admin);
    const row = d.rows.find((r) => r.sponsorshipId === a) ?? fail('the sponsorship is not on the dashboard');
    eq(Number(row.required), 900, 'required 900'); eq(Number(row.collected), 300, 'collected 300');
    ok(Number(row.late) > 0, `late ${row.late}`);
    const late = await api('GET', `/api/spn/dashboard?filter=late&fundId=${fund}`, admin);
    ok(late.rows.some((r) => r.sponsorshipId === a), 'filter=late lists it');
    await expectError('GET', '/api/spn/dashboard?filter=nope', admin, undefined, 400);
  });

  await s.proof('2', 'sponsorship report: required, collected, spent, the need and the sponsor', async () => {
    const r = await api('GET', `/api/spn/reports/sponsorships/${a}?${range}`, admin);
    eq(Number(r.required), 900, 'required'); eq(Number(r.collected), 300, 'collected'); eq(Number(r.spentCash), 300, 'spent');
    eq(Number(r.deficit), 600, 'deficit');
    // Collected 300 and spent 300, both posted: nothing is left, in the figures and in the pocket.
    eq(`${Number(r.fundBalance)} ${Number(r.realBalance)}`, '0 0', 'left of the collected, and the fund\'s own balance');
    const nRow = r.needs.find((n) => n.needId === needId) ?? fail('no need row');
    eq(Number(nRow.due), 900, 'need due'); eq(Number(nRow.spentCash), 300, 'need spent');
    const m = r.members[0];
    eq(Number(m.paid), 300, 'member paid'); eq(Number(m.balance), Number(m.paid) - Number(m.required), 'balance = paid − required');
  });

  await s.proof('3', 'sponsor report: totals; hideNames hides the family', async () => {
    const r = await api('GET', `/api/spn/reports/sponsors/${supplierId}?${range}`, admin);
    eq(Number(r.required), 900, 'required'); eq(Number(r.paid), 300, 'paid');
    eq(r.families.length, 1, 'one family'); eq(r.families[0].familyId, famId, 'family id shown');
    const h = await api('GET', `/api/spn/reports/sponsors/${supplierId}?${range}&hideNames=true`, admin);
    eq(h.families[0].label, 'أسرة 1', 'label hidden'); eq(h.families[0].familyId, null, 'no family id');
    ok(!JSON.stringify(h).includes(name), 'the family name is nowhere');
  });

  await s.proof('4', 'family report: due and received', async () => {
    const r = await api('GET', `/api/spn/reports/families/${famId}?${range}`, admin);
    eq(Number(r.due), 900, 'due'); eq(Number(r.received), 300, 'received');
    eq(r.needs.length, 1, 'one need'); eq(r.needs[0].sponsorshipNumber, number, 'its sponsorship');
  });

  await s.proof('5', 'overall report for the fund: totals and the forecast', async () => {
    const r = await api('GET', `/api/spn/reports/overall?${range}&fundId=${fund}&months=3`, admin);
    eq(Number(r.required), 900, 'required'); eq(Number(r.collected), 300, 'collected');
    eq(Number(r.collectionRate), 33.3, 'rate'); eq(Number(r.spentCash), 300, 'spent');
    eq(r.forecast.length, 3, 'three forecast months'); eq(r.funds.length, 1, 'one fund');
  });

  await s.proof('6', 'sponsor statement: the coming month; one target only', async () => {
    const r = await api('GET', `/api/spn/sponsor-statement?sponsorshipId=${a}`, admin);
    eq(r.members.length, 1, 'one member'); eq(Number(r.members[0].total), 300, 'total 300'); eq(r.members[0].lines.length, 1, 'one line');
    eq(Number(r.total), 300, 'statement total');
    await expectError('GET', `/api/spn/sponsor-statement?sponsorshipId=${a}&memberId=${memberId}`, admin, undefined, 400);
    await expectError('GET', `/api/spn/sponsor-statement?sponsorshipId=${a}&beneficiaries=selected&familyIds=nope`, admin, undefined, 400, 'Spn.FamilyIdsInvalid');
  });

  await s.proof('7', 'exports: csv, pdf, docx, xlsx; bad format 400; no Export 403', async () => {
    const file = async (path, token = admin) => {
      const r = await fetch(`${BASE}${path}`, { headers: { Authorization: `Bearer ${token}` } });
      return { status: r.status, type: r.headers.get('content-type'), disposition: r.headers.get('content-disposition'), body: Buffer.from(await r.arrayBuffer()) };
    };
    const csv = await file(`/api/spn/reports/sponsorships/${a}?${range}&format=csv`);
    eq(csv.status, 200, 'csv 200');
    eq(csv.body.subarray(0, 3).toString('hex'), 'efbbbf', 'csv BOM');
    ok(csv.body.toString('utf8').includes(number), 'csv names the sponsorship');
    ok(/attachment/.test(csv.disposition ?? ''), 'attachment');
    const text = csv.body.toString('utf8');
    ok(text.includes('رصيد الصندوق') && text.includes('المتبقي من المحصّل'), 'csv: the fund\'s balance and what is left of the collected');
    const pdf = await file(`/api/spn/reports/overall?${range}&fundId=${fund}&format=pdf`);
    eq(pdf.status, 200, 'pdf 200'); eq(pdf.body.subarray(0, 4).toString(), '%PDF', 'pdf magic');
    const docx = await file(`/api/spn/reports/families/${famId}?${range}&format=docx`);
    eq(docx.status, 200, 'docx 200'); eq(docx.body.subarray(0, 2).toString(), 'PK', 'docx zip');
    const xlsx = await file(`/api/spn/dashboard?fundId=${fund}&format=xlsx`);
    eq(xlsx.status, 200, 'xlsx 200'); eq(xlsx.body.subarray(0, 2).toString(), 'PK', 'xlsx zip');
    const st = await file(`/api/spn/sponsor-statement?sponsorshipId=${a}&format=pdf`);
    eq(st.status, 200, 'statement pdf'); eq(st.body.subarray(0, 4).toString(), '%PDF', 'statement magic');
    const sp = await file(`/api/spn/reports/sponsors/${supplierId}?${range}&hideNames=true&format=csv`);
    eq(sp.status, 200, 'sponsor csv'); ok(!sp.body.toString('utf8').includes(name), 'hidden names stay hidden in the file');
    const bad = await file(`/api/spn/reports/sponsorships/${a}?format=bad`);
    eq(bad.status, 400, 'bad format 400'); eq(JSON.parse(bad.body.toString()).title, 'Spn.FormatInvalid', 'code');
    // EXP-C: a report has the association's logo behind its text only; the heading of a document has it too (op122).
    const headers = pictures(zipParts(docx.body), /^word\/_rels\/header\d*\.xml\.rels$/);
    eq(headers.map(([, all]) => all.length).join(), '1,1', 'pictures of each heading: the watermark');
    const accountant = await userToken(admin, await ensureUser(admin, 'kproof.accountant'));
    const denied = await file(`/api/spn/reports/sponsorships/${a}?format=csv`, accountant);
    eq(denied.status, 403, 'no Export 403'); eq(JSON.parse(denied.body.toString()).title, 'Report.ExportNotPermitted', 'code');
  });

  return s.results;
}

if (import.meta.url === pathToFileURL(process.argv[1]).href) {
  const admin = await adminToken();
  const results = await spn5({ tokens: { admin } });
  const failed = results.filter((r) => !r.pass);
  console.log(`spn5: ${results.length - failed.length}/${results.length} passed`);
  for (const r of failed) console.log(`  FAIL ${r.id} ${r.title}: ${r.error}`);
  process.exit(failed.length ? 1 : 0);
}
