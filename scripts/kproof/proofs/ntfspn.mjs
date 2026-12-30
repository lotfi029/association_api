// The notification center (association_docs#292), ticket 299: the sponsorship kinds, 1 to 6. All are told in the morning.
// A proof makes the matter as a user would, waits for the check and reads the list as each person. Shared helpers: ntflib.mjs.
// Days pass over a record by moving its own dates back in the database, as if today were later.
//
//   1  a sponsor whose payment is near is told to who records payments, by name; the record is the sponsor
//   2  soon and late are the dashboard's, with its grace days; the late one takes the earlier one's place
//   3  a payment ends it once it is confirmed; one undone in Finance does not count as paid
//   4  a payment made ahead is never told; a suspended sponsorship owes nothing, though the dashboard shows its old dues
//   5  a payout that is due is told to who makes the orders, by the sponsorship's number; the order ends it
//   6  a sponsorship that ends: before, and on its day; one with no end date never; another end, or closing it, ends it
//   7  an amount from a sponsor that nobody confirmed since yesterday
//   8  a payout order not finished for three days, until its last line is confirmed
//   9  a need with no sponsorship for three days, by the family
//  10  the texts for 1, 2, 5 and 11 of every kind
//  11  no text, line or record holds an amount or a need's title
import { api, dayOffset, eq, fail, familyBody, familyHead, ok, sql, sql1, suite, waitFor } from './lib.mjs';
import { createAccount, financeFixture, FUND, reverse, submit } from './finlib.mjs';
import { check, list, mine, morning, one, said } from './ntflib.mjs';
import { employeeNames, newUser } from './rvlib.mjs';

const BASE = process.env.AMS_API_URL ?? 'http://localhost:5280';
const SPONSOR_PAYMENT = 1;
const PAYOUT_DUE = 2;
const ENDING = 3;
const PAYMENT_TO_CONFIRM = 4;
const UNFINISHED_ORDER = 5;
const NEED_WITHOUT = 6;
const ALL = [SPONSOR_PAYMENT, PAYOUT_DUE, ENDING, PAYMENT_TO_CONFIRM, UNFINISHED_ORDER, NEED_WITHOUT];
const AMOUNT = 98765;
const TITLE = 'KPROOF سر طبي';

employeeNames({
  ntfspnofficer: 'مسؤول كفالات الإشعارات', ntfspnaccountant: 'محاسب إشعارات الكفالات', ntfspnresearcher: 'باحث بلا كفالات',
});

