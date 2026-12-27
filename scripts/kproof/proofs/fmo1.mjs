// FMO-1 (a family's page lists the money it received): GET /api/finance/families/{id}/payments, built from the documents that name
// the family, and «ما صُرف للأسر» from the same read. Every run makes its own KPROOF families, sponsor and account.
//
//   1  fin.TransactionFamilies is insert-only
//   2  a direct payment: a Draft is listed and not counted; once posted it is the total and the last movement
//   3  an expense made from a need is one row with source Need, though the need and the payee both name the family
//   4  a loan is listed and kept apart from the aid total
//   5  one order for three families: each family's rows are stored and it sees its own amount, never the order's total
//   6  a reversal: the document is listed as reversed and not counted; the reversal itself is no row
//   7  a payment dated last month and reversed today is left out of last month too, on the page and in the report
//   8  order events without charges, or with one payee and no lines: the families are stored, no party line is written, the money
//      stays the association's
//   9  a reader with Beneficiaries.Sponsorships.View only: every document, every amount null; without either permission 403
//  10  fund scope: a kitchen-only accountant sees none of these documents (General and sponsorship funds)
//  11  health: an expense from a medical need and an order line of a hidden sponsorship need are absent without Members.Health,
//      from the page and from the report
//  12  a merged family: both ids answer as the survivor, and the report names the survivor
//  13  the report total = the page total for each family, the same period and caller; the CSV shape is unchanged
//  14  paging, X-Total-Count, an unknown family (404), a reversed period (400)
//  15  the fill the migration and every start run (fin.fill_transaction_families): an order recorded without rows gets them,
//      reversed or cancelled too while its lines are live; a second run adds nothing; no sponsorship table is no error (rolled back)
// Every money proof ends with fin_balance_check.sql and fin_party_check.sql (0 rows each).
import { readdirSync, readFileSync } from 'node:fs';
import { join } from 'node:path';
import { API_URL } from '../../lib/ams-client.mjs';
import { api, dayOffset, eq, fail, familyBody, familyHead, log, ok, REPO, sql, sql1, suite, today, userToken, waitFor } from './lib.mjs';
import { categoryId, createAccount, expectError, expense, feedNeeds, financeFixture, FUND, grantPermission, postSpnPayment, reverse, sqlScript, submit } from './finlib.mjs';
import { loanAccount, nationalId, payout, product, registerLoan, setup } from './loanlib.mjs';
import { assertParty } from './pty.mjs';
import { newUser } from './rvlib.mjs';

const ROOT = { medical: '0f1c0205-0000-7000-8000-000001000000', appliances: '0f1c0205-0000-7000-8000-000003000000' };
const ORDER_EVENT = 'Finance.Contracts.Events.SponsorOrderExecuted, Finance.Contracts, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null';

