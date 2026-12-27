// FINANCE F6 (docs/FINANCE-EXEC-PLAN.md §6): the vendor-receipt integration (O5, D-FIN-20, R8, R9). The full chain for a
// kitchen store (the kitchen's fund, «مشتريات المطبخ») and a main warehouse (the store's fund, «مشتريات المخزن»; the category follows the
// warehouse and the order, not the fund - cat1): confirm →
// shared.outbox_messages → processed_utc → shared.inbox_messages → the Draft with SourceReceiptId. The replay (a reset outbox
// row, then also the inbox row deleted) gives no second draft; a donor receipt raises nothing; an unvalued receipt gives a
// Draft at 0 «بلا سعر» that submit refuses until an amount is set; a receipt cancel cancels the draft (history «أُلغي إيصال
// الاستلام», by the system) or flags an approved one NeedsReview. Plus the kitchen dimension on user documents and the lookups.
// Non-admin users: kproof.accountant, kproof.financemanager, kproof.cook. The Inventory before/after diff is a separate
// capture (PROGRESS F6), not a suite proof.
import { api, dayOffset, eq, log, ok, request, sql, sql1, suite, today, waitFor } from './lib.mjs';
import { approve, assertConsistent, categoryId, createAccount, expectError, expense, financeFixture, FUND, submit, fundOf, moduleFund } from './finlib.mjs';