export default async function ntfspn(f) {
  const s = suite('ntfspn', { sameDay: true });
  const { admin } = f.tokens;
  const start = dayOffset(-400);
  const social = (await api('POST', '/api/social-statuses', admin, { nameAr: `KPROOF-حالة الكفالات ${f.tag}` })).id;
  const caseType = (await api('POST', '/api/case-types', admin, { nameAr: `KPROOF-نوع الكفالات ${f.tag}` })).id;
  let made = 0;
  let box;

  // ---------- what a user makes ----------
  const name = (label) => `KPROOF-${label} ${f.tag}-${(made += 1)}`;
  const family = async () => {
    const nameAr = name('أسرة');
    const { id } = await api('POST', '/api/families', admin, familyBody({ fullNameAr: nameAr, socialStatusId: social, caseTypeIds: [caseType], head: familyHead(nameAr) }));
    return { id, nameAr };
  };
  /** A need for money, once, `due` days from today, ready to be sponsored. */
  const need = async (due) => {
    const home = await family();
    const { id } = await api('POST', `/api/spn/families/${home.id}/needs`, admin, {
      need: { beneficiaryId: null, titleAr: `${TITLE} ${f.tag}`, kind: 'OneTime', nature: 'Cash', durationTypeId: null, dueDate: dayOffset(due), endDate: null, itemId: null, warehouseId: null, priceSource: 'Manual', notes: null },
      cost: { quantity: null, unitPrice: null, amount: AMOUNT }, cashAlternative: null,
    });
    await api('POST', `/api/spn/needs/${id}/submit`, admin, undefined, [200]);
    return { id, family: home };
  };
  const sponsor = async () => {
    const nameAr = name('كافل');
    const { id } = await api('POST', '/api/suppliers', admin, { nameAr, supplierType: 'DonorIndividual', phone: null, email: null, address: null, contactPerson: null, taxNumber: null, notes: 'KPROOF' });
    return { id, nameAr };
  };
  const assign = (sponsorshipId, needId) => api('POST', `/api/spn/sponsorships/${sponsorshipId}/assignments`, admin, { needId, memberId: null, fromDate: start });
  /** An active sponsorship; with `due`, its sponsor pays for one need, that many days from today. `ends` is counted from today too. */
  const sponsorship = async ({ due = null, by = null, ends = null } = {}) => {
    const payer = by ?? await sponsor();
    const nameAr = name('كفالة');
    const { id } = await api('POST', '/api/spn/sponsorships', admin, {
      type: 'Direct',
      sponsorship: { nameAr, targetFamilies: null, startDate: start, endDate: ends === null ? null : dayOffset(ends), notes: null },
      sponsor: { supplierId: payer.id, share: 'Full', paysIn: 'Cash', durationTypeId: null, amount: null, startDate: start, endDate: null, notes: null },
    });
    await api('POST', `/api/spn/sponsorships/${id}/activate`, admin, undefined, [204]);
    const needed = due === null ? null : await need(due);
    if (needed) await assign(id, needed.id);
    const detail = await api('GET', `/api/spn/sponsorships/${id}`, admin);
    return { id, nameAr, sponsor: payer, need: needed, memberId: detail.members[0].id, number: detail.sponsorship.number };
  };
  const pay = async (of) => (await api('POST', `/api/spn/sponsorships/${of.id}/payments`, admin, { memberId: of.memberId, amount: AMOUNT, paidOn: dayOffset(0), reference: 'KPROOF', notes: null })).id;
  /** «تأكيد» of a payment, its money in a cash box at once. */
  const confirm = async (paymentId) => {
    box ??= await (async () => {
      const fm = (await financeFixture(f)).tokens.financemanager;
      return { fm, id: await createAccount(fm, { nameAr: `KPROOF-خزينة الكفالات ${f.tag}`, fundId: FUND.general() }) };
    })();
    const fund = sql1(`select "FundId" from spn."Payments" where "Id" = '${paymentId}'`);
    await waitFor(() => sql1(`select 1 from fin."Funds" where "Id" = '${fund}' and "IsActive"`), 'the pocket');
    await api('POST', `/api/spn/payments/${paymentId}/confirm`, admin, { accountId: box.id }, [204]);
  };
  const order = async (of) => {
    const { rows } = await api('GET', `/api/spn/due?sponsorshipId=${of.id}`, admin);
    const { id } = await api('POST', '/api/spn/orders', admin, { sponsorshipId: of.id, kind: 'Cash', rows: rows.map((r) => ({ assignmentId: r.assignmentId, day: r.day })), notes: null });
    return { id, number: (await api('GET', `/api/spn/orders/${id}`, admin)).order.number };
  };
  const setGrace = async (graceDays) => {
    const was = await api('GET', '/api/spn/settings', admin);
    await api('PUT', '/api/spn/settings', admin, { monthSwitchDay: was.monthSwitchDay, graceDays, approvalLimit: was.approvalLimit }, [204]);
    return was.graceDays;
  };

  // ---------- days that pass ----------
  /** Its need falls due `days` earlier, and what was told of the sponsor with it. */
  const duePasses = (days, of) => sql(`update spn."Needs" set "DueDate" = "DueDate" - ${days} where "Id" = '${of.need.id}';
    update ntf."Matters" set "Date" = "Date" - ${days} where "RecordId" in ('${of.sponsor.id}', '${of.id}') and "Kind" in (${SPONSOR_PAYMENT}, ${PAYOUT_DUE}) and "SolvedAtUtc" is null`);
  const endPasses = (days, of) => sql(`update spn."Sponsorships" set "EndDate" = "EndDate" - ${days} where "Id" = '${of.id}';
    update ntf."Matters" set "Date" = "Date" - ${days} where "RecordId" = '${of.id}' and "Kind" = ${ENDING} and "SolvedAtUtc" is null`);
  const madeDaysAgo = (table, days, id) => sql(`update spn."${table}" set "CreatedAtUtc" = "CreatedAtUtc" - interval '${days} days' where "Id" = '${id}'`);
  const approvedDaysAgo = (days, id) => sql(`update spn."Needs" set "ApprovedAtUtc" = "ApprovedAtUtc" - interval '${days} days', "CreatedAtUtc" = "CreatedAtUtc" - interval '${days} days' where "Id" = '${id}'`);

  // ---------- what a person reads ----------
  /** The newest notification of a kind that holds one record, with the record as the window shows it. */
  const about = async (token, kind, recordId) => {
    for (const row of await mine(token, kind)) {
      const record = (await one(token, row.id)).records.find((r) => r.recordId === recordId);
      if (record) return { ...row, record };
    }
    return null;
  };
  const told = async (token, kind, recordId) => (await about(token, kind, recordId)) !== null;
  /** The notification of one record alone: `title | line`, and «تم» when it is finished. */
  const reads = async (token, id) => {
    const row = (await list(token)).items.find((n) => n.id === id);
    return row ? `${row.titleAr} | ${row.lineAr}${row.isDone ? ' | تم' : ''}` : null;
  };
  const finished = (token, id, label) => waitFor(async () => (await list(token)).items.find((n) => n.id === id)?.isDone, `«تم»: ${label}`, 30000);
  const board = async (of) => (await api('GET', '/api/spn/dashboard', admin)).rows.find((r) => r.sponsorshipId === of.id) ?? fail('not on the dashboard');

  const officer = await newUser(admin, 'ntfspnofficer', ['SponsorshipOfficer']);
  const accountant = await newUser(admin, 'ntfspnaccountant', ['Accountant']);
  const researcher = await newUser(admin, 'ntfspnresearcher', ['BeneficiaryOfficer']);
  /** Who is told of a record: the three people and the administrator. */
  const receivers = async (kind, recordId) => {
    const people = [['officer', officer.token], ['accountant', accountant.token], ['researcher', researcher.token], ['admin', admin]];
    const names = [];
    for (const [person, token] of people) if (await told(token, kind, recordId)) names.push(person);
    return names.join(' ');
  };

  const graceWas = await setGrace(0);
  try {
    await s.proof(1, 'A sponsor whose payment is near is told to who records payments, by name', async () => {
      await morning(SPONSOR_PAYMENT); // what the runs before this one left
      const near = await sponsorship({ due: 3 });
      const far = await sponsorship({ due: 4 });
      await check();
      ok(!await told(officer.token, SPONSOR_PAYMENT, near.sponsor.id), 'told today already: nothing before the next morning');
      await morning(SPONSOR_PAYMENT);

      const row = await about(officer.token, SPONSOR_PAYMENT, near.sponsor.id) ?? fail('the officer is not told');
      eq(`${row.titleAr} | ${row.lineAr}`, `موعد دفع كفيل خلال 3 أيام | ${near.sponsor.nameAr}`, 'the text');
      eq(`${row.module} ${row.total} ${row.isUnread} ${row.isLate}`, 'sponsorships 1 true false', 'the row');
      eq(row.record.nameAr, near.sponsor.nameAr, 'its record is the sponsor');
      eq(await receivers(SPONSOR_PAYMENT, near.sponsor.id), 'officer accountant admin', 'who is told');
      ok(!await told(admin, SPONSOR_PAYMENT, far.sponsor.id), 'not the one in four days');
    });

    await s.proof(2, 'Soon and late are the dashboard\'s, with its grace days', async () => {
      await setGrace(5);
      await morning(SPONSOR_PAYMENT);
      const inGrace = await sponsorship({ due: -5 });
      await morning(SPONSOR_PAYMENT);
      const before = await about(officer.token, SPONSOR_PAYMENT, inGrace.sponsor.id) ?? fail('not told');
      eq(`${before.titleAr} ${before.isLate} ${(await board(inGrace)).lateCount}`, 'موعد دفع كفيل خلال 3 أيام false 0', 'the last of its grace days: late nowhere');

      duePasses(1, inGrace);
      await morning(SPONSOR_PAYMENT);
      const late = await about(officer.token, SPONSOR_PAYMENT, inGrace.sponsor.id) ?? fail('not told when late');
      eq(`${late.titleAr} | ${late.lineAr} | ${late.isLate} ${late.isUnread} ${(await board(inGrace)).lateCount}`, `تأخر دفع كفيل | ${inGrace.sponsor.nameAr} | true true 1`, 'the day after: late in both');
      eq(await reads(officer.token, before.id), null, 'the earlier one is gone');
      await setGrace(0);
    });

    await s.proof(3, 'A confirmed payment ends it; one undone in Finance does not count as paid', async () => {
      await morning(SPONSOR_PAYMENT);
      const of = await sponsorship({ due: -1 });
      await morning(SPONSOR_PAYMENT);
      const row = await about(officer.token, SPONSOR_PAYMENT, of.sponsor.id) ?? fail('not told');
      const text = `تأخر دفع كفيل | ${of.sponsor.nameAr}`;
      eq(await reads(officer.token, row.id), text, 'late');

      const payment = await pay(of);
      await check();
      eq(await reads(officer.token, row.id), text, 'recorded and not confirmed: it waits still');
      await confirm(payment);
      await finished(officer.token, row.id, 'paid');
      eq(`${(await board(of)).lateCount}`, '0', 'nor late on the dashboard');

      const document = sql1(`select "Id" from fin."FinancialTransactions" where "SourceSponsorshipDocumentId" = '${payment}'`) || fail('no document');
      await submit(box.fm, await reverse(box.fm, document));
      await waitFor(async () => (await reads(officer.token, row.id)) === text, 'it waits again', 30000);
      eq(`${(await board(of)).lateCount}`, '1', 'and is late on the dashboard');
    });

    await s.proof(4, 'Paid ahead is never told; a suspended sponsorship owes nothing', async () => {
      await morning(SPONSOR_PAYMENT);
      const ahead = await sponsorship({ due: 2 });
      await confirm(await pay(ahead));
      const of = await sponsorship({ due: -1 });
      await morning(SPONSOR_PAYMENT);
      ok(!await told(admin, SPONSOR_PAYMENT, ahead.sponsor.id), 'paid ahead');
      const row = await about(officer.token, SPONSOR_PAYMENT, of.sponsor.id) ?? fail('not told');

      await api('POST', `/api/spn/sponsorships/${of.id}/suspend`, admin, undefined, [204]);
      await finished(officer.token, row.id, 'suspended');
      eq(`${(await board(of)).status} ${(await board(of)).lateCount}`, 'Suspended 1', 'the dashboard shows its old due');
      await api('POST', `/api/spn/sponsorships/${of.id}/resume`, admin, undefined, [204]);
      await waitFor(async () => !(await reads(officer.token, row.id)).endsWith('تم'), 'it owes again', 30000);
    });

    await s.proof(5, 'A payout that is due is told to who makes the orders, and the order ends it', async () => {
      await morning(PAYOUT_DUE);
      const today = await sponsorship({ due: 0 });
      const tomorrow = await sponsorship({ due: 1 });
      await morning(PAYOUT_DUE);
      const row = await about(officer.token, PAYOUT_DUE, today.id) ?? fail('not told');
      eq(`${row.titleAr} | ${row.lineAr} | ${row.module} ${row.total} ${row.isLate}`, `كفالة بانتظار الصرف | ${today.number} | sponsorships 1 false`, 'the text');
      eq(row.record.nameAr, today.number, 'its record is the sponsorship');
      eq(await receivers(PAYOUT_DUE, today.id), 'officer admin', 'who is told');
      ok(!await told(admin, PAYOUT_DUE, tomorrow.id), 'not the one of tomorrow');

      const made = await order(today);
      await finished(officer.token, row.id, 'on an order');
      await api('POST', `/api/spn/orders/${made.id}/cancel`, admin, { reason: 'KPROOF' }, [204]);
      await waitFor(async () => !(await reads(officer.token, row.id)).endsWith('تم'), 'the order was cancelled: it waits again', 30000);
    });

    await s.proof(6, 'A sponsorship that ends: before, and on its day; one with no end never', async () => {
      const edit = (of, ends) => api('PUT', `/api/spn/sponsorships/${of.id}`, admin, { nameAr: of.nameAr, targetFamilies: null, startDate: start, endDate: ends === null ? null : dayOffset(ends), notes: null }, [204]);
      await morning(ENDING);
      const near = await sponsorship({ ends: 30 });
      const far = await sponsorship({ ends: 31 });
      const open = await sponsorship();
      await morning(ENDING);
      const before = await about(officer.token, ENDING, near.id) ?? fail('not told');
      eq(`${before.titleAr} | ${before.lineAr} | ${before.module} ${before.total} ${before.isLate}`, `قرب انتهاء كفالة | ${near.number} | sponsorships 1 false`, 'the text');
      eq(before.record.nameAr, near.number, 'its record is the sponsorship');
      eq(await receivers(ENDING, near.id), 'officer admin', 'who is told');
      eq(`${await told(admin, ENDING, far.id)} ${await told(admin, ENDING, open.id)}`, 'false false', 'neither the one in 31 days nor the one with no end');

      endPasses(30, near);
      await morning(ENDING);
      const day = await about(officer.token, ENDING, near.id) ?? fail('not told on its day');
      eq(`${day.titleAr} | ${day.lineAr} | ${day.isUnread} ${day.isLate}`, `انتهاء كفالة اليوم | ${near.number} | true false`, 'on its day');
      eq(await reads(officer.token, before.id), null, 'the earlier one is gone');
      endPasses(1, near);
      await check();
      ok(!(await reads(officer.token, day.id)).endsWith('تم'), 'the day passed and nobody closed it: not finished');

      await edit(near, null);
      await finished(officer.token, day.id, 'it has no end any more');
      await edit(far, 10);
      await morning(ENDING);
      const next = await about(officer.token, ENDING, far.id) ?? fail('not told of the new end');
      await api('POST', `/api/spn/sponsorships/${far.id}/close`, admin, { on: dayOffset(0), reason: null, toFundId: null }, [204]);
      await finished(officer.token, next.id, 'closed');
    });

    await s.proof(7, 'An amount from a sponsor that nobody confirmed since yesterday', async () => {
      const of = await sponsorship({ due: 20 });
      const [old, fresh] = [await pay(of), await pay(of)];
      await morning(PAYMENT_TO_CONFIRM);
      ok(!await told(admin, PAYMENT_TO_CONFIRM, old), 'recorded today: not yet');
      madeDaysAgo('Payments', 1, old);
      await morning(PAYMENT_TO_CONFIRM);
      const row = await about(officer.token, PAYMENT_TO_CONFIRM, old) ?? fail('not told');
      eq(`${row.titleAr} | ${row.lineAr} | ${row.module} ${row.total} ${row.isLate}`, `مبلغ من كفيل بانتظار التأكيد | ${of.sponsor.nameAr} | sponsorships 1 false`, 'the text');
      eq(row.record.nameAr, of.sponsor.nameAr, 'its record is the payment, by the sponsor');
      eq(await receivers(PAYMENT_TO_CONFIRM, old), 'officer accountant admin', 'who is told');
      ok(!await told(admin, PAYMENT_TO_CONFIRM, fresh), 'not the one of today');
      await confirm(old);
      await finished(officer.token, row.id, 'confirmed');
    });

    await s.proof(8, 'A payout order that is not finished for three days', async () => {
      const of = await sponsorship({ due: 0 });
      await confirm(await pay(of));
      const made = await order(of);
      madeDaysAgo('Orders', 2, made.id);
      await morning(UNFINISHED_ORDER);
      ok(!await told(admin, UNFINISHED_ORDER, made.id), 'two days: not yet');
      madeDaysAgo('Orders', 1, made.id);
      await morning(UNFINISHED_ORDER);
      const row = await about(officer.token, UNFINISHED_ORDER, made.id) ?? fail('not told');
      const text = `أمر صرف بانتظار الإكمال | ${made.number}`;
      eq(`${row.titleAr} | ${row.lineAr} | ${row.module} ${row.total} ${row.isLate}`, `${text} | sponsorships 1 false`, 'the text');
      eq(row.record.nameAr, made.number, 'its record is the order');
      eq(await receivers(UNFINISHED_ORDER, made.id), 'officer admin', 'who is told');

      await api('POST', `/api/spn/orders/${made.id}/execute`, admin, { accountId: box.id, consent: null }, [204]);
      await check();
      eq(await reads(officer.token, row.id), text, 'paid out and not delivered: it waits still');
      for (const line of (await api('GET', `/api/spn/orders/${made.id}`, admin)).lines) {
        const form = new FormData();
        form.set('delivered', 'false');
        form.set('note', 'KPROOF لم يحضر');
        const answer = await fetch(`${BASE}/api/spn/orders/${made.id}/lines/${line.id}/confirm`, { method: 'POST', headers: { Authorization: `Bearer ${admin}` }, body: form });
        eq(answer.status, 204, 'a line is confirmed');
      }
      await finished(officer.token, row.id, 'completed');
    });

    await s.proof(9, 'A need with no sponsorship for three days, by the family', async () => {
      const of = await need(20);
      approvedDaysAgo(2, of.id);
      await morning(NEED_WITHOUT);
      ok(!await told(admin, NEED_WITHOUT, of.id), 'two days: not yet');
      approvedDaysAgo(1, of.id);
      await morning(NEED_WITHOUT);
      const row = await about(officer.token, NEED_WITHOUT, of.id) ?? fail('not told');
      eq(`${row.titleAr} | ${row.lineAr} | ${row.module} ${row.total} ${row.isLate}`, `احتياج بلا كفالة | ${of.family.nameAr} | sponsorships 1 false`, 'the text');
      eq(row.record.nameAr, of.family.nameAr, 'its record is the need, by the family');
      eq(await receivers(NEED_WITHOUT, of.id), 'officer admin', 'who is told');

      const home = await sponsorship();
      const { id: assignment } = await assign(home.id, of.id);
      await finished(officer.token, row.id, 'linked');
      await api('POST', `/api/spn/assignments/${assignment}/end`, admin, { on: dayOffset(0), reason: 'KPROOF' }, [204]);
      await morning(NEED_WITHOUT);
      ok((await reads(officer.token, row.id)).endsWith('تم'), 'its sponsorship ended today: three days begin again');
      sql(`update spn."Assignments" set "ToDate" = "ToDate" - 3 where "Id" = '${assignment}'`);
      await waitFor(async () => !(await reads(officer.token, row.id)).endsWith('تم'), 'three days without one', 30000);
    });

    await s.proof(10, 'The texts for 1, 2, 5 and 11 of every kind', async () => {
      const forms = [
        [1, ['موعد دفع كفيل خلال 3 أيام', 'تأخر دفع كفيل', 'كفالة بانتظار الصرف', 'قرب انتهاء كفالة', 'انتهاء كفالة اليوم',
          'مبلغ من كفيل بانتظار التأكيد', 'أمر صرف بانتظار الإكمال', 'احتياج بلا كفالة']],
        [2, ['موعد دفع كفيلين خلال 3 أيام', 'تأخر دفع كفيلين', 'كفالتان بانتظار الصرف', 'قرب انتهاء كفالتين', 'انتهاء كفالتين اليوم',
          'مبلغان من الكفلاء بانتظار التأكيد', 'أمرا صرف بانتظار الإكمال', 'احتياجان بلا كفالة']],
        [5, ['موعد دفع 5 كفلاء خلال 3 أيام', 'تأخر دفع 5 كفلاء', '5 كفالات بانتظار الصرف', 'قرب انتهاء 5 كفالات', 'انتهاء 5 كفالات اليوم',
          '5 مبالغ من الكفلاء بانتظار التأكيد', '5 أوامر صرف بانتظار الإكمال', '5 احتياجات بلا كفالة']],
        [11, ['موعد دفع 11 كفيلًا خلال 3 أيام', 'تأخر دفع 11 كفيلًا', '11 كفالة بانتظار الصرف', 'قرب انتهاء 11 كفالة', 'انتهاء 11 كفالة اليوم',
          '11 مبلغًا من الكفلاء بانتظار التأكيد', '11 أمر صرف بانتظار الإكمال', '11 احتياجًا بلا كفالة']],
      ];
      for (const [count, texts] of forms) {
        await morning(...ALL);
        const reader = await newUser(admin, 'ntfspnofficer', ['SponsorshipOfficer']);
        const sets = await Promise.all(Array.from({ length: count }, async () => {
          const near = await sponsorship({ due: 2, ends: 30 });
          const [payment, , made, { id: unlinked }] = await Promise.all([
            pay(near), sponsorship({ due: -1, ends: 0 }), sponsorship({ due: 0, by: near.sponsor }).then(order), need(20),
          ]);
          return { payment, order: made.id, unlinked };
        }));
        for (const { payment, order: made, unlinked } of sets) {
          madeDaysAgo('Payments', 1, payment);
          madeDaysAgo('Orders', 3, made);
          approvedDaysAgo(3, unlinked);
        }
        await morning(...ALL);
        eq((await mine(reader.token, ...ALL)).map((n) => n.titleAr).sort().join(' / '), [...texts].sort().join(' / '), `${count}: one of each`);
      }
    });

    await s.proof(11, 'No text, line or record holds an amount or a need\'s title', async () => {
      const rows = await mine(admin, ...ALL);
      eq(ALL.filter((kind) => !rows.some((n) => n.kind === kind)).join(), '', 'every kind is there to read');
      const windows = [];
      for (const n of rows) windows.push(await one(admin, n.id));
      const read = said(rows) + windows.flatMap((w) => [w.titleAr, ...w.records.map((r) => r.nameAr)]).join();
      eq(`${read.includes(String(AMOUNT))} ${read.includes('سر طبي')}`, 'false false', 'neither the amount nor the title');
    });
  } finally {
    await setGrace(graceWas);
  }

  return s.results;
}