export default async function fmo1(f) {
  const s = suite('fmo1');
  const { admin } = f.tokens;
  const fin = await financeFixture(f, { scoped: true });
  const fm = fin.tokens.financemanager; // Transactions.View, AllFunds, Reports; no Members.Health
  const GEN = FUND.general();
  const lastMonth = dayOffset(-40);
  const cash = await createAccount(fm, { nameAr: `KPROOF-FMO خزينة ${f.tag}`, fundId: GEN, opening: 5000, date: dayOffset(-60) });
  const social = sql1('select "Id" from ben."SocialStatuses" where "IsActive" order by "CreatedAtUtc" limit 1');
  const caseType = sql1('select "Id" from ben."CaseTypes" where "IsActive" order by "CreatedAtUtc" limit 1');
  const family = async (label) => {
    const name = `KPROOF-FMO ${label} ${f.tag}`;
    return (await api('POST', '/api/families', admin, familyBody({ fullNameAr: name, head: familyHead(name), socialStatusId: social, caseTypeIds: [caseType] }), [201])).id;
  };
  const A = await family('أ'); const B = await family('ب'); const C = await family('ج');

  const money = (id, token = fm, q = '') => api('GET', `/api/finance/families/${id}/payments${q}`, token);
  const row = (page, doc) => page.items.find((i) => i.transactionId === doc);
  const report = (q, token = fm) => api('GET', `/api/finance/reports/family-received?${q}`, token);
  const pay = (familyId, amount, date = today()) => expense(fm, { accountId: cash, amount, date, payeeFamilyId: familyId, payeeText: null });
  const familyRows = (doc) => sql1(`select coalesce(string_agg("FamilyId" || ':' || "Amount", ',' order by "Amount"), '') from fin."TransactionFamilies" where "TransactionId" = '${doc}'`);
  const docOf = (source) => waitFor(() => sql1(`select "Id" from fin."FinancialTransactions" where "SourceSponsorshipDocumentId" = '${source}'`), `the finance document of ${source}`);

  let direct;
  await s.proof('2', 'a direct payment: listed as a Draft, counted once posted', async () => {
    direct = await pay(A, 120);
    let page = await money(A);
    eq(`${row(page, direct)?.status} ${row(page, direct)?.counted} ${page.received} ${page.lastMovementOn}`, 'Draft false 0 null', 'a Draft is not counted');
    await submit(fm, direct);
    page = await money(A);
    const r = row(page, direct) ?? fail('the payment is not listed');
    eq(`${r.source} ${r.amount} ${r.status} ${r.isReversed} ${r.counted} ${r.fundId}`, `Direct 120 Approved false true ${GEN}`, 'the row');
    eq(`${page.familyId} ${page.received} ${page.loans} ${page.lastMovementOn}`, `${A} 120 0 ${today()}`, 'the totals');
    assertParty('fmo1 2');
  });

  const leaf = (root) => sql1(`select c."Id" from ben."NeedCategories" c join ben."NeedCategories" p on p."Id" = c."ParentId"
    where c."IsSelectable" and c."IsActive" and (p."Id" = '${root}' or p."ParentId" = '${root}') order by c."Id" limit 1`) || fail('no selectable need category');
  const needExpense = async (familyId, amount, root, beneficiaryId = null) => {
    const need = (await api('POST', `/api/families/${familyId}/needs`, admin, {
      beneficiaryId, kind: 'Finance', categoryId: leaf(root), itemId: null, quantity: null, warehouseId: null, receiverName: null,
      receiverNationalId: null, receiverPhone: null, periodType: null, amount, accountId: cash, expenseCategoryId: categoryId('NEED-AID'),
      description: null, priority: null, neededBy: null, notes: null }, [201])).id;
    await feedNeeds(fm);
    const made = (await api('POST', '/api/finance/expenses/from-needs', admin, { needIds: [need] }, [200])).made;
    eq(`${made.length} ${made[0]?.status}`, '1 Approved', 'one posted expense for the need');
    return made[0].id;
  };
  await s.proof('3', 'an expense from a need is one row with source Need', async () => {
    const doc = await needExpense(A, 80, ROOT.appliances);
    const page = await money(A);
    eq(page.items.filter((i) => i.transactionId === doc).length, 1, 'counted once');
    eq(`${row(page, doc).source} ${row(page, doc).amount} ${page.received}`, 'Need 80 200', 'source, amount, total');
    assertParty('fmo1 3');
  });

  await s.proof('4', 'a loan is listed and kept apart from the aid', async () => {
    const account = await loanAccount(f, fm, { label: 'خزينة FMO', fund: 6000 });
    const { center, village, project } = await setup(f, fm, 'FMO');
    const productId = await product(f, fm, { name: 'نوع FMO', amount: 1000, rate: 0, months: 10 });
    const acc = fin.tokens.accountant;
    const borrowerId = (await api('POST', '/api/finance/borrowers', acc, {
      fullName: `KPROOF-مقترض FMO ${f.tag}`, nationalId: nationalId(f), phone: null, centerId: center, villageId: village, familyId: A, notes: null }, [201])).id;
    const loan = await registerLoan(acc, { borrowerId, productId, projectId: project });
    const doc = await payout(acc, fm, loan, account);
    const page = await money(A);
    eq(`${row(page, doc)?.source} ${row(page, doc)?.amount} ${row(page, doc)?.counted}`, 'Loan 1000 true', 'the payout row');
    eq(`${page.received} ${page.loans}`, '200 1000', 'the aid is unchanged, the loan has its own total');
    assertParty('fmo1 4');
  });

  // One sponsorship in a fund of its own (other runs' due rows can't take its money), whose sponsor paid enough; A has two lines in the order (100 + 30), B one of 150, C one of 50.
  const monthly = sql1(`select "Id" from spn."DurationTypes" where "Unit" = 3 and "Every" = 1 and "IsActive" limit 1`) || fail('no monthly duration type');
  const spnNeed = {};
  let sp; let order; let orderDoc;
  await s.proof('5', 'one order for three families: each sees its own amount', async () => {
    const start = today();
    const supplierId = (await api('POST', '/api/suppliers', admin, {
      nameAr: `KPROOF-كافل FMO ${f.tag}`, supplierType: 'DonorIndividual', phone: '0104' + String(Math.floor(Math.random() * 9e6) + 1e6),
      email: null, address: null, contactPerson: null, taxNumber: null, notes: 'KPROOF fmo1' }, [201])).id;
    sp = (await api('POST', '/api/spn/sponsorships', admin, {
      type: 'Direct',
      sponsorship: { nameAr: `KPROOF-كفالة FMO ${f.tag}`, fundId: null, createFund: true, targetFamilies: null, startDate: start, endDate: null, notes: null },
      sponsor: { supplierId, share: 'Full', paysIn: 'Cash', durationTypeId: null, amount: null, startDate: start, endDate: null, notes: null },
    }, [201])).id;
    const fund = sql1(`select "FundId" from spn."Sponsorships" where "Id" = '${sp}'`);
    await waitFor(() => sql1(`select 1 from fin."Funds" where "Id" = '${fund}' and "IsActive"`), 'the sponsorship fund');
    const spnCash = await createAccount(fm, { nameAr: `KPROOF-FMO خزينة الكفالة ${f.tag}`, fundId: fund });
    for (const [key, familyId, amount] of [['a1', A, 100], ['a2', A, 30], ['b', B, 150], ['c', C, 50]]) {
      spnNeed[key] = (await api('POST', `/api/spn/families/${familyId}/needs`, admin, {
        need: { beneficiaryId: null, titleAr: `KPROOF ${key} FMO ${f.tag}`, kind: 'Repeating', nature: 'Cash', durationTypeId: monthly,
          dueDate: start, endDate: null, itemId: null, warehouseId: null, priceSource: 'Manual', notes: null },
        cost: { quantity: null, unitPrice: null, amount }, cashAlternative: null }, [201])).id;
      await api('POST', `/api/spn/needs/${spnNeed[key]}/submit`, admin, undefined, [200]);
    }
    await api('POST', `/api/spn/sponsorships/${sp}/activate`, admin, undefined, [204]);
    for (const needId of Object.values(spnNeed)) await api('POST', `/api/spn/sponsorships/${sp}/assignments`, admin, { needId, memberId: null, fromDate: start }, [201]);
    const memberId = (await api('GET', `/api/spn/sponsorships/${sp}`, admin)).members[0].id;
    const paid = (await api('POST', `/api/spn/sponsorships/${sp}/payments`, admin, { memberId, amount: 330, paidOn: start, reference: `KPROOF ${f.tag}`, notes: null }, [201])).id;
    await api('POST', `/api/spn/payments/${paid}/confirm`, admin, undefined, [204]);
    await postSpnPayment(fm, paid, spnCash);
    const due = (await api('GET', `/api/spn/due?sponsorshipId=${sp}`, admin)).rows.filter((r) => Object.values(spnNeed).includes(r.needId));
    eq(due.length, 4, 'four due rows');
    order = (await api('POST', '/api/spn/orders', admin, { sponsorshipId: sp, kind: 'Cash', rows: due.map((r) => ({ assignmentId: r.assignmentId, day: r.day })),
      notes: `KPROOF fmo1 ${f.tag}` }, [201])).id;
    await api('POST', `/api/spn/orders/${order}/execute`, admin, { choice: 'Own', reason: null, accountId: spnCash }, [204]);
    orderDoc = await docOf(order);
    eq(familyRows(orderDoc), `${A}:30.00,${C}:50.00,${A}:100.00,${B}:150.00`, 'four stored rows');
    eq(sql1(`select "Amount" || ' ' || "Status" || ' ' || coalesce("PayeeFamilyId"::text, '-') from fin."FinancialTransactions" where "Id" = '${orderDoc}'`), '330.00 3 -', 'one posted document of 330 with no single payee');
    for (const [id, amount, received] of [[A, 130, 330], [B, 150, 150], [C, 50, 50]]) {
      const page = await money(id);
      eq(page.items.filter((i) => i.transactionId === orderDoc).length, 1, 'one row per family');
      eq(`${row(page, orderDoc).source} ${row(page, orderDoc).amount} ${page.received}`, `Sponsorship ${amount} ${received}`, 'its own amount and total');
    }
    assertParty('fmo1 5');
  });

  await s.proof('1', 'fin.TransactionFamilies is insert-only', async () => {
    ok(sql1('select count(*) from fin."TransactionFamilies"') !== '0', 'there is a row to try on');
    for (const [verb, statement] of [
      ['UPDATE', `update fin."TransactionFamilies" set "Amount" = "Amount" where "Id" = (select "Id" from fin."TransactionFamilies" limit 1)`],
      ['DELETE', `delete from fin."TransactionFamilies" where "Id" = (select "Id" from fin."TransactionFamilies" limit 1)`],
      ['TRUNCATE', 'truncate fin."TransactionFamilies"'],
    ]) {
      let refused = false;
      try {
        sqlScript(`begin; set local lock_timeout = '5s'; ${statement}; rollback;`);
      } catch (e) {
        refused = /TransactionFamilies is insert-only/.test(`${e.stderr ?? ''}${e.message ?? ''}`);
        if (!refused) fail(`${verb}: unexpected error ${(e.stderr ?? e.message ?? '').toString().slice(0, 300)}`);
      }
      ok(refused, `${verb} is refused`);
    }
  });

  await s.proof('6', 'a reversal is shown and not counted', async () => {
    const reversal = await reverse(fm, direct);
    eq((await money(A)).received, 330, 'a Draft reversal changes nothing');
    await submit(fm, reversal);
    const page = await money(A);
    eq(`${row(page, direct).isReversed} ${row(page, direct).counted} ${row(page, direct).amount} ${row(page, direct).status}`, 'true false 120 Approved', 'the row stays, marked reversed');
    ok(!row(page, reversal), 'the reversal is not a row of its own');
    eq(page.received, 210, 'the total is less by 120');
    assertParty('fmo1 6');
  });

  await s.proof('7', 'a payment reversed in a later month is left out of its own month', async () => {
    const doc = await pay(B, 70, lastMonth);
    await submit(fm, doc);
    const period = `from=${lastMonth}&to=${lastMonth}`;
    eq(`${(await money(B, fm, `?${period}`)).received} ${(await report(`${period}&familyId=${B}`)).total}`, '70 70', 'counted before the reversal');
    await submit(fm, await reverse(fm, doc)); // dated today
    const page = await money(B, fm, `?${period}`);
    eq(`${page.received} ${row(page, doc)?.isReversed} ${page.items.length}`, '0 true 1', 'the page');
    eq((await report(`${period}&familyId=${B}`)).total, 0, 'the report of that month');
    eq((await report(`familyId=${B}`)).total, 150, 'this month does not go down by the reversal');
    assertParty('fmo1 7');
  });

  await s.proof('8', 'an order event without charges still names its families', async () => {
    const inject = (payload) => {
      const [eventId, orderId] = sql1(`select gen_random_uuid() || ' ' || gen_random_uuid()`).split(' ');
      const content = JSON.stringify({ eventId, occurredAtUtc: new Date().toISOString(), orderId, orderNumber: `KPROOF-FMO-${orderId.slice(0, 8)}`, sponsorshipId: sp,
        sponsorshipNumber: 'KPROOF', fundId: GEN, date: today(), payeeFamilyId: null, payeeSupplierId: null, ...payload });
      sql(`insert into shared.outbox_messages (id, type, content, occurred_utc, attempts) values ('${eventId}', '${ORDER_EVENT}', '${content}'::jsonb, now(), 0)`);
      return orderId;
    };
    const line = () => sql1('select gen_random_uuid()');
    const partyLines = (doc) => sql1(`select count(*) from fin."TransactionPartyLines" where "TransactionId" = '${doc}'`);
    const before = { B: (await money(B, admin)).received, C: (await money(C, admin)).received };

    const many = inject({ total: 60, lineCount: 2, payees: [{ orderLineId: line(), familyId: B, amount: 25 }, { orderLineId: line(), familyId: C, amount: 35 }] });
    const manyDoc = await docOf(many);
    eq(familyRows(manyDoc), `${B}:25.00,${C}:35.00`, 'both families are stored');
    eq(partyLines(manyDoc), '0', 'no party line: the posting plans as it did');
    eq(row(await money(C, admin), manyDoc)?.counted, false, 'the Draft is listed, not counted');
    await postSpnPayment(fm, many, cash);
    eq(sql1(`select string_agg(a."PartyType" || ':' || e."Direction" || ':' || e."Amount", ',') from fin."PartyLedger" e join fin."PartyAccounts" a on a."Id" = e."PartyAccountId" where e."TransactionId" = '${manyDoc}'`),
      '3:2:60.00', 'the money is the association\'s alone, as before');
    assertParty('fmo1 8 many');

    const single = inject({ total: 40, lineCount: 1, payeeFamilyId: C });
    const singleDoc = await docOf(single);
    eq(familyRows(singleDoc), `${C}:40.00`, 'one family and no lines: the whole amount');
    await postSpnPayment(fm, single, cash);
    eq((await money(B, admin)).received - before.B, 25, 'B received 25 more');
    eq((await money(C, admin)).received - before.C, 75, 'C received 35 + 40 more');
    assertParty('fmo1 8 single');
  });

  await s.proof('9', 'without Finance.Transactions.View every amount is null, never 0', async () => {
    const user = await newUser(admin, 'fmo1sps');
    await expectError('GET', `/api/finance/families/${A}/payments`, user.token, undefined, 403);
    await grantPermission(admin, user, 'Beneficiaries.Sponsorships.View');
    const reader = await userToken(admin, user);
    const [seen, full] = [await money(A, reader), await money(A)];
    eq(`${seen.received} ${seen.loans}`, 'null null', 'totals');
    eq(seen.items.map((i) => i.transactionId).join(), full.items.map((i) => i.transactionId).join(), 'the same documents (no fund scope)');
    ok(seen.items.length > 0 && seen.items.every((i) => i.amount === null), 'every amount is null');
    eq(seen.lastMovementOn, full.lastMovementOn, 'the last movement date is shown');
    const empty = await money(await family('بلا حركة'), reader);
    eq(`${empty.received} ${empty.loans} ${empty.items.length}`, 'null null 0', 'a family with nothing is null too');
    await expectError('GET', `/api/finance/reports/family-received?familyId=${A}`, reader, undefined, 403);
  });

  await s.proof('10', 'a kitchen-only accountant sees none of these documents', async () => {
    const page = await money(B, fin.tokens.kitchenaccountant);
    eq(`${page.items.length} ${page.received} ${page.lastMovementOn}`, '0 0 null', 'nothing in scope');
  });

  await s.proof('11', 'without Members.Health the money of a health need is absent', async () => {
    const before = { page: (await money(C)).received, report: (await report(`familyId=${C}`)).total };
    const person = sql1(`select "Id" from ben."Beneficiaries" where "FamilyId" = '${C}' and "IsHead"`);
    const med = await needExpense(C, 15, ROOT.medical, person);
    const full = await money(C, admin);
    eq(`${row(full, med)?.source} ${row(full, med)?.amount}`, 'Need 15', 'with Health it is listed');
    let page = await money(C);
    ok(!row(page, med), 'without Health it is absent');
    eq(`${page.received} ${(await report(`familyId=${C}`)).total}`, `${before.page} ${before.report}`, 'and in neither total');
    eq((await report(`familyId=${C}`, admin)).total, full.received, 'with Health the report counts it, like the page');

    // Stands in for the migration's row (a sponsorship need tied to a medical line), the nwf 13 way: A's line of 30.
    sql(`insert into ben."LegacySensitiveIds" ("Id") values ('${spnNeed.a2}') on conflict do nothing`);
    page = await money(A);
    eq(row(page, orderDoc)?.amount, 100, 'the hidden line is not in the family\'s amount');
    eq(row(await money(A, admin), orderDoc)?.amount, 130, 'with Health it is');
    eq((await report(`familyId=${A}`)).total, page.received, 'the report agrees');
    assertParty('fmo1 11');
  });

  await s.proof('12', 'a merged family answers as its survivor', async () => {
    const D = await family('مدموجة'); const E = await family('باقية');
    const doc = await pay(D, 45);
    await submit(fm, doc);
    const head = sql1(`select "Id" from ben."Beneficiaries" where "FamilyId" = '${D}' and "IsHead"`);
    await api('POST', `/api/families/${D}/merge`, admin, { intoFamilyId: E, relations: [{ beneficiaryId: head, relation: 'Brother' }], reasonKind: 'Other', reasonText: 'KPROOF fmo1 دمج' }, [204]);
    for (const id of [D, E]) {
      const page = await money(id);
      eq(`${page.familyId} ${page.received} ${row(page, doc)?.amount}`, `${E} 45 45`, 'the survivor with the old payment');
      const r = await report(`familyId=${id}`);
      eq(`${r.total} ${r.lines.map((l) => l.familyId).join()}`, `45 ${E}`, 'the report by family');
    }
    const all = await report('');
    ok(all.lines.some((l) => l.familyId === E && l.amount === 45) && !all.lines.some((l) => l.familyId === D), 'the whole report names the survivor');
  });

  await s.proof('13', '«ما صُرف للأسر» gives a family the total of its page', async () => {
    const period = `from=${lastMonth}&to=${today()}`;
    const all = await report(period);
    for (const [name, id] of Object.entries({ A, B, C })) {
      const page = await money(id, fm, `?${period}`);
      const listed = page.items.filter((i) => i.counted && i.source !== 'Loan').reduce((a, i) => a + i.amount, 0);
      const inAll = all.lines.filter((l) => l.familyId === id).reduce((a, l) => a + l.amount, 0);
      log(`fmo1 13: ${name} page ${page.received}, report ${inAll}, loans ${page.loans}`);
      eq(page.received, listed, `${name}: the page total is its counted rows`);
      eq(inAll, page.received, `${name}: the whole report`);
      eq((await report(`${period}&familyId=${id}`)).total, page.received, `${name}: the report of one family`);
    }
    const sponsored = all.lines.find((l) => l.familyId === B && l.payerType === 'Sponsor') ?? fail('no sponsor line for B');
    ok(sponsored.amount === 150 && sponsored.sponsorshipId === sp && sponsored.payerNameAr.includes('كافل FMO'), 'the payer and the sponsorship are named');
    const csv = await fetch(`${API_URL}/api/finance/reports/family-received?${period}&familyId=${B}&format=csv`, { headers: { Authorization: `Bearer ${fm}` } });
    eq(csv.status, 200, 'CSV');
    const text = await csv.text();
    ok(text.includes('ما صُرف للأسر') && text.includes('رقم الأسرة,الأسرة,الكفالة,الدافع,المبلغ'), 'the CSV header is unchanged');
  });

  await s.proof('14', 'paging, the total header, 404 and 400', async () => {
    const whole = await money(A);
    const res = await fetch(`${API_URL}/api/finance/families/${A}/payments?page=1&pageSize=2`, { headers: { Authorization: `Bearer ${fm}` } });
    eq(res.status, 200, 'page 1');
    const page = await res.json();
    eq(res.headers.get('x-total-count'), String(whole.items.length), 'X-Total-Count = every row');
    eq(page.items.map((i) => i.transactionId).join(), whole.items.slice(2, 4).map((i) => i.transactionId).join(), 'the second page of two');
    eq(`${page.received} ${page.loans}`, `${whole.received} ${whole.loans}`, 'the totals are of the whole list');
    await expectError('GET', `/api/finance/families/${sql1('select gen_random_uuid()')}/payments`, fm, undefined, 404, 'Finance.BeneficiaryNotFound');
    await expectError('GET', `/api/finance/families/${A}/payments?from=${today()}&to=${lastMonth}`, fm, undefined, 400);
  });

  await s.proof('15', 'the fill gives an order recorded without rows its families; a second run adds nothing', async () => {
    const infra = join(REPO, 'src', 'Modules', 'Finance', 'Finance.Infrastructure');
    const source = (...path) => readFileSync(join(infra, ...path), 'utf8');
    const file = readdirSync(join(infra, 'Persistence', 'Migrations')).find((n) => /^\d+_TransactionFamilies\.cs$/.test(n)) ?? fail('no TransactionFamilies migration');
    ok(source('Persistence', 'Migrations', file).includes('PERFORM fin.fill_transaction_families()'), 'the migration runs the function');
    ok(source('FinanceModule.cs').includes('await TransactionFamilyFill.RunAsync(')
      && source('Seeding', 'TransactionFamilyFill.cs').includes('SELECT fin.fill_transaction_families()'), 'every start runs the same function');

    // What the previous version leaves: copies of the order of proof 5 and of its document, without family rows.
    const uuid = () => sql1('select gen_random_uuid()');
    const cases = [
      { name: 'posted', status: 3, reversed: false, live: true },
      { name: 'reversed', status: 3, reversed: true, live: true },
      { name: 'cancelled', status: 5, reversed: false, live: true },
      { name: 'released', status: 5, reversed: false, live: false }, // its order was cancelled too, which releases the lines
    ].map((c, n) => ({ ...c, n, orderId: uuid(), doc: uuid() }));
    const copyOf = (c) => `
      insert into spn."Orders" select (jsonb_populate_record(o, jsonb_build_object('Id', '${c.orderId}', 'Number', 'KPF${c.n}${f.tag}'))).*
        from spn."Orders" o where o."Id" = '${order}';
      insert into spn."OrderLines" select (jsonb_populate_record(l, jsonb_build_object('Id', gen_random_uuid(), 'OrderId', '${c.orderId}',
          'IsLiveLine', ${c.live}, 'DueDate', l."DueDate" + ${3650 + c.n}))).*
        from spn."OrderLines" l where l."OrderId" = '${order}';
      insert into fin."FinancialTransactions" select (jsonb_populate_record(t, jsonb_build_object('Id', '${c.doc}', 'Number', 'KPF${c.n}${f.tag}',
          'Status', ${c.status}, 'SourceSponsorshipDocumentId', '${c.orderId}', 'ReversedByTransactionId', ${c.reversed ? `'${orderDoc}'` : 'null'}))).*
        from fin."FinancialTransactions" t where t."Id" = '${orderDoc}';`;
    const rowsOf = (name, doc) => `select '${name} ' || coalesce(string_agg("FamilyId" || ':' || "Amount", ',' order by "Amount"), '-')
      from fin."TransactionFamilies" where "TransactionId" = '${doc}';`;
    const total = (label) => `select '${label} ' || count(*) from fin."TransactionFamilies";`;
    const fill = (label) => `select '${label} ' || fin.fill_transaction_families();`;
    // One transaction, always rolled back; no trigger is switched off. The first call clears what other runs may have left.
    const out = sqlScript(`begin; set local lock_timeout = '10s';
      ${fill('earlier')} ${total('start')}
      ${cases.map(copyOf).join('')}
      ${fill('first')} ${cases.map((c) => rowsOf(c.name, c.doc)).join(' ')} ${rowsOf('original', orderDoc)} ${total('filled')}
      ${fill('second')} ${total('end')}
      alter table spn."OrderLines" rename to "OrderLinesAway"; ${fill('noTable')}
      rollback;`).split('\n');
    log(`fmo1 15:\n${out.join('\n')}`);
    const value = (key) => out.find((l) => l.startsWith(`${key} `))?.slice(key.length + 1) ?? fail(`no line «${key}»`);
    const rows = `${A}:30.00,${C}:50.00,${A}:100.00,${B}:150.00`;
    eq(value('first'), '12', 'the count it returns: four rows for each of the three orders with live lines');
    for (const name of ['posted', 'reversed', 'cancelled']) eq(value(name), rows, `${name}: the same families and amounts`);
    eq(value('released'), '-', 'an order with released lines names no family');
    eq(value('original'), rows, 'a document that has its rows is skipped');
    eq(Number(value('filled')) - Number(value('start')), 12, 'only those rows were added');
    eq(`${value('second')} ${value('end')}`, `0 ${value('filled')}`, 'the second run adds nothing');
    eq(value('noTable'), '0', 'without the sponsorship table it adds nothing and does not fail');
    eq(sql1(`select count(*) from fin."FinancialTransactions" where "Id" in (${cases.map((c) => `'${c.doc}'`).join()})`), '0', 'rolled back');
    assertParty('fmo1 15');
  });

  return s.results;
}
