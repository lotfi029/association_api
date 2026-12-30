// SPN review fixes (the sponsorship engine): the sponsors routes, pause spans, the date guards, the reassign split and the
// medical-need title on every read. Each run makes its own KPROOF data. Standalone: `node spn6.mjs`.
//
//   1  sponsors: the list finds the sponsor, facets count it, by-id reads it, an unknown id is 404
//   2  pause: a suspension removes the dues from that day on; resume the same day brings them back
//   3  date guards: close / end assignment / end need before today → 400 Spn.DateInPast
//   4  reassign: an assignment that already ran is split - the old one ends yesterday, a new one starts today
//   5  medical need: without Members.Health the statement and the order line say «احتياج مخفي», and search skips its title
//   6  a payment reversed in Finance: the sponsors list, one sponsor, the facets and the dashboard all say late again
import { pathToFileURL } from 'node:url';
import { adminToken, api, eq, fail, familyBody, familyHead, log, ok, sql1, suite, userToken, waitFor } from './lib.mjs';
import { assertBalanced, createAccount, expectError, financeFixture, FUND, reverse, submit } from './finlib.mjs';
import { newUser } from './rvlib.mjs';
import { secondApprover } from './spn1.mjs';

const HIDDEN = 'احتياج مخفي';
const MEDICAL = '0f1c0205-0000-7000-8000-000001000000';
const MEDICAL_LEAF = '0f1c0205-0000-7000-8000-000001010200';

