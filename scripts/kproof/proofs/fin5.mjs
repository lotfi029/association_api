// FINANCE F5 (docs/FINANCE-EXEC-PLAN.md §6): sponsorships. The schedule table (hand-calculated in the comments and in
// PROGRESS), the sponsor/beneficiary checks, payments allocated FIFO at approval, both overpayment policies and the credit
// (O4/R7: applied on Amend and Resume, kept when the policy turns to Reject, blocking a plain Complete), suspension (O6),
// overdue by each sponsor's grace days, and the two races: R7 (two half-remaining payments approved concurrently) and S2
// (a payment approved while another payment's reversal is approved). Every money proof ends with fin_balance_check.sql
// AND fin_sponsorship_check.sql. Non-admin users: kproof.accountant (manages, records), kproof.financemanager (approves).
import { api, dayOffset, eq, log, ok, request, sql, sql1, suite, today } from './lib.mjs';
import {
  apiLogCount, approve, assertConsistent, concurrently, createAccount, expectError, financeFixture, FUND, reverse,
} from './finlib.mjs';

export default async function fin5(f) {
  const s = suite('fin5');
  const { admin } = f.tokens;
  const fin = await financeFixture(f, { scoped: true });
  const acc = fin.tokens.accountant;
  const fm = fin.tokens.financemanager;
  const kacc = fin.tokens.kitchenaccountant;
  const GEN = FUND.general();
  let n = 0;
  const cash = await createAccount(fm, { nameAr: `KPROOF-F5 خزينة ${f.tag}`, fundId: GEN, opening: 5000 });
  const donor = async (label) => (await api('POST', '/api/suppliers', admin, {
    nameAr: `KPROOF-كافل ${label} ${f.tag}`, nameEn: null, supplierType: 'DonorIndividual', phone: null, email: null, address: null,
    contactPerson: null, taxNumber: null, notes: 'KPROOF finance' })).id;
  const create = async (token, { sponsor = f.ids.donor, beneficiary = f.ids.beneficiary, amount = 100, preset = 'Monthly', unit = null, count = null, start, end, expected = [201] }) =>
    (await api('POST', '/api/finance/sponsorships', token, {
      sponsorSupplierId: sponsor, beneficiaryId: beneficiary, fundId: null, categoryId: null, amount, preset, intervalUnit: unit,
      intervalCount: count, startDate: start, endDate: end, purpose: `KPROOF ${f.tag}-${++n}`, notes: null }, expected))?.id;
  const activate = (id, expected = [204]) => api('POST', `/api/finance/sponsorships/${id}/activate`, acc, undefined, expected);
  const sponsorship = async (opts) => { const id = await create(acc, opts); await activate(id); return id; };
  const schedule = (id) => sql(`select "PeriodStart" || '..' || "PeriodEnd" || ' due ' || "DueDate" || ' ' || "ExpectedAmount"
    from fin."SponsorshipInstallments" where "SponsorshipId" = '${id}' order by "SeqNo"`);
  const paid = (id) => sql(`select string_agg("PaidAmount"::text, ',' order by "SeqNo") from fin."SponsorshipInstallments" where "SponsorshipId" = '${id}'`);
  const pay = async (id, amount, expected = [201]) =>
    (await api('POST', `/api/finance/sponsorships/${id}/payments`, acc, { amount, date: today(), accountId: cash, paymentMethod: null, reference: null, notes: null }, expected))?.id;
  const detail = (id, token = acc) => api('GET', `/api/finance/sponsorships/${id}`, token);
  const policy = (supplierId, overpaymentPolicy, graceDays = 7) =>
    api('PUT', `/api/finance/sponsors/${supplierId}/settings`, acc, { graceDays, overpaymentPolicy }, [204]);

  await s.proof(1, 'Schedule table (D-FIN-15), hand-calculated: monthly from 31 Jan, yearly from 29 Feb, quarterly across a year, custom 10 days, weekly', async () => {
    const cases = [
      // Monthly from 31 Jan 2026: each start from the anchor, clamped to the month end (28 Feb, 30 Apr), back to 31 when the month has it.
      ['monthly 31 Jan', { amount: 100, preset: 'Monthly', start: '2026-01-31', end: '2026-05-31' }, [
        '2026-01-31..2026-02-27 due 2026-01-31 100.00', '2026-02-28..2026-03-30 due 2026-02-28 100.00', '2026-03-31..2026-04-29 due 2026-03-31 100.00',
        '2026-04-30..2026-05-30 due 2026-04-30 100.00', '2026-05-31..2026-05-31 due 2026-05-31 100.00']],
      // Yearly from 29 Feb 2024: 28 Feb in common years, 29 Feb again in 2028; the last period is cut at the end date 1 Mar 2029.
      ['yearly 29 Feb', { amount: 1200, preset: 'Yearly', start: '2024-02-29', end: '2029-03-01' }, [
        '2024-02-29..2025-02-27 due 2024-02-29 1200.00', '2025-02-28..2026-02-27 due 2025-02-28 1200.00', '2026-02-28..2027-02-27 due 2026-02-28 1200.00',
        '2027-02-28..2028-02-28 due 2027-02-28 1200.00', '2028-02-29..2029-02-27 due 2028-02-29 1200.00', '2029-02-28..2029-03-01 due 2029-02-28 1200.00']],
      // Quarterly (Month×3) from 15 Nov 2025, across the year: 15 Feb, 15 May; 15 Aug is after the end date 14 Aug → 3 periods.
      ['quarterly across a year', { amount: 300, preset: 'Quarterly', start: '2025-11-15', end: '2026-08-14' }, [
        '2025-11-15..2026-02-14 due 2025-11-15 300.00', '2026-02-15..2026-05-14 due 2026-02-15 300.00', '2026-05-15..2026-08-14 due 2026-05-15 300.00']],
      // Custom Day×10 from 1 Mar 2026 to 31 Mar: 1, 11, 21, 31 Mar - the last period is the single day 31 Mar.
      ['custom 10 days', { amount: 25, preset: 'Custom', unit: 'Day', count: 10, start: '2026-03-01', end: '2026-03-31' }, [
        '2026-03-01..2026-03-10 due 2026-03-01 25.00', '2026-03-11..2026-03-20 due 2026-03-11 25.00', '2026-03-21..2026-03-30 due 2026-03-21 25.00',
        '2026-03-31..2026-03-31 due 2026-03-31 25.00']],
      // Weekly from Monday 7 Sep 2026 to 30 Sep: 7, 14, 21, 28 Sep - the last cut at 30 Sep.
      ['weekly', { amount: 40, preset: 'Weekly', start: '2026-09-07', end: '2026-09-30' }, [
        '2026-09-07..2026-09-13 due 2026-09-07 40.00', '2026-09-14..2026-09-20 due 2026-09-14 40.00', '2026-09-21..2026-09-27 due 2026-09-21 40.00',
        '2026-09-28..2026-09-30 due 2026-09-28 40.00']],
    ];
    for (const [name, opts, expected] of cases) {
      const id = await sponsorship(opts);
      const got = schedule(id);
      log(`fin5 1: ${name}:\n    ${got.replace(/\n/g, '\n    ')}`);
      eq(got, expected.join('\n'), name);
    }
    const d = await detail(await sponsorship({ amount: 10, preset: 'Monthly', start: '2026-01-31', end: '2026-02-01' }));
    ok(/^SPN_\d{6}$/.test(d.number) && d.status === 'Active' && d.installments.length === 1, 'SPN_, Active, 1 installment (28 Feb is after the end date, 1 Feb)');
  });

  await s.proof(2, 'A vendor as sponsor 409 Sponsorship.SponsorNotDonor; an inactive beneficiary 409 at create and at activate', async () => {
    await expectError('POST', '/api/finance/sponsorships', acc, body({ sponsor: f.ids.vendor }), 409, 'Sponsorship.SponsorNotDonor');
    const b = (await api('POST', '/api/beneficiaries', admin, { fullNameAr: `KPROOF-مستفيد كفالة ${f.tag}`, socialStatusId: sql1('select "Id" from ben."SocialStatuses" where "IsActive" limit 1'), caseTypeId: sql1('select "Id" from ben."CaseTypes" where "IsActive" limit 1') })).id;
    const draft = await create(acc, { beneficiary: b, start: today(), end: dayOffset(60) });
    await api('PUT', `/api/beneficiaries/${b}/active`, admin, { isActive: false }, [204]);
    await expectError('POST', '/api/finance/sponsorships', acc, body({ beneficiary: b }), 409, 'Sponsorship.BeneficiaryInactive');
    await expectError('POST', `/api/finance/sponsorships/${draft}/activate`, acc, undefined, 409, 'Sponsorship.BeneficiaryInactive');
    eq(sql1(`select "Status" from fin."Sponsorships" where "Id" = '${draft}'`), '1', 'still a draft');
  });

  await s.proof(3, 'A partial payment: PendingApproval income; approved → the first installment PartiallyPaid, nothing else touched', async () => {
    const id = await sponsorship({ amount: 100, start: today(), end: dayOffset(95) });
    const p = await pay(id, 60);
    const t = await api('GET', `/api/finance/transactions/${p}`, acc);
    ok(t.status === 'PendingApproval' && t.sponsorshipId === id && t.sourceSupplierId === f.ids.donor && t.type === 'Income', 'a pending sponsorship income');
    eq(paid(id), '0.00,0.00,0.00,0.00', 'nothing allocated before approval');
    await approve(fm, p);
    eq(paid(id), '60.00,0.00,0.00,0.00', 'FIFO: the first installment');
    const d = await detail(id);
    eq(d.installments[0].paymentStatus, 'PartiallyPaid', 'derived status');
    eq(d.totals.received, 60, 'received');
    eq(d.totals.remaining, 340, 'remaining 400 − 60');
    eq(d.payments[0].allocatedToInstallments, 60, 'payment allocation');
    assertConsistent('fin5 3');
  });

  await s.proof(4, 'A rejected payment leaves the installments unpaid; a reversed payment gives its PaidAmount back', async () => {
    const id = await sponsorship({ amount: 100, start: today(), end: dayOffset(40) });
    const rejected = await pay(id, 100);
    await api('POST', `/api/finance/transactions/${rejected}/reject`, fm, { reason: 'KPROOF: wrong sponsor' }, [204]);
    eq(paid(id), '0.00,0.00', 'unpaid after the rejection');
    const p = await pay(id, 150);
    await approve(fm, p);
    eq(paid(id), '100.00,50.00', 'FIFO across two installments');
    const rev = await reverse(acc, p);
    await approve(fm, rev);
    eq(paid(id), '0.00,0.00', 'the reversal took both allocations back');
    eq(sql1(`select count(*) from fin."SponsorshipAllocations" where "TransactionId" = '${p}' and "IsReversed" and "ReversedByTransactionId" = '${rev}'`), '2', 'both rows reversed by it');
    assertConsistent('fin5 4');
  });

  await s.proof(5, 'Reject policy: overpaying 409 at record; a payment recorded under Credit then 409 at approval once the policy is Reject', async () => {
    const id = await sponsorship({ amount: 100, start: today(), end: dayOffset(40) }); // 200 expected, default policy Reject
    await expectError('POST', `/api/finance/sponsorships/${id}/payments`, acc, paymentBody(201), 409, 'Sponsorship.Overpaid');
    const first = await pay(id, 150);
    await expectError('POST', `/api/finance/sponsorships/${id}/payments`, acc, paymentBody(51), 409, 'Sponsorship.Overpaid'); // 200 − 150 pending
    await api('POST', `/api/finance/transactions/${first}/cancel`, acc, { reason: null }, [204]);

    const d3 = await donor('D3');
    await policy(d3, 'Credit');
    const s3 = await sponsorship({ sponsor: d3, amount: 100, start: today(), end: dayOffset(10) }); // one installment
    const big = await pay(s3, 170); // allowed under Credit
    await policy(d3, 'Reject');
    await expectError('POST', `/api/finance/transactions/${big}/approve`, fm, undefined, 409, 'Sponsorship.Overpaid'); // re-checked under the locks
    eq(paid(s3), '0.00', 'nothing allocated');
    await api('POST', `/api/finance/transactions/${big}/reject`, fm, { reason: 'KPROOF: overpaid' }, [204]);
    assertConsistent('fin5 5');
  });

  await s.proof(6, 'Credit policy (O4/R7): the excess is «رصيد دائن»; Amend applies it FIFO; Credit → Reject keeps it; Complete refuses it unless waived', async () => {
    const d2 = await donor('D2');
    await policy(d2, 'Credit');
    const id = await sponsorship({ sponsor: d2, amount: 50, start: today(), end: dayOffset(20) }); // 1 installment of 50
    const p = await pay(id, 130);
    await approve(fm, p);
    eq(paid(id), '50.00', 'installment paid');
    let d = await detail(id);
    eq(d.totals.credit, 80, 'credit 80');
    eq(d.payments[0].credit, 80, 'the payment shows its credit');
    await policy(d2, 'Reject');
    eq((await detail(id)).totals.credit, 80, 'Credit → Reject keeps the existing credit');
    await expectError('POST', `/api/finance/sponsorships/${id}/complete`, acc, { reason: 'KPROOF', waiveRemaining: false }, 409, 'Sponsorship.HasCredit');
    await api('POST', `/api/finance/sponsorships/${id}/amend`, acc, { amount: 50, effectiveDate: today(), endDate: dayOffset(75) }, [204]); // +2 installments
    eq(paid(id), '50.00,50.00,30.00', 'Amend applied the 80 credit FIFO: 50 then 30');
    d = await detail(id);
    eq(d.totals.credit, 0, 'credit used up');
    eq(sql1(`select count(*) from fin."SponsorshipAllocations" where "TransactionId" = '${p}' and not "IsReversed"`), '3', 'the payment\'s live rows: 50 + 50 + 30');
    assertConsistent('fin5 6');
  });

  await s.proof(7, 'Suspend (O6): suspended installments are not expected or overdue; a payment then becomes credit; Resume applies it (R7)', async () => {
    const d4 = await donor('D4');
    await policy(d4, 'Credit');
    const id = await sponsorship({ sponsor: d4, amount: 100, start: dayOffset(-40), end: dayOffset(40) }); // due −40, −10, +20 (3 × 100)
    const before = (await detail(id)).totals;
    await api('POST', `/api/finance/sponsorships/${id}/suspend`, acc, { fromDate: dayOffset(-15) }, [204]); // the −10 and +20 ones
    const during = (await detail(id)).totals;
    log(`fin5 7: expected ${before.expected} → ${during.expected}; overdue ${before.overdueCount} → ${during.overdueCount}`);
    eq(before.expected, 300, 'before: 300');
    eq(during.expected, 100, 'suspended installments are not expected');
    eq(during.remaining, 100, 'nor remaining');
    const p = await pay(id, 150);
    await approve(fm, p);
    eq(paid(id), '100.00,0.00,0.00', 'the open one is paid, the suspended ones are not');
    eq((await detail(id)).totals.credit, 50, 'the rest is credit');
    await api('POST', `/api/finance/sponsorships/${id}/resume`, acc, undefined, [204]);
    eq(paid(id), '100.00,50.00,0.00', 'Resume applied the credit to the reopened installment');
    eq((await detail(id)).totals.credit, 0, 'credit used');
    assertConsistent('fin5 7');
  });

  await s.proof(8, 'Cancel with a payment pending → 409 Sponsorship.HasPendingPayments', async () => {
    const id = await sponsorship({ amount: 100, start: today(), end: dayOffset(40) });
    const p = await pay(id, 20);
    await expectError('POST', `/api/finance/sponsorships/${id}/cancel`, acc, { reason: 'KPROOF' }, 409, 'Sponsorship.HasPendingPayments');
    await api('POST', `/api/finance/transactions/${p}/cancel`, acc, { reason: null }, [204]);
    await api('POST', `/api/finance/sponsorships/${id}/cancel`, acc, { reason: 'KPROOF: sponsor withdrew' }, [204]);
    eq(sql1(`select "Status" from fin."Sponsorships" where "Id" = '${id}'`), '5', 'Cancelled');
  });

  await s.proof(9, 'Overdue only after each sponsor\'s own grace days (two sponsors, 3 and 30 days, both due 10 days ago)', async () => {
    const a = await donor('GA');
    const b = await donor('GB');
    await policy(a, 'Reject', 3);
    await policy(b, 'Reject', 30);
    const sa = await sponsorship({ sponsor: a, amount: 70, start: dayOffset(-10), end: dayOffset(10) });
    const sb = await sponsorship({ sponsor: b, amount: 70, start: dayOffset(-10), end: dayOffset(10) });
    const da = await detail(sa);
    const db = await detail(sb);
    log(`fin5 9: grace 3 → overdue ${da.installments[0].isOverdue} (${da.totals.overdueCount}); grace 30 → overdue ${db.installments[0].isOverdue} (${db.totals.overdueCount})`);
    ok(da.installments[0].isOverdue && da.totals.overdueCount === 1 && da.graceDays === 3, 'due −10, grace 3 → overdue');
    ok(!db.installments[0].isOverdue && db.totals.overdueCount === 0 && db.graceDays === 30, 'due −10, grace 30 → not overdue');
    const settings = await api('GET', `/api/finance/sponsors/${a}/settings`, acc);
    ok(settings.graceDays === 3 && !settings.isDefault, 'the sponsor\'s own settings');
    const overdueOnly = await api('GET', `/api/finance/sponsorships?overdueOnly=true&sponsorId=${a}`, acc);
    eq(overdueOnly.totalCount, 1, 'overdue filter');
  });

  await s.proof(10, 'R7 race: two payments of remaining ÷ 2 approved concurrently → both 200, no lost update', async () => {
    const id = await sponsorship({ amount: 100, start: today(), end: dayOffset(40) }); // 200
    const p1 = await pay(id, 100);
    const p2 = await pay(id, 100); // 100 ≤ 200 − 100 pending
    const [r1, r2] = await concurrently(
      () => request('POST', `/api/finance/transactions/${p1}/approve`, { token: fm }),
      () => request('POST', `/api/finance/transactions/${p2}/approve`, { token: fm }));
    log(`fin5 10: ${r1.status} ${r1.data?.title ?? ''} / ${r2.status} ${r2.data?.title ?? ''}; paid ${paid(id)}`);
    eq(`${r1.status},${r2.status}`, '200,200', 'both 200');
    eq(paid(id), '100.00,100.00', 'no lost update: both installments paid');
    assertConsistent('fin5 10');
  });

  await s.proof(11, 'S2 race: approving payment Y while approving the reversal of payment X (same sponsorship, same account) → both 200, zero 40P01', async () => {
    const before = apiLogCount('40P01');
    const id = await sponsorship({ amount: 100, start: today(), end: dayOffset(70) }); // 3 × 100
    const x = await pay(id, 100);
    await approve(fm, x);
    const revX = await reverse(acc, x);
    const y = await pay(id, 100);
    const [ry, rr] = await concurrently(
      () => request('POST', `/api/finance/transactions/${y}/approve`, { token: fm }),
      () => request('POST', `/api/finance/transactions/${revX}/approve`, { token: fm }));
    const after = apiLogCount('40P01');
    log(`fin5 11: Y ${ry.status} ${ry.data?.title ?? ''}; REV(X) ${rr.status} ${rr.data?.title ?? ''}; paid ${paid(id)}; 40P01 ${before} → ${after}`);
    eq(`${ry.status},${rr.status}`, '200,200', 'both 200');
    eq(after - before, 0, 'no deadlock');
    eq(sql1(`select sum("PaidAmount") from fin."SponsorshipInstallments" where "SponsorshipId" = '${id}'`), '100.00', 'exactly Y remains allocated');
    assertConsistent('fin5 11');
  });

  await s.proof(12, 'Scope and history: the kitchen-only accountant 404 on a General sponsorship; the beneficiary and sponsor histories list it', async () => {
    const id = await sponsorship({ amount: 30, start: today(), end: dayOffset(10) });
    await expectError('GET', `/api/finance/sponsorships/${id}`, kacc, undefined, 404, 'Sponsorship.NotFound');
    await expectError('POST', `/api/finance/sponsorships/${id}/payments`, kacc, paymentBody(1), 404, 'Sponsorship.NotFound');
    ok((await api('GET', `/api/finance/beneficiaries/${f.ids.beneficiary}/sponsorships`, acc)).some((x) => x.id === id), 'beneficiary history');
    ok((await api('GET', `/api/finance/sponsors/${f.ids.donor}/sponsorships`, acc)).some((x) => x.id === id), 'sponsor history');
    eq((await api('GET', `/api/finance/beneficiaries/${f.ids.beneficiary}/sponsorships`, kacc)).length, 0, 'nothing for the kitchen accountant');
  });

  return s.results;

  function body({ sponsor = f.ids.donor, beneficiary = f.ids.beneficiary } = {}) {
    return { sponsorSupplierId: sponsor, beneficiaryId: beneficiary, fundId: null, categoryId: null, amount: 10, preset: 'Monthly',
      intervalUnit: null, intervalCount: null, startDate: today(), endDate: dayOffset(30), purpose: null, notes: null };
  }

  function paymentBody(amount) {
    return { amount, date: today(), accountId: cash, paymentMethod: null, reference: null, notes: null };
  }
}
