// FINANCE FIN-FIX-1 (FINANCE-IMPLEMENTATION-REVIEW.md C1-C7, plus the plan review's C1b): suspend and cancel move a
// partly-paid installment too, and a later payment reversal parks what it un-pays (C1/C1b); sponsor settings are
// fund-scoped (C2); cancelling a transfer needs both funds (C3); the receipt-cancel review reason appends (C4); a
// negative reconciliation adjustment on a short account and an adjustment's reversal (C5); a reversal is re-dated at
// approval (C6). Non-admin users: kproof.accountant (records, manages), kproof.financemanager (approves),
// kproof.kitchenaccountant (Kitchen fund only; given Transactions.Approve here, as in fin4). Every money proof ends with
// fin_balance_check.sql AND fin_sponsorship_check.sql.
import { api, dayOffset, eq, log, ok, request, sql, sql1, suite, today, userToken, waitFor } from './lib.mjs';
import {
  approve, assertConsistent, balanceOf, categoryId, createAccount, expectError, expense, financeFixture, FUND, grantPermission, income,
  reverse, submit,
} from './finlib.mjs';

export default async function fin9(f) {
  const s = suite('fin9');
  const { admin } = f.tokens;
  const fin = await financeFixture(f, { scoped: true });
  const acc = fin.tokens.accountant;
  const fm = fin.tokens.financemanager;
  const GEN = FUND.general();
  const KIT = FUND.kitchen();
  let n = 0;

  // ---------------- sponsorship helpers (fin5's shapes) ----------------
  const cash = await createAccount(fm, { nameAr: `KPROOF-F9 خزينة ${f.tag}`, fundId: GEN, opening: 0 });
  const donor = async (label) => (await api('POST', '/api/suppliers', admin, {
    nameAr: `KPROOF-كافل ${label} ${f.tag}`, supplierType: 'DonorIndividual', phone: null, email: null, address: null,
    contactPerson: null, taxNumber: null, notes: 'KPROOF finance' })).id;
  const create = async (token, { sponsor, fundId = null, amount = 1000, start, end }) =>
    (await api('POST', '/api/finance/sponsorships', token, {
      sponsorSupplierId: sponsor, beneficiaryId: f.ids.beneficiary, fundId, categoryId: null, amount, preset: 'Monthly', intervalUnit: null,
      intervalCount: null, startDate: start, endDate: end, purpose: `KPROOF F9 ${f.tag}-${++n}`, notes: null }, [201])).id;
  const sponsorship = async (opts) => {
    const id = await create(acc, opts);
    await api('POST', `/api/finance/sponsorships/${id}/activate`, acc, undefined, [204]);
    return id;
  };
  const inst = (id) => sql(`select string_agg("State" || ':' || "PaidAmount", ',' order by "SeqNo") from fin."SponsorshipInstallments" where "SponsorshipId" = '${id}'`);
  const startOf = (id, seq) => sql1(`select "PeriodStart" from fin."SponsorshipInstallments" where "SponsorshipId" = '${id}' and "SeqNo" = ${seq}`);
  const totals = async (id) => (await api('GET', `/api/finance/sponsorships/${id}`, acc)).totals;
  const pay = async (id, amount) => {
    const p = (await api('POST', `/api/finance/sponsorships/${id}/payments`, acc,
      { amount, date: today(), accountId: cash, paymentMethod: null, reference: null, notes: null }, [201])).id;
    await approve(fm, p);
    return p;
  };
  const graceZero = (supplierId) => api('PUT', `/api/finance/sponsors/${supplierId}/settings`, acc, { graceDays: 0 }, [204]);
  const show = (label, t) => log(`  ${label}: expected ${t.expected}, received ${t.received}, remaining ${t.remaining}, overdue ${t.overdue} (${t.overdueCount})`);

  // State: 1 Open, 2 Suspended, 3 Cancelled.
  await s.proof(1, 'C1 Suspend: a partly-paid installment due after the date is Suspended (keeps its 500), not overdue, not remaining; Resume re-opens it', async () => {
    const d = await donor('F9-1');
    await graceZero(d);
    const id = await sponsorship({ sponsor: d, start: dayOffset(-50), end: dayOffset(30) }); // dues ≈ −50, −20, +10
    await pay(id, 1500);
    eq(inst(id), '1:1000.00,1:500.00,1:0.00', 'FIFO: month 1 paid, month 2 has 500');
    const before = await totals(id);
    show('before suspend', before);
    ok(before.overdue === 500 && before.overdueCount === 1, 'month 2 (partly paid, past due) is overdue');
    const from = startOf(id, 2);
    await api('POST', `/api/finance/sponsorships/${id}/suspend`, acc, { fromDate: from }, [204]);
    log(`  POST /suspend { fromDate: ${from} } -> 204; installments ${inst(id)}`);
    eq(inst(id), '1:1000.00,2:500.00,2:0.00', 'month 2 Suspended keeping its 500, month 3 Suspended');
    const during = await totals(id);
    show('suspended', during);
    eq(during.overdue, 0, 'nothing overdue');
    eq(during.remaining, 0, 'the unpaid 500 is not remaining');
    eq(during.received, 1500, 'the 500 still counts as received');
    await api('POST', `/api/finance/sponsorships/${id}/resume`, acc, undefined, [204]);
    eq(inst(id), '1:1000.00,1:500.00,1:0.00', 'Resume: month 2 Open again with 500 paid');
    const after = await totals(id);
    show('resumed', after);
    eq(after.overdue, 500, 'overdue again');
    assertConsistent('fin9 1');
  });

  await s.proof(2, 'C1 Cancel: the partly-paid future installment is Cancelled keeping its 500, the fully paid one stays Open; C1b: reversing the payment afterwards cancels both', async () => {
    const d = await donor('F9-2');
    // BS-A5: a payment no longer pays a period that hasn't started, so a partly paid FUTURE installment exists only in
    // pre-BS-A5 data. Pay two started periods, then move the whole schedule 41 days forward (dues +1, ≈ +31) to recreate it.
    const id = await sponsorship({ sponsor: d, start: dayOffset(-40), end: dayOffset(5) }); // dues −40, ≈ −10
    const p = await pay(id, 1500);
    eq(inst(id), '1:1000.00,1:500.00', 'FIFO');
    sql(`update fin."Sponsorships" set "StartDate" = "StartDate" + 41, "EndDate" = "EndDate" + 41 where "Id" = '${id}';
      update fin."SponsorshipInstallments" set "PeriodStart" = "PeriodStart" + 41, "PeriodEnd" = "PeriodEnd" + 41, "DueDate" = "DueDate" + 41
      where "SponsorshipId" = '${id}'`);
    await api('POST', `/api/finance/sponsorships/${id}/cancel`, acc, { reason: 'KPROOF F9: الكافل انسحب' }, [204]);
    log(`  POST /cancel -> 204; installments ${inst(id)}`);
    eq(inst(id), '1:1000.00,3:500.00', 'month 1 (fully paid) Open, month 2 Cancelled keeping its 500');
    const t = await totals(id);
    show('cancelled', t);
    eq(t.remaining, 0, 'remaining 0');
    eq(t.received, 1500, 'received 1500');
    const rev = await reverse(acc, p);
    await approve(fm, rev);
    log(`  payment reversed -> installments ${inst(id)}`);
    eq(inst(id), '3:0.00,3:0.00', 'C1b: the un-paid month 1 is Cancelled too');
    const t2 = await totals(id);
    show('after the reversal', t2);
    ok(t2.remaining === 0 && t2.received === 0, 'remaining 0, received 0');
    assertConsistent('fin9 2');
  });

  await s.proof(3, 'C2 sponsor settings are fund-scoped: the kitchen-only accountant 404 for a sponsor with General sponsorships or none, 200/204 for a Kitchen-only sponsor', async () => {
    const kacc = fin.tokens.kitchenaccountant;
    const dG = await donor('F9-G');
    const dK = await donor('F9-K');
    const dN = await donor('F9-N');
    await create(acc, { sponsor: dG, start: today(), end: dayOffset(20) });
    await create(kacc, { sponsor: dK, fundId: KIT, start: today(), end: dayOffset(20) });
    const body = { graceDays: 5 };
    await expectError('GET', `/api/finance/sponsors/${dG}/settings`, kacc, undefined, 404, 'Sponsorship.NotFound');
    await expectError('PUT', `/api/finance/sponsors/${dG}/settings`, kacc, body, 404, 'Sponsorship.NotFound');
    await expectError('GET', `/api/finance/sponsors/${dN}/settings`, kacc, undefined, 404, 'Sponsorship.NotFound');
    await expectError('PUT', `/api/finance/sponsors/${dN}/settings`, kacc, body, 404, 'Sponsorship.NotFound');
    eq(sql1(`select count(*) from fin."SponsorSettings" where "SupplierId" in ('${dG}', '${dN}')`), '0', 'nothing written for the out-of-scope sponsors');
    const k = await api('GET', `/api/finance/sponsors/${dK}/settings`, kacc, undefined, [200]);
    log(`  GET /sponsors/{Kitchen-only}/settings (kitchen accountant) -> 200 ${JSON.stringify(k)}`);
    await api('PUT', `/api/finance/sponsors/${dK}/settings`, kacc, body, [204]);
    log('  PUT /sponsors/{Kitchen-only}/settings (kitchen accountant) -> 204');
    eq(sql1(`select "GraceDays" from fin."SponsorSettings" where "SupplierId" = '${dK}'`), '5', 'written'); // BS-A5: no policy column
    const nAll = await api('GET', `/api/finance/sponsors/${dN}/settings`, acc, undefined, [200]);
    log(`  GET /sponsors/{no sponsorships}/settings (accountant, AllFunds) -> 200 ${JSON.stringify(nAll)}`);
  });

  await s.proof(4, 'C3 Cancel of a General→Kitchen transfer needs both funds: the kitchen-only approver 404; the creator (AllFunds) 204', async () => {
    await grantPermission(admin, fin.users.kitchenaccountant, 'Finance.Transactions.Approve');
    const kacc = await userToken(admin, fin.users.kitchenaccountant); // N2: the grant reaches the token on the next login
    const g = await createAccount(fm, { nameAr: `KPROOF-F9 عام ${f.tag}-${++n}`, fundId: GEN, opening: 500 });
    const k = await createAccount(fm, { nameAr: `KPROOF-F9 مطبخ ${f.tag}-${++n}`, fundId: KIT });
    const t = (await api('POST', '/api/finance/transfers', fm, { date: today(), amount: 100, fromAccountId: g, toAccountId: k, paymentMethod: null, reference: null, notes: 'KPROOF' })).id;
    await submit(fm, t);
    await expectError('POST', `/api/finance/transactions/${t}/cancel`, kacc, { reason: 'KPROOF' }, 404, 'Finance.TransactionNotFound');
    eq(sql1(`select "Status" from fin."FinancialTransactions" where "Id" = '${t}'`), '2', 'still PendingApproval');
    await api('POST', `/api/finance/transactions/${t}/cancel`, fm, { reason: null }, [204]);
    log('  POST /cancel (creator, AllFunds) -> 204');
    eq(sql1(`select "Status" from fin."FinancialTransactions" where "Id" = '${t}'`), '5', 'Cancelled');
    assertConsistent('fin9 4');
  });

  await s.proof(5, 'C4 receipt cancel on an approved draft appends its reason to «بنود بلا سعر…» (both kept); a replay, and a replay past the inbox, change nothing', async () => {
    const outbox = (receiptId, kind) => sql1(`select id || ' | ' || coalesce(processed_utc::text, 'null') from shared.outbox_messages
      where type like 'Finance.Contracts.Events.VendorReceipt${kind},%' and content->>'receiptId' = '${receiptId}'`);
    const processed = (receiptId, kind) => waitFor(() => { const r = outbox(receiptId, kind); return r && !r.endsWith('null') ? r : null; }, `outbox ${kind} processed`);
    const reasonOf = (id) => sql1(`select "NeedsReview" || ' | ' || coalesce("NeedsReviewReason", '-') || ' | ' || 'xmin ' || xmin::text from fin."FinancialTransactions" where "Id" = '${id}'`);
    const general = await createAccount(fm, { nameAr: `KPROOF-F9 مشتريات ${f.tag}-${++n}`, fundId: GEN, opening: 1000 });
    const p1 = await f.product('F9-a');
    const p2 = await f.product('F9-b');
    const r = await f.receipt(f.ids.main, [[p1, 2, 10], [p2, 3]]);
    await processed(r, 'Confirmed');
    const id = await waitFor(() => sql1(`select "Id" from fin."FinancialTransactions" where "SourceReceiptId" = '${r}'`), 'draft');
    const first = reasonOf(id);
    log(`  draft: ${first}`);
    ok(first.startsWith('true | بنود بلا سعر في إيصال الاستلام: 1 |'), 'flagged «بنود بلا سعر…: 1»');
    await api('PUT', `/api/finance/transactions/${id}`, acc, {
      date: today(), amount: 40, accountId: general, categoryId: categoryId('STORE-PURCH'), paymentMethod: null, sourceSupplierId: null, sourceText: null,
      payeeSupplierId: f.ids.vendor, payeeBeneficiaryId: null, payeeText: null, reference: `KPROOF-F9 ${f.tag}`, notes: null, kitchenId: null,
      seasonId: null, fromAccountId: null, toAccountId: null }, [204]);
    await submit(acc, id);
    await approve(fm, id);
    await api('PUT', `/api/inventory/receipts/${r}/cancel`, admin, { reason: `KPROOF F9 ${f.tag}` }, [204]);
    const cancelRow = await processed(r, 'Cancelled');
    const flagged = await waitFor(() => { const x = reasonOf(id); return x.includes('أُلغي إيصال الاستلام') ? x : null; }, 'approved draft flagged');
    log(`  after the receipt cancel: ${flagged}`);
    const reason = flagged.split(' | ')[1];
    eq(reason, 'بنود بلا سعر في إيصال الاستلام: 1؛ أُلغي إيصال الاستلام بعد اعتماد المصروف - راجِع وعكِس إن لزم', 'both reasons, joined with «؛ »');
    const eventId = cancelRow.split(' | ')[0];
    sql(`update shared.outbox_messages set processed_utc = null where id = '${eventId}'`);
    await processed(r, 'Cancelled');
    eq(reasonOf(id), flagged, 'replay (inbox-deduped): unchanged');
    log(`  inbox row deleted: ${sql(`delete from shared.inbox_messages where event_id = '${eventId}' returning event_id`)}`);
    sql(`update shared.outbox_messages set processed_utc = null where id = '${eventId}'`);
    await processed(r, 'Cancelled');
    eq(reasonOf(id), flagged, 'replay past the inbox: reason and xmin unchanged (no write at all)');
    log(`  after both replays: ${reasonOf(id)}`);
    assertConsistent('fin9 5');
  });

  // ---------------- reconciliation helpers (fin7's shapes) ----------------
  const R = '/api/finance/reconciliations';
  const box = (opening, date = dayOffset(-10)) => createAccount(fm, { nameAr: `KPROOF-F9 خزينة ${f.tag}-${++n}`, fundId: GEN, opening, date });
  const recon = async (accountId, asOfDate, lines, reason = null) => {
    const id = (await api('POST', R, acc, { accountId, kind: 'CashCount', asOfDate, notes: `KPROOF ${f.tag}` })).id;
    await api('PUT', `${R}/${id}/cash-count`, acc, { lines: lines.map(([denomination, c]) => ({ denomination, count: c })) }, [204]);
    await api('POST', `${R}/${id}/submit`, acc, { reason }, [204]);
    return id;
  };
  const approved = async (fn) => { const id = await fn(); await submit(acc, id); await approve(fm, id); return id; };
  const ledgerDates = (transactionId) => sql1(`select string_agg(distinct "Date"::text, ',') from fin."MoneyLedger" where "TransactionId" = '${transactionId}'`);
  const dateOf = (id) => sql1(`select "Date" from fin."FinancialTransactions" where "Id" = '${id}'`);

  await s.proof(6, 'C5(a) a cash count below system, the account drained after submit: approve 409 InsufficientBalance, still PendingApproval, no adjustment saved', async () => {
    const b = await box(0);
    const i480 = await approved(() => income(acc, { accountId: b, amount: 480, date: dayOffset(-5) }));
    await approved(() => income(acc, { accountId: b, amount: 20, date: dayOffset(-5) }));
    eq(balanceOf(b), 500, 'balance 500');
    const r = await recon(b, dayOffset(-1), [[200, 2], [50, 1]], 'KPROOF F9: نقص خمسين');
    log(`  cash count 450 as of ${dayOffset(-1)} submitted (difference −50)`);
    const rev = await reverse(acc, i480);
    await approve(fm, rev);
    eq(balanceOf(b), 20, 'drained to 20 (< 50) by the reversal, dated today - outside the snapshot');
    await expectError('POST', `${R}/${r}/approve`, fm, undefined, 409, 'Finance.InsufficientBalance');
    const row = sql1(`select "Status" || ' | adjustment ' || coalesce("AdjustmentTransactionId"::text, 'null') from fin."Reconciliations" where "Id" = '${r}'`);
    log(`  reconciliation: ${row}`);
    eq(row, '2 | adjustment null', 'still PendingApproval, no adjustment id');
    eq(sql1(`select count(*) from fin."FinancialTransactions" where "AccountId" = '${b}' and "Type" = 4`), '0', 'no ADJ_ document saved');
    eq(balanceOf(b), 20, 'balance untouched');
    assertConsistent('fin9 6');
  });

  await s.proof(7, 'C5(b) a negative adjustment\'s reversal is dated today and approves; the period stays locked (a new document dated ≤ as-of still 409)', async () => {
    const b = await box(500);
    const r = await recon(b, dayOffset(-1), [[200, 2], [50, 1], [20, 1], [10, 1]], 'KPROOF F9: نقص عشرين');
    const a = await api('POST', `${R}/${r}/approve`, fm, undefined, [200]);
    const adj = a.adjustmentTransactionId;
    log(`  approve -> ${JSON.stringify(a)}; adjustment dated ${dateOf(adj)}`);
    eq(balanceOf(b), 480, 'balance = counted');
    const rev = await reverse(acc, adj);
    await approve(fm, rev);
    log(`  reversal ${sql1(`select "Number" from fin."FinancialTransactions" where "Id" = '${rev}'`)} dated ${dateOf(rev)}, ledger dated ${ledgerDates(rev)}`);
    eq(dateOf(rev), today(), 'the reversal is dated today');
    eq(ledgerDates(rev), today(), 'its ledger rows are dated today');
    eq(balanceOf(b), 500, 'the adjustment reversed');
    const late = await expense(acc, { accountId: b, amount: 10, date: dayOffset(-2) });
    await submit(acc, late);
    await expectError('POST', `/api/finance/transactions/${late}/approve`, fm, undefined, 409, 'Finance.PeriodReconciled');
    await api('POST', `/api/finance/transactions/${late}/cancel`, acc, { reason: null }, [204]);
    assertConsistent('fin9 7');
  });

  await s.proof(8, 'C6 a reversal created before a reconciliation is re-dated to today at approval (200); an as-of-today reconciliation still blocks one (409)', async () => {
    const b = await box(500);
    const inc = await approved(() => income(acc, { accountId: b, amount: 100, date: dayOffset(-5) }));
    const rev = await reverse(acc, inc);
    sql(`update fin."FinancialTransactions" set "Date" = '${dayOffset(-2)}' where "Id" = '${rev}'`); // as if created two days ago
    log(`  reversal back-dated to ${dateOf(rev)} (simulates creation two days ago)`);
    const r = await recon(b, dayOffset(-1), [[200, 3]]);
    await api('POST', `${R}/${r}/approve`, fm, undefined, [200]);
    log(`  cash count 600 as of ${dayOffset(-1)} approved (difference 0)`);
    await approve(fm, rev);
    log(`  approve reversal -> 200; dated ${dateOf(rev)}, ledger dated ${ledgerDates(rev)}`);
    eq(dateOf(rev), today(), 're-dated to today');
    eq(ledgerDates(rev), today(), 'ledger rows dated today');
    eq(balanceOf(b), 500, 'reversed');
    // The documented limit: an as-of-TODAY reconciliation locks today too.
    const inc50 = await approved(() => income(acc, { accountId: b, amount: 50, date: today() }));
    const r2 = await recon(b, today(), [[200, 2], [100, 1], [50, 1]]);
    await api('POST', `${R}/${r2}/approve`, fm, undefined, [200]);
    const rev2 = await reverse(acc, inc50);
    await expectError('POST', `/api/finance/transactions/${rev2}/approve`, fm, undefined, 409, 'Finance.PeriodReconciled');
    await api('POST', `/api/finance/transactions/${rev2}/cancel`, acc, { reason: null }, [204]);
    assertConsistent('fin9 8');
  });

  await s.proof(9, 'C1b Suspend then reverse: fully paid months stay Open on Suspend; reversing the payment suspends months 2-3 (overdue 1000, not 2000)', async () => {
    const d = await donor('F9-9');
    await graceZero(d);
    const id = await sponsorship({ sponsor: d, start: dayOffset(-80), end: dayOffset(5) }); // dues −80, ≈ −50, ≈ −20: all started (BS-A5); the end is still ahead, so no auto-complete
    const p = await pay(id, 3000);
    eq(inst(id), '1:1000.00,1:1000.00,1:1000.00', 'all three paid');
    await api('POST', `/api/finance/sponsorships/${id}/suspend`, acc, { fromDate: startOf(id, 2) }, [204]);
    eq(inst(id), '1:1000.00,1:1000.00,1:1000.00', 'fully paid installments stay Open');
    const rev = await reverse(acc, p);
    await approve(fm, rev);
    log(`  payment reversed -> installments ${inst(id)}`);
    eq(inst(id), '1:0.00,2:0.00,2:0.00', 'month 1 Open (due before the date), months 2-3 Suspended');
    const t = await totals(id);
    show('after the reversal', t);
    eq(t.overdue, 1000, 'only month 1 is overdue');
    assertConsistent('fin9 9');
  });

  return s.results;
}