export default async function spn6(f) {
  const s = suite('spn6');
  const admin = f.tokens.admin;
  const tag = `SP6${Date.now().toString(36).toUpperCase()}`;
  const today = sql1(`select (now() at time zone 'Africa/Cairo')::date`);
  const yesterday = sql1(`select ((now() at time zone 'Africa/Cairo')::date - 1)::date`);
  const start = sql1(`select ((now() at time zone 'Africa/Cairo')::date - interval '2 month')::date`);
  const monthly = sql1(`select "Id" from spn."DurationTypes" where "Unit" = 3 and "Every" = 1 and "IsActive" limit 1`) || fail('no monthly duration type');
  const other = await userToken(admin, await secondApprover(admin, tag));
  const social = sql1('select "Id" from ben."SocialStatuses" where "IsActive" order by "CreatedAtUtc" limit 1');
  const caseType = sql1('select "Id" from ben."CaseTypes" where "IsActive" order by "CreatedAtUtc" limit 1');
  const name = `KPROOF-SP6 أسرة ${tag}`;
  const famId = (await api('POST', '/api/families', admin, familyBody({ fullNameAr: name, head: familyHead(name), socialStatusId: social, caseTypeIds: [caseType] }), [201])).id;
  const sponsor = async (label) => (await api('POST', '/api/suppliers', admin, {
    nameAr: `KPROOF-كافل ${label} ${tag}`, supplierType: 'DonorIndividual', phone: '0105' + String(Math.floor(Math.random() * 9e6) + 1e6),
    email: null, address: null, contactPerson: null, taxNumber: null, notes: 'KPROOF spn6' }, [201])).id;
  const need = async (title, extra = {}) => {
    const id = (await api('POST', `/api/spn/families/${famId}/needs`, admin, {
      need: { beneficiaryId: null, titleAr: title, kind: 'Repeating', nature: 'Cash', durationTypeId: monthly, dueDate: start,
        endDate: null, itemId: null, warehouseId: null, priceSource: 'Manual', notes: null, ...extra },
      cost: { quantity: null, unitPrice: null, amount: 100 }, cashAlternative: null }, [201])).id;
    await api('POST', `/api/spn/needs/${id}/submit`, admin, undefined, [200]);
    /* NOAPP: submit already activated need ${id} */
    return id;
  };
  const direct = async (supplierId, label) => {
    const id = (await api('POST', '/api/spn/sponsorships', admin, {
      type: 'Direct',
      sponsorship: { nameAr: `KPROOF-كفالة ${label} ${tag}`, targetFamilies: null, startDate: start, endDate: null, notes: null },
      sponsor: { supplierId, share: 'Full', paysIn: 'Cash', durationTypeId: null, amount: null, startDate: start, endDate: null, notes: null },
    }, [201])).id;
    const d = await api('GET', `/api/spn/sponsorships/${id}`, admin);
    const fund = d.sponsorship?.fundId ?? d.fundId ?? fail('no fund');
    await waitFor(() => sql1(`select 1 from fin."Funds" where "Id"='${fund}' and "IsActive"`), 'the new fund');
    await api('POST', `/api/spn/sponsorships/${id}/activate`, admin, undefined, [204]);
    return { id, memberId: d.members[0].id };
  };

  const s1 = await sponsor('مباشر');
  const a = await direct(s1, 'مباشرة');
  const cashNeed = await need(`KPROOF مصروف ${tag}`);
  await api('POST', `/api/spn/sponsorships/${a.id}/assignments`, admin, { needId: cashNeed, memberId: null, fromDate: start }, [201]);
  const horizon = sql1(`select ((now() at time zone 'Africa/Cairo')::date + interval '3 month')::date`);
  const futureDues = async () => (await api('GET', `/api/spn/members/${a.memberId}/statement?from=${start}&to=${horizon}`, admin)).dues
    .filter((d) => d.day >= today).length;
  log(`  fixture: family ${famId}, sponsorship ${a.id}`);

  await s.proof('1', 'sponsors: list, facets, by id, unknown 404', async () => {
    const list = await api('GET', `/api/spn/sponsors?search=${encodeURIComponent(tag)}`, admin);
    ok(list.some((r) => (r.supplierId ?? r.id) === s1), 'the list finds the sponsor');
    const facets = await api('GET', `/api/spn/sponsors/facets?search=${encodeURIComponent(tag)}`, admin);
    ok(facets.total >= 1, `facets total ${facets.total}`);
    const one = await api('GET', `/api/spn/sponsors/${s1}`, admin);
    eq(one.supplierId ?? one.id, s1, 'by id');
    await expectError('GET', '/api/spn/sponsors/00000000-0000-7000-8000-000000000001', admin, undefined, 404);
  });

  await s.proof('2', 'pause: suspend removes the coming dues, resume brings them back', async () => {
    const before = await futureDues();
    ok(before >= 3, `${before} dues from today on`);
    await api('POST', `/api/spn/sponsorships/${a.id}/suspend`, admin, undefined, [204]);
    eq(await futureDues(), 0, 'no due while suspended');
    await api('POST', `/api/spn/sponsorships/${a.id}/resume`, admin, undefined, [204]);
    eq(await futureDues(), before, 'back after resume');
  });

  await s.proof('3', 'date guards: close / end assignment / end need before today', async () => {
    const assignment = sql1(`select "Id" from spn."Assignments" where "SponsorshipId"='${a.id}' and "Status"=1 limit 1`) || fail('no assignment');
    const r = { on: yesterday, reason: 'KPROOF تاريخ ماض' };
    eq((await expectError('POST', `/api/spn/sponsorships/${a.id}/close`, admin, r, 400)).title, 'Spn.DateInPast', 'close');
    eq((await expectError('POST', `/api/spn/assignments/${assignment}/end`, admin, r, 400)).title, 'Spn.DateInPast', 'end assignment');
    eq((await expectError('POST', `/api/spn/needs/${cashNeed}/end`, admin, r, 400)).title, 'Spn.DateInPast', 'end need');
  });

  await s.proof('4', 'reassign: an assignment that already ran is split at today', async () => {
    const r1 = await sponsor('مسؤول 1');
    const r2 = await sponsor('مسؤول 2');
    const b = (await api('POST', '/api/spn/sponsorships', admin, {
      type: 'Batch',
      sponsorship: { nameAr: `KPROOF-دفعة ${tag}`, targetFamilies: null, startDate: start, endDate: null, notes: null },
      sponsor: { supplierId: r1, share: 'Responsible', paysIn: 'Cash', durationTypeId: null, amount: null, startDate: start, endDate: null, notes: null },
    }, [201])).id;
    const detail = await api('GET', `/api/spn/sponsorships/${b}`, admin);
    const fund = detail.sponsorship?.fundId ?? detail.fundId;
    await waitFor(() => sql1(`select 1 from fin."Funds" where "Id"='${fund}' and "IsActive"`), 'the batch fund');
    const m1 = detail.members[0].id;
    const m2 = (await api('POST', `/api/spn/sponsorships/${b}/members`, admin,
      { supplierId: r2, share: 'Responsible', paysIn: 'Cash', durationTypeId: null, amount: null, startDate: start, endDate: null, notes: null }, [201])).id;
    await api('POST', `/api/spn/sponsorships/${b}/activate`, admin, undefined, [204]);
    const n = await need(`KPROOF مسؤولية ${tag}`);
    const asg = (await api('POST', `/api/spn/sponsorships/${b}/assignments`, admin, { needId: n, memberId: m1, fromDate: start }, [201])).id;
    await api('PUT', `/api/spn/assignments/${asg}`, admin, { memberId: m2 }, [204]);
    eq(sql1(`select "Status"||'|'||"ToDate"||'|'||"MemberId" from spn."Assignments" where "Id"='${asg}'`), `2|${yesterday}|${m1}`, 'the old one ended yesterday, still on m1');
    eq(sql1(`select "FromDate"||'|'||"MemberId" from spn."Assignments" where "NeedId"='${n}' and "Status"=1`), `${today}|${m2}`, 'a new one from today on m2');
  });

  await s.proof('5', 'medical need: hidden title on the statement and the order line; search skips it', async () => {
    const head = (await api('GET', `/api/families/${famId}/beneficiaries`, admin)).find((p) => p.isHead).id;
    const line = await api('POST', `/api/families/${famId}/need-lines`, admin, { rootId: MEDICAL, beneficiaryId: head, categoryId: MEDICAL_LEAF }, [201]);
    const secret = `KPROOF سر طبي ${tag}`;
    const med = await need(secret, { needLineId: line.lineId, beneficiaryId: head });
    await api('POST', `/api/spn/sponsorships/${a.id}/assignments`, admin, { needId: med, memberId: null, fromDate: start }, [201]);
    const nh = (await newUser(admin, `SPN6-NOHEALTH`, ['FinanceManager'])).token;

    const st = await api('GET', `/api/spn/members/${a.memberId}/statement?from=${start}&to=${today}`, nh);
    const rows = st.dues.filter((d) => d.needId === med);
    ok(rows.length > 0, 'the statement lists the medical dues');
    ok(rows.every((d) => d.titleAr === HIDDEN), 'hidden without Health');
    ok(!JSON.stringify(st).includes(secret), 'the title never leaves');
    ok((await api('GET', `/api/spn/members/${a.memberId}/statement?from=${start}&to=${today}`, admin)).dues.some((d) => d.titleAr === secret), 'Health sees it');

    const due = await api('GET', `/api/spn/due?sponsorshipId=${a.id}`, nh);
    ok(!JSON.stringify(due).includes(secret), 'the due list hides it');

    const search = async (token) => (await api('GET', `/api/spn/needs?search=${encodeURIComponent('سر طبي ' + tag)}`, token));
    ok((await search(admin)).some((x) => x.id === med), 'Health finds it by title');
    ok(!(await search(nh)).some((x) => x.id === med), 'without Health the title is not matched');
  });

  await s.proof('6', 'a payment reversed in Finance is not counted: the sponsors list agrees with the dashboard', async () => {
    const fm = (await financeFixture(f)).tokens.financemanager;
    const box = await createAccount(fm, { nameAr: `KPROOF-SP6 خزينة ${tag}`, fundId: FUND.general() });
    const payer = await sponsor('معكوس');
    const p = await direct(payer, 'معكوسة');
    const once = await need(`KPROOF مرة واحدة ${tag}`, { kind: 'OneTime', durationTypeId: null });
    await api('POST', `/api/spn/sponsorships/${p.id}/assignments`, admin, { needId: once, memberId: null, fromDate: start }, [201]);
    const pay = async (amount) => {
      const id = (await api('POST', `/api/spn/sponsorships/${p.id}/payments`, admin,
        { memberId: p.memberId, amount, paidOn: today, reference: 'KPROOF', notes: null }, [201])).id;
      await api('POST', `/api/spn/payments/${id}/confirm`, admin, { accountId: box }, [204]);
      return id;
    };
    // Every read of the same money, each as "late amount, is late, advance, last payment".
    const check = async (late, advance, last, label) => {
      const search = encodeURIComponent(`معكوس ${tag}`);
      const [row, ...more] = await api('GET', `/api/spn/sponsors?search=${search}`, admin);
      eq(`${row?.id} ${more.length}`, `${payer} 0`, `${label}: the list has the sponsor alone`);
      const one = await api('GET', `/api/spn/sponsors/${payer}`, admin);
      const want = `${late} ${late > 0} ${advance} ${last}`;
      for (const [r, where] of [[row, 'the list'], [one, 'one sponsor']]) {
        eq(`${r.lateEarlierMonths} ${r.isLate} ${r.advance} ${r.lastPaymentDate}`, want, `${label}: ${where}`);
      }
      const { facets } = await api('GET', `/api/spn/sponsors/facets?search=${search}`, admin);
      eq(`${facets.money.late} ${facets.money.advance}`, `${Number(late > 0)} ${Number(advance > 0)}`, `${label}: the facets`);
      const board = (await api('GET', '/api/spn/dashboard', admin)).rows.find((r) => r.sponsorshipId === p.id) ?? fail('not on the dashboard');
      eq(`${board.late} ${board.collected}`, `${late} ${100 - late + advance}`, `${label}: the dashboard`);
    };

    await check(100, 0, null, 'nothing paid');
    const mistake = await pay(100);
    await check(0, 0, today, 'paid');
    const doc = sql1(`select "Id" from fin."FinancialTransactions" where "SourceSponsorshipDocumentId" = '${mistake}'`) || fail('no document');
    await submit(fm, await reverse(fm, doc));
    await check(100, 0, null, 'reversed');
    await pay(130);
    await check(0, 30, today, 'paid again: only the new payment counts');
    assertBalanced('spn6 6');
  });

  return s.results;
}

if (import.meta.url === pathToFileURL(process.argv[1]).href) {
  const admin = await adminToken();
  const results = await spn6({ tokens: { admin } });
  const failed = results.filter((r) => !r.pass);
  console.log(`spn6: ${results.length - failed.length}/${results.length} passed`);
  for (const r of failed) console.log(`  FAIL ${r.id} ${r.title}: ${r.error}`);
  process.exit(failed.length ? 1 : 0);
}