export default async function fin6(f) {
  const s = suite('fin6');
  const { admin } = f.tokens;
  const fin = await financeFixture(f, { scoped: true });
  const acc = fin.tokens.accountant;
  const fm = fin.tokens.financemanager;
  const GEN = FUND.general();
  const KIT = FUND.kitchen();
  const cash = await createAccount(fm, { nameAr: `KPROOF-F6 خزينة ${f.tag}`, fundId: GEN, opening: 1000 });
  const kitchenCash = await createAccount(fm, { nameAr: `KPROOF-F6 خزينة المطبخ ${f.tag}`, fundId: KIT, opening: 1000 });

  const outbox = (receiptId, kind = 'Confirmed') => sql1(`select id || ' | ' || coalesce(processed_utc::text, 'null') from shared.outbox_messages
    where type like 'Finance.Contracts.Events.VendorReceipt${kind},%' and content->>'receiptId' = '${receiptId}'`);
  const outboxCount = (receiptId) => Number(sql1(`select count(*) from shared.outbox_messages
    where type like 'Finance.Contracts.Events.VendorReceipt%' and content->>'receiptId' = '${receiptId}'`));
  const processed = async (receiptId, kind = 'Confirmed') =>
    waitFor(() => { const r = outbox(receiptId, kind); return r && !r.endsWith('null') ? r : null; }, `outbox ${kind} processed`);
  const draftOf = (receiptId) => sql1(`select "Id" from fin."FinancialTransactions" where "SourceReceiptId" = '${receiptId}'`);
  const draftRow = (receiptId) => sql1(`select t."Number" || ' | ' || t."Status" || ' | ' || t."Amount" || ' | fund ' || t."FundKind" || ' | ' || c."Code"
    || ' | kitchen ' || coalesce(t."KitchenId"::text, '-') || ' | season ' || coalesce(t."SeasonId"::text, '-') || ' | review ' || t."NeedsReview"
    || ' ' || coalesce(t."NeedsReviewReason", '-') || ' | ref ' || t."Reference" || ' | system ' || t."IsSystemGenerated"
    from fin."FinancialTransactions" t left join fin."TransactionCategories" c on c."Id" = t."CategoryId" where t."SourceReceiptId" = '${receiptId}'`);
  const draftCount = (receiptId) => Number(sql1(`select count(*) from fin."FinancialTransactions" where "SourceReceiptId" = '${receiptId}'`));
  const cancelReceipt = (receiptId) => api('POST', `/api/inventory/stock-entries/${receiptId}/cancel`, admin, { reason: `KPROOF F6 ${f.tag}` }, [204]);
  const status = (id) => Number(sql1(`select "Status" from fin."FinancialTransactions" where "Id" = '${id}'`));
  const update = (token, id, body, expected = [204]) => api('PUT', `/api/finance/transactions/${id}`, token, {
    date: today(), paymentMethod: null, sourceSupplierId: null, sourceText: null, payeeSupplierId: f.ids.vendor, payeeFamilyId: null,
    payeeText: null, reference: `KPROOF-F6 ${f.tag}`, notes: null, kitchenId: null, seasonId: null, fromAccountId: null, toAccountId: null, ...body }, expected);

  let kitchenReceipt;
  await s.proof(1, 'Kitchen store: vendor receipt confirm → outbox → processed → inbox → Kitchen-fund Draft «مشتريات المطبخ» with kitchen + season', async () => {
    const p1 = await f.product('F6-a');
    const p2 = await f.product('F6-b');
    kitchenReceipt = await f.storeReceipt([[p1, 10, 5.5], [p2, 2, 3]]);
    const row = await processed(kitchenReceipt);
    const eventId = row.split(' | ')[0];
    log(`  outbox ${row}`);
    const inbox = await waitFor(() => sql1(`select handler_name from shared.inbox_messages where event_id = '${eventId}'`), 'inbox row');
    log(`  inbox ${eventId} ${inbox}`);
    eq(inbox, 'Finance.Infrastructure.IntegrationEvents.VendorReceiptConfirmedHandler', 'inbox handler');
    const d = await waitFor(() => draftRow(kitchenReceipt), 'draft');
    log(`  draft ${d}`);
    ok(d.includes(' | 1 | 61.00 | fund 2 | KITCHEN-PURCH'), 'Draft, 10×5.5 + 2×3 = 61.00, Kitchen fund, KITCHEN-PURCH');
    ok(d.includes(`kitchen ${f.ids.kitchen}`) && d.includes(`season ${f.ids.season}`), 'the store\'s kitchen and its Active season');
    ok(d.includes('review false') && d.includes('system true'), 'no review needed, system-generated');
  });

  let mainReceipt;
  await s.proof(2, 'Main warehouse: vendor receipt → a Draft of the fund that serves the store «مشتريات المخزن», no kitchen dimension', async () => {
    const p = await f.product('F6-c');
    mainReceipt = await f.receipt(f.ids.main, [[p, 4, 12.25]]);
    await processed(mainReceipt);
    const d = await waitFor(() => draftRow(mainReceipt), 'draft');
    log(`  draft ${d}`);
    ok(d.includes(` | 1 | 49.00 | fund ${sql1(`select "Kind" from fin."Funds" where "Id" = '${moduleFund('Inventory')}'`)} | STORE-PURCH | kitchen - | season -`), 'the store\'s fund, STORE-PURCH, 4×12.25 = 49.00, no kitchen/season');
  });

  await s.proof(3, 'Replay: processed_utc reset gives no second draft; reset again with the inbox row deleted gives none either (SourceReceiptId check)', async () => {
    const id = outbox(mainReceipt).split(' | ')[0];
    sql(`update shared.outbox_messages set processed_utc = null where id = '${id}'`);
    await processed(mainReceipt);
    eq(draftCount(mainReceipt), 1, 'drafts after the inbox-deduped replay');
    const del = sql(`delete from shared.inbox_messages where event_id = '${id}' returning event_id`);
    log(`  inbox row deleted: ${del}`);
    sql(`update shared.outbox_messages set processed_utc = null where id = '${id}'`);
    await processed(mainReceipt);
    eq(draftCount(mainReceipt), 1, 'drafts after the replay past the inbox');
    log(`  ${sql1(`select count(*) || ' inbox row(s) again' from shared.inbox_messages where event_id = '${id}'`)}, 1 draft`);
  });

  await s.proof(4, 'A donor receipt raises no VendorReceipt event and records nothing', async () => {
    const p = await f.product('F6-d');
    const r = await f.receipt(f.ids.main, [[p, 3, 10]], { supplierId: f.ids.donor });
    eq(outboxCount(r), 0, 'VendorReceipt outbox rows for a donor receipt');
    eq(draftCount(r), 0, 'finance drafts for a donor receipt');
  });

  await s.proof(5, 'Unvalued receipt → Draft at 0 «بلا سعر» (NeedsReview); submit 409 AmountRequired until an amount is set; then submit and approve', async () => {
    const p = await f.product('F6-e');
    const r = await f.receipt(f.ids.main, [[p, 7]]);
    await processed(r);
    const d = await waitFor(() => draftRow(r), 'draft');
    log(`  draft ${d}`);
    ok(d.includes(' | 1 | 0.00 | fund 1 | STORE-PURCH') && d.includes('review true بلا سعر'), 'Draft at 0, flagged «بلا سعر»');
    const id = draftOf(r);
    await expectError('POST', `/api/finance/transactions/${id}/submit`, acc, undefined, 409, 'Finance.AmountRequired');
    await update(acc, id, { amount: 70, accountId: cash, categoryId: categoryId('STORE-PURCH') });
    await submit(acc, id);
    await approve(fm, id);
    eq(status(id), 3, 'Approved');
    log(`  ${sql1(`select "Balance" from fin."FinancialAccounts" where "Id" = '${cash}'`)} = 1000 - 70`);
    eq(Number(sql1(`select "Balance" from fin."FinancialAccounts" where "Id" = '${cash}'`)), 930, 'cash balance');
    assertConsistent('after the unvalued draft');
  });

  await s.proof(6, 'Receipt cancel: Draft → Cancelled by the system «أُلغي إيصال الاستلام»; PendingApproval → Cancelled; Approved → NeedsReview, money untouched', async () => {
    const history = (id) => sql1(`select coalesce("EmployeeId"::text, 'system') || ' | ' || "ToStatus" || ' | ' || coalesce("Reason", '-')
      from fin."TransactionStatusHistory" where "TransactionId" = '${id}' order by "AtUtc" desc limit 1`);
    // Draft
    const d1 = draftOf(mainReceipt);
    await cancelReceipt(mainReceipt);
    await processed(mainReceipt, 'Cancelled');
    await waitFor(() => status(d1) === 5, 'draft cancelled');
    log(`  draft history: ${history(d1)}`);
    eq(history(d1), 'system | 5 | أُلغي إيصال الاستلام', 'history row');
    const h = await api('GET', `/api/finance/transactions/${d1}/history`, acc);
    ok(h.some((x) => x.toStatus === 'Cancelled' && x.reason === 'أُلغي إيصال الاستلام' && x.employeeId === null), 'history endpoint shows the system cancel');
    // PendingApproval
    const p = await f.product('F6-f');
    const r2 = await f.receipt(f.ids.main, [[p, 2, 10]]);
    await processed(r2);
    const d2 = await waitFor(() => draftOf(r2), 'draft 2');
    await update(acc, d2, { amount: 20, accountId: cash, categoryId: categoryId('STORE-PURCH') });
    await submit(acc, d2);
    await cancelReceipt(r2);
    await processed(r2, 'Cancelled');
    await waitFor(() => status(d2) === 5, 'pending draft cancelled');
    log(`  pending history: ${history(d2)}`);
    // Approved
    const p3 = await f.product('F6-g');
    const r3 = await f.receipt(f.ids.main, [[p3, 1, 15]]);
    await processed(r3);
    const d3 = await waitFor(() => draftOf(r3), 'draft 3');
    await update(acc, d3, { amount: 15, accountId: cash, categoryId: categoryId('STORE-PURCH') });
    await submit(acc, d3);
    await approve(fm, d3);
    const before = sql1(`select "Balance" from fin."FinancialAccounts" where "Id" = '${cash}'`);
    await cancelReceipt(r3);
    await processed(r3, 'Cancelled');
    const flagged = await waitFor(() => sql1(`select "Status" || ' | ' || "NeedsReview" || ' | ' || "NeedsReviewReason" from fin."FinancialTransactions"
      where "Id" = '${d3}' and "NeedsReview"`), 'approved flagged');
    log(`  approved: ${flagged}`);
    ok(flagged.startsWith('3 | true | أُلغي إيصال الاستلام بعد ترحيل الصرف'), 'still Approved, flagged NeedsReview');
    eq(sql1(`select "Balance" from fin."FinancialAccounts" where "Id" = '${cash}'`), before, 'balance untouched');
    assertConsistent('after the cancel paths');
  });

  await s.proof(7, 'Kitchen dimension on user documents: kitchen on a General expense → 400; a season of another kitchen → 409', async () => {
    await expectError('POST', '/api/finance/expenses', acc, {
      date: today(), amount: 5, accountId: cash, fundId: fundOf(cash), categoryId: categoryId('GENERAL-EXP'), paymentMethod: null, payeeSupplierId: null,
      payeeFamilyId: null, payeeText: 'KPROOF', reference: null, notes: null, kitchenId: f.ids.kitchen, seasonId: null }, 400, 'Finance.KitchenOnlyOnKitchenFund');
    const k2 = (await api('POST', '/api/kitchens', admin, { nameAr: `KPROOF-مطبخ آخر ${f.tag}`, location: null })).id;
    const s2 = (await api('POST', '/api/kitchen/seasons', admin, { kitchenId: k2, nameAr: `KPROOF-موسم آخر ${f.tag}`, startDate: today(), endDate: dayOffset(30) })).id;
    await expectError('POST', '/api/finance/expenses', acc, {
      date: today(), amount: 5, accountId: kitchenCash, fundId: fundOf(kitchenCash), categoryId: categoryId('KITCHEN-PURCH'), paymentMethod: null, payeeSupplierId: null,
      payeeFamilyId: null, payeeText: 'KPROOF', reference: null, notes: null, kitchenId: f.ids.kitchen, seasonId: s2 }, 409, 'Finance.SeasonNotOfKitchen');
  });

  await s.proof(8, 'Lookups: /api/suppliers/lookup 200 for the accountant (403 before F6), /api/suppliers still 403; finance beneficiary/kitchen/season pickers 200; cook 403', async () => {
    const vendors = await api('GET', '/api/suppliers/lookup?type=Vendor&activeOnly=true', acc, undefined, [200]);
    ok(Array.isArray(vendors), 'supplier lookup list');
    log(`  GET /api/suppliers/lookup?type=Vendor (accountant) -> 200, ${vendors.length} rows, fields ${Object.keys(vendors[0] ?? {}).join(',')}`);
    const full = await request('GET', '/api/suppliers', { token: acc });
    eq(full.status, 403, 'GET /api/suppliers as the accountant');
    const byId = await api('GET', `/api/suppliers/lookup?ids=${f.ids.vendor}`, fm, undefined, [200]);
    eq(byId.length, 1, 'supplier ids-mode');
    const ben = await api('GET', `/api/finance/lookups/beneficiaries?ids=${f.ids.beneficiary}`, acc, undefined, [200]);
    eq(ben[0]?.id, f.ids.beneficiary, 'beneficiary by id');
    const kit = await api('GET', `/api/finance/lookups/kitchens?search=${encodeURIComponent(f.tag)}`, acc, undefined, [200]);
    ok(kit.some((k) => k.id === f.ids.kitchen), 'kitchen search finds the fixture kitchen');
    const sea = await api('GET', `/api/finance/lookups/seasons?kitchenId=${f.ids.kitchen}`, acc, undefined, [200]);
    ok(sea.length >= 1 && sea.every((x) => x.kitchenId === f.ids.kitchen), 'seasons of one kitchen');
    log(`  finance lookups: beneficiaries 1, kitchens ${kit.length}, seasons ${sea.length}`);
    const cook = await request('GET', '/api/finance/lookups/kitchens', { token: f.tokens.cook });
    eq(cook.status, 403, 'cook on the finance kitchen picker');
  });

  await s.proof(9, 'Kitchen store receipt cancel after the kitchen draft: Draft cancelled; both SQL checks 0 rows', async () => {
    const d = draftOf(kitchenReceipt);
    await cancelReceipt(kitchenReceipt);
    await processed(kitchenReceipt, 'Cancelled');
    await waitFor(() => status(d) === 5, 'kitchen draft cancelled');
    assertConsistent('end of fin6');
  });

  return s.results;
}
