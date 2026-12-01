// SPN phase 4 (the sponsorship engine): sponsor payments, the fund's money, late and advance, the sponsor statement.
// Each run makes its own KPROOF data. Standalone: `node spn2.mjs` (admin only).
//
//   1  a payment is Pending; its recorder can't approve it (409 Spn.SelfApproval); a future date is 400 Spn.FutureDate;
//      another approves it and it counts in the sponsorship and its fund
//   2  late: payments cover the oldest dues first; an uncovered due past its date + grace is late; today's due is not
//   3  advance: paying beyond today's dues is an advance (it stays in the fund); nothing is late
//   4  the sponsor statement: dues with the part each payment covers, and his payments
//   5  reject and cancel: a rejected or cancelled payment never counts; deciding it again is 409 Spn.PaymentNotPending
//   6  a sponsor of another sponsorship can't be paid here (404 Spn.MemberNotFound)
import { pathToFileURL } from 'node:url';
import { adminToken, api, eq, fail, familyBody, familyHead, ok, sql1, suite, userToken } from './lib.mjs';
import { expectError } from './finlib.mjs';
import { secondApprover } from './spn1.mjs';

export default async function spn2(f) {
  const s = suite('spn2');
  const admin = f.tokens.admin;
  const tag = `SPP${Date.now().toString(36).toUpperCase()}`;
  const today = sql1(`select (now() at time zone 'Africa/Cairo')::date`);
  const tomorrow = sql1(`select (now() at time zone 'Africa/Cairo')::date + 1`);
  const start = sql1(`select ((now() at time zone 'Africa/Cairo')::date - interval '2 month')::date`);
  const fundId = sql1(`select "Id" from fin."Funds" where "Kind" = 1`);
  const monthly = sql1(`select "Id" from spn."DurationTypes" where "Unit" = 3 and "Every" = 1 and "IsActive" limit 1`) || fail('no monthly duration type');
  const other = await userToken(admin, await secondApprover(admin, tag));

  const sponsor = async (label) => (await api('POST', '/api/suppliers', admin, {
    nameAr: `KPROOF-كافل ${label} ${tag}`, supplierType: 'DonorIndividual', phone: '0101' + String(Math.floor(Math.random() * 9e6) + 1e6),
    email: null, address: null, contactPerson: null, taxNumber: null, notes: 'KPROOF spn2' }, [201])).id;
  const social = sql1('select "Id" from ben."SocialStatuses" where "IsActive" order by "CreatedAtUtc" limit 1');
  const caseType = sql1('select "Id" from ben."CaseTypes" where "IsActive" order by "CreatedAtUtc" limit 1');
  const family = async (i) => {
    const name = `KPROOF-SPP أسرة ${tag}-${i}`;
    return (await api('POST', '/api/families', admin, familyBody({ fullNameAr: name, head: familyHead(name), socialStatusId: social, caseTypeIds: [caseType] }), [201])).id;
  };
  const settings = await api('GET', '/api/spn/settings', admin);
  const setSettings = (grace, limit) => api('PUT', '/api/spn/settings', admin, { monthSwitchDay: settings.monthSwitchDay, graceDays: grace, approvalLimit: limit }, [204]);
  const directSponsorship = async (label, familyId, amount) => {
    const supplierId = await sponsor(label);
    const id = (await api('POST', '/api/spn/sponsorships', admin, {
      type: 'Direct',
      sponsorship: { nameAr: `KPROOF-كفالة ${label} ${tag}`, fundId, createFund: false, targetFamilies: null, startDate: start, endDate: null, notes: null },
      sponsor: { supplierId, share: 'Full', paysIn: 'Cash', durationTypeId: null, amount: null, startDate: start, endDate: null, notes: null },
    }, [201])).id;
    const needId = (await api('POST', `/api/spn/families/${familyId}/needs`, admin, {
      need: { beneficiaryId: null, needLineId: null, titleAr: `KPROOF مصروف ${label} ${tag}`, kind: 'Repeating', nature: 'Cash', durationTypeId: monthly,
        dueDate: start, endDate: null, itemId: null, warehouseId: null, priceSource: 'Manual', notes: null },
      cost: { quantity: null, unitPrice: null, amount }, cashAlternative: null }, [201])).id;
    await api('POST', `/api/spn/needs/${needId}/submit`, admin, undefined, [200]);
    await api('POST', `/api/spn/needs/${needId}/approve`, other, { approve: true, note: null }, [204]);
    await api('POST', `/api/spn/sponsorships/${id}/activate`, admin, undefined, [204]);
    await api('POST', `/api/spn/sponsorships/${id}/assignments`, admin, { needId, memberId: null, fromDate: start }, [201]);
    const d = await api('GET', `/api/spn/sponsorships/${id}`, admin);
    return { id, needId, memberId: d.members[0].id };
  };
  const pay = (sp, amount, paidOn = today, token = admin, codes = [201]) =>
    api('POST', `/api/spn/sponsorships/${sp.id}/payments`, token, { memberId: sp.memberId, amount, paidOn, reference: `KPROOF ${tag}`, notes: null }, codes);
  const money = (sp) => api('GET', `/api/spn/sponsorships/${sp.id}/money`, admin);
  const fundMoney = () => api('GET', `/api/spn/funds/${fundId}/money`, admin);

  let sp;
  try {
    await setSettings(0, 0);
    sp = await directSponsorship('أ', await family(1), 300);
    const fundBefore = await fundMoney();

    await s.proof('1', 'a payment is Pending; its recorder cannot approve it; another does and it counts', async () => {
      await expectError('POST', `/api/spn/sponsorships/${sp.id}/payments`, admin,
        { memberId: sp.memberId, amount: 400, paidOn: tomorrow, reference: null, notes: null }, 400, 'Spn.FutureDate');
      const id = (await pay(sp, 400)).id;
      let list = await api('GET', `/api/spn/payments?sponsorshipId=${sp.id}`, admin);
      eq(list.length, 1, 'one payment'); eq(list[0].status, 'Pending', 'Pending'); eq(list[0].canDecide, false, 'recorder cannot decide');
      ok(/^SPP_\d{6}$/.test(list[0].number), `number ${list[0].number}`);
      eq(Number((await money(sp)).pending), 400, 'pending 400');
      await expectError('POST', `/api/spn/payments/${id}/decide`, admin, { approve: true, note: null }, 409, 'Spn.SelfApproval');
      ok((await api('GET', `/api/spn/payments?sponsorshipId=${sp.id}`, other))[0].canDecide, 'another can decide');
      await api('POST', `/api/spn/payments/${id}/decide`, other, { approve: true, note: 'KPROOF' }, [204]);
      const m = await money(sp);
      eq(Number(m.received), 400, 'received 400'); eq(Number(m.pending), 0, 'nothing pending');
      const fund = await fundMoney();
      eq(Number(fund.received) - Number(fundBefore.received), 400, 'fund received +400');
      eq(Number(fund.balance) - Number(fundBefore.balance), 400, 'fund balance +400');
    });

    await s.proof('2', 'late: the oldest dues are covered first; an uncovered past due is late, today\'s is not', async () => {
      const m = (await money(sp)).members[0];
      eq(Number(m.required), 900, 'three dues to today'); eq(Number(m.paid), 400, 'paid 400');
      eq(Number(m.late), 200, 'the second due is 200 short'); eq(m.lateCount, 1, 'one late due'); eq(Number(m.advance), 0, 'no advance');
      ok(m.nextDue > today, `next due after today (${m.nextDue})`); eq(Number(m.nextAmount), 300, 'next amount');
    });

    await s.proof('3', 'advance: paying beyond today\'s dues is an advance; nothing is late', async () => {
      const id = (await pay(sp, 1000)).id;
      await api('POST', `/api/spn/payments/${id}/decide`, other, { approve: true, note: null }, [204]);
      const m = (await money(sp)).members[0];
      eq(Number(m.paid), 1400, 'paid 1400'); eq(Number(m.late), 0, 'nothing late'); eq(m.lateCount, 0, 'no late due');
      eq(Number(m.advance), 500, 'advance 500');
    });

    await s.proof('4', 'the sponsor statement: dues with what each payment covers, and his payments', async () => {
      const st = await api('GET', `/api/spn/members/${sp.memberId}/statement`, admin);
      eq(st.sponsorshipId, sp.id, 'sponsorship'); eq(st.from, start, 'from his start');
      const past = st.dues.filter((d) => d.day <= today);
      eq(past.length, 3, 'three dues to today'); ok(past.every((d) => Number(d.covered) === 300 && !d.isLate), 'all covered');
      const future = st.dues.filter((d) => d.day > today);
      ok(future.length >= 2, 'the coming months are listed'); eq(Number(future[0].covered), 300, 'the advance covers the next month');
      eq(Number(future[1].covered), 200, 'and part of the one after');
      eq(st.payments.length, 2, 'two payments'); ok(st.payments.every((p) => p.status === 'Approved'), 'both approved');
      await expectError('GET', `/api/spn/members/${sp.memberId}/statement?from=2024-01-01&to=2026-12-01`, admin, undefined, 400);
    });

    await s.proof('5', 'reject and cancel: neither counts; deciding again is 409', async () => {
      const before = Number((await money(sp)).received);
      const rejected = (await pay(sp, 60)).id;
      await api('POST', `/api/spn/payments/${rejected}/decide`, other, { approve: false, note: 'KPROOF مرفوضة' }, [204]);
      await expectError('POST', `/api/spn/payments/${rejected}/decide`, other, { approve: true, note: null }, 409, 'Spn.PaymentNotPending');
      const cancelled = (await pay(sp, 50)).id;
      await expectError('POST', `/api/spn/payments/${cancelled}/cancel`, admin, { reason: '' }, 400);
      await api('POST', `/api/spn/payments/${cancelled}/cancel`, admin, { reason: 'KPROOF خطأ إدخال' }, [204]);
      await expectError('POST', `/api/spn/payments/${cancelled}/decide`, other, { approve: true, note: null }, 409, 'Spn.PaymentNotPending');
      const m = await money(sp);
      eq(Number(m.received), before, 'received unchanged'); eq(Number(m.pending), 0, 'nothing pending');
      eq((await api('GET', `/api/spn/payments?sponsorshipId=${sp.id}&status=Rejected`, admin)).length, 1, 'filtered by status');
      eq((await api('GET', `/api/spn/payments?sponsorshipId=${sp.id}&status=Cancelled`, admin)).length, 1, 'one cancelled');
    });

    await s.proof('6', 'a sponsor of another sponsorship cannot be paid here', async () => {
      const second = await directSponsorship('ب', await family(2), 100);
      await expectError('POST', `/api/spn/sponsorships/${sp.id}/payments`, admin,
        { memberId: second.memberId, amount: 10, paidOn: today, reference: null, notes: null }, 404, 'Spn.MemberNotFound');
    });
  } finally {
    await setSettings(settings.graceDays, settings.approvalLimit);
  }
  return s.results;
}

if (import.meta.url === pathToFileURL(process.argv[1]).href) {
  const admin = await adminToken();
  const results = await spn2({ tokens: { admin } });
  const failed = results.filter((r) => !r.pass);
  console.log(`spn2: ${results.length - failed.length}/${results.length} passed`);
  for (const r of failed) console.log(`  FAIL ${r.id} ${r.title}: ${r.error}`);
  process.exit(failed.length ? 1 : 0);
}
