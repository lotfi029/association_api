// PTY phase 1 (party accounts): the party ledger follows every posted money document, and per fund the cash equals the
// sponsor + association party rows (fin_party_check.sql). Proofs:
//   1  the party ledger is insert-only (row trigger)
//   2  the association account exists and the invariant holds before anything is posted
//   3  a plain income goes to the association (GeneralIncome, In)
//   4  an income from a donor opens his PTY_ account and records a Donation in his free pocket
//   5  a reversal writes the exact opposite rows
//   6  an expense paid to a family: the association pays (Spending, Out) and the family statement records Received
//   7  a new account's opening balance is the association's
//   8  an SPN payment, confirmed and then posted, lands in the sponsor's pocket of that sponsorship
//   9  (P2) a cash order is paid from that pocket: one charge; its Finance expense, once posted, writes sponsor Spending + family
//      Received, tied to the sponsorship
//  10  (P2) an empty pocket refuses the order (409 Spn.PocketsInsufficient); no charge, the order stays Prepared
//  11  (P2) a waiting (Draft) expense holds its money: a second order is refused until that expense is cancelled
//  12  (P2) two orders that each fit alone, executed at once: one 204, one 409, no deadlock (no 40P01 in the API log)
//  13  (P3) execute-check on a short order: the shortfall, the association's money, the choice and the accounts to post to
//  14  (P3) a bad choice is 400 Spn.ChargeChoiceInvalid; AssociationPaysRest without a reason is 400 Spn.ChargeReasonRequired
//  15  (P3) AssociationPaysRest without SponsorOrders.ChargeAssociation is 403 Spn.ChargeAssociationNotPermitted
//  16  (P3) posting at once without Finance.Transactions.Submit is 403 Spn.PostNotPermitted
//  17  (P3, decisions 12+14) AssociationPaysRest with a reason and an account: the order executes, the association pays the
//      rest, and the expense is posted at once (Approved, no Draft): sponsor + association Spending, family Received
//  18  (P3) an account that can't pay: 409 Finance.InsufficientBalance, nothing written, the order stays Prepared
//  19  (P3, decision 13) a pocket cap limits what the sponsorship pocket gives; removing it lets the order through
//  20  (P3) the association has nothing in the order's fund: 409 Party.AssociationInsufficient, nothing written
//  21  (P3, decision 14) a payment confirmed with an account is posted at once; the outbox replay adds no second document
// Every money proof ends with fin_balance_check.sql AND fin_party_check.sql (0 rows each).
import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { api, eq, fail, log, ok, REPO, sql1, suite, today, waitFor } from './lib.mjs';
import { apiLogCount, assertBalanced, categoryId, concurrently, createAccount, expectError, financeFixture, FUND, income, postSpnPayment, reverse, sqlScript, submit } from './finlib.mjs';

export function assertParty(label) {
  assertBalanced(label);
  const problems = sqlScript(readFileSync(join(REPO, 'scripts', 'kproof', 'sql', 'fin_party_check.sql'), 'utf8'));
  if (problems) fail(`${label}: fin_party_check.sql returned rows:\n${problems}`);
  log(`  ${label}: fin_party_check.sql -> 0 rows`);
}

const rows = (txId) => sql1(`select coalesce(string_agg(a."PartyType" || ':' || e."Kind" || ':' || e."Direction" || ':' || e."Amount"
  || ':' || coalesce(e."SponsorshipId"::text, '-'), ',' order by a."PartyType", e."Direction"), '')
  from fin."PartyLedger" e join fin."PartyAccounts" a on a."Id" = e."PartyAccountId" where e."TransactionId" = '${txId}'`);

export default async function pty(f) {
  const s = suite('pty');
  const { admin } = f.tokens;
  const fin = await financeFixture(f);
  const fm = fin.tokens.financemanager;
  const GEN = FUND.general();
  const cash = await createAccount(fm, { nameAr: `KPROOF-PTY خزينة ${f.tag}`, fundId: GEN, opening: 0 });

  await s.proof('1', 'the party ledger is insert-only', async () => {
    let refused = false;
    try {
      sqlScript(`begin; update fin."PartyLedger" set "Amount" = "Amount" where "Id" = (select "Id" from fin."PartyLedger" limit 1); rollback;`);
    } catch { refused = true; }
    ok(refused, 'UPDATE on fin.PartyLedger refused');
  });

  await s.proof('2', 'the association account exists; the invariant holds', async () => {
    eq(sql1(`select count(*) from fin."PartyAccounts" where "PartyType" = 3`), '1', 'one association account');
    assertParty('start');
  });

  let plain;
  await s.proof('3', 'a plain income is the association\'s', async () => {
    plain = await income(fm, { accountId: cash, amount: 500 });
    eq(rows(plain), '', 'a Draft writes no party row');
    await submit(fm, plain);
    eq(rows(plain), '3:3:1:500.00:-', 'association GeneralIncome In 500');
    assertParty('plain income');
  });

  await s.proof('4', 'an income from a donor opens his account and records a Donation', async () => {
    const r = await api('POST', '/api/finance/incomes', fm, {
      date: today(), amount: 300, accountId: cash, categoryId: categoryId('DONATIONS'), paymentMethod: null, sourceSupplierId: f.ids.donor,
      sourceText: null, reference: null, notes: 'KPROOF', kitchenId: null, seasonId: null }, [201]);
    await submit(fm, r.id);
    eq(rows(r.id), '1:2:1:300.00:-', 'sponsor Donation In 300, free pocket');
    const number = sql1(`select "Number" from fin."PartyAccounts" where "PartyType" = 1 and "PartyId" = '${f.ids.donor}'`);
    ok(number.startsWith('PTY_'), `sponsor account ${number}`);
    assertParty('donor income');
  });

  await s.proof('5', 'a reversal writes the opposite rows', async () => {
    const rev = await reverse(fm, plain);
    await submit(fm, rev);
    eq(rows(rev), '3:10:2:500.00:-', 'association Reversal Out 500');
    assertParty('reversal');
  });

  await s.proof('6', 'an expense paid to a family: association Spending, family Received', async () => {
    const r = await api('POST', '/api/finance/expenses', fm, {
      date: today(), amount: 120, accountId: cash, categoryId: categoryId('GENERAL-EXP'), paymentMethod: null, payeeSupplierId: null,
      payeeFamilyId: f.ids.beneficiary, payeeText: null, reference: null, notes: 'KPROOF', kitchenId: null, seasonId: null,
      productionOrderId: null }, [201]);
    await submit(fm, r.id);
    eq(rows(r.id), '2:5:1:120.00:-,3:4:2:120.00:-', 'family Received 120, association Spending Out 120');
    assertParty('family expense');
  });

  await s.proof('7', 'a new account\'s opening balance is the association\'s', async () => {
    const before = Number(sql1(`select coalesce(sum(case when e."Direction" = 1 then e."Amount" else -e."Amount" end), 0)
      from fin."PartyLedger" e join fin."PartyAccounts" a on a."Id" = e."PartyAccountId" where a."PartyType" = 3 and e."FundId" = '${GEN}'`));
    await createAccount(fm, { nameAr: `KPROOF-PTY افتتاحي ${f.tag}`, fundId: GEN, opening: 250 });
    const after = Number(sql1(`select coalesce(sum(case when e."Direction" = 1 then e."Amount" else -e."Amount" end), 0)
      from fin."PartyLedger" e join fin."PartyAccounts" a on a."Id" = e."PartyAccountId" where a."PartyType" = 3 and e."FundId" = '${GEN}'`));
    eq((after - before).toFixed(2), '250.00', 'association +250 in the General fund');
    assertParty('opening');
  });

  let sp; let memberId; let need; let monthly; let sponsorSupplier;
  await s.proof('8', 'an SPN payment lands in the sponsor\'s pocket of that sponsorship', async () => {
    const start = today();
    monthly = sql1(`select "Id" from spn."DurationTypes" where "Unit" = 3 and "Every" = 1 and "IsActive" limit 1`) || fail('no monthly duration type');
    const supplierId = sponsorSupplier = (await api('POST', '/api/suppliers', admin, {
      nameAr: `KPROOF-كافل PTY ${f.tag}`, supplierType: 'DonorIndividual', phone: '0101' + String(Math.floor(Math.random() * 9e6) + 1e6),
      email: null, address: null, contactPerson: null, taxNumber: null, notes: 'KPROOF pty' }, [201])).id;
    sp = (await api('POST', '/api/spn/sponsorships', admin, {
      type: 'Direct',
      sponsorship: { nameAr: `KPROOF-كفالة PTY ${f.tag}`, fundId: GEN, createFund: false, targetFamilies: null, startDate: start, endDate: null, notes: null },
      sponsor: { supplierId, share: 'Full', paysIn: 'Cash', durationTypeId: null, amount: null, startDate: start, endDate: null, notes: null },
    }, [201])).id;
    need = (await api('POST', `/api/spn/families/${f.ids.beneficiary}/needs`, admin, {
      need: { beneficiaryId: null, needLineId: null, titleAr: `KPROOF مصروف PTY ${f.tag}`, kind: 'Repeating', nature: 'Cash', durationTypeId: monthly,
        dueDate: start, endDate: null, itemId: null, warehouseId: null, priceSource: 'Manual', notes: null },
      cost: { quantity: null, unitPrice: null, amount: 200 }, cashAlternative: null }, [201])).id;
    await api('POST', `/api/spn/needs/${need}/submit`, admin, undefined, [200]);
    await api('POST', `/api/spn/sponsorships/${sp}/activate`, admin, undefined, [204]);
    await api('POST', `/api/spn/sponsorships/${sp}/assignments`, admin, { needId: need, memberId: null, fromDate: start }, [201]);
    memberId = (await api('GET', `/api/spn/sponsorships/${sp}`, admin)).members[0].id;
    const pay = (await api('POST', `/api/spn/sponsorships/${sp}/payments`, admin, { memberId, amount: 200, paidOn: start, reference: `KPROOF ${f.tag}`, notes: null }, [201])).id;
    await api('POST', `/api/spn/payments/${pay}/confirm`, admin, undefined, [204]);
    const doc = await waitFor(() => sql1(`select "Id" from fin."FinancialTransactions" where "SourceSponsorshipDocumentId" = '${pay}'`), 'finance draft');
    const d = await api('GET', `/api/finance/transactions/${doc}`, fm);
    await api('PUT', `/api/finance/transactions/${doc}`, fm, {
      date: d.date, amount: d.amount, accountId: cash, categoryId: d.categoryId, paymentMethod: null, sourceSupplierId: d.sourceSupplierId,
      sourceText: d.sourceText, payeeSupplierId: null, payeeFamilyId: null, payeeText: null, reference: d.reference, notes: d.notes,
      fromAccountId: null, toAccountId: null }, [204]);
    await submit(fm, doc);
    eq(rows(doc), `1:1:1:200.00:${sp}`, 'sponsor Payment In 200, pocket of the sponsorship');
    assertParty('spn payment');
  });

  const addNeed = async (title, amount) => {
    const id = (await api('POST', `/api/spn/families/${f.ids.beneficiary}/needs`, admin, {
      need: { beneficiaryId: null, needLineId: null, titleAr: `KPROOF ${title} PTY ${f.tag}`, kind: 'Repeating', nature: 'Cash', durationTypeId: monthly,
        dueDate: today(), endDate: null, itemId: null, warehouseId: null, priceSource: 'Manual', notes: null },
      cost: { quantity: null, unitPrice: null, amount }, cashAlternative: null }, [201])).id;
    await api('POST', `/api/spn/needs/${id}/submit`, admin, undefined, [200]);
    await api('POST', `/api/spn/sponsorships/${sp}/assignments`, admin, { needId: id, memberId: null, fromDate: today() }, [201]);
    return id;
  };
  const orderFor = async (needId) => {
    const list = await api('GET', `/api/spn/due?sponsorshipId=${sp}`, admin);
    const row = list.rows.find((r) => r.needId === needId) ?? fail(`no due row for ${needId}`);
    return (await api('POST', '/api/spn/orders', admin, { sponsorshipId: sp, kind: 'Cash', rows: [{ assignmentId: row.assignmentId, day: row.day }],
      notes: `KPROOF pty ${f.tag}` }, [201])).id;
  };
  const payIn = async (amount) => {
    const id = (await api('POST', `/api/spn/sponsorships/${sp}/payments`, admin, { memberId, amount, paidOn: today(), reference: `KPROOF ${f.tag}`, notes: null }, [201])).id;
    await api('POST', `/api/spn/payments/${id}/confirm`, admin, undefined, [204]);
    await postSpnPayment(fm, id, cash);
  };
  const charges = (orderId) => sql1(`select count(*) || ':' || coalesce(sum("Amount"), 0)::numeric(18,2) from spn."OrderCharges" where "OrderId" = '${orderId}'`);
  const expenseOf = (orderId) => waitFor(() => sql1(`select "Id" from fin."FinancialTransactions" where "SourceSponsorshipDocumentId" = '${orderId}'`),
    'finance draft of the order');

  await s.proof('9', 'a cash order is paid from the sponsor\'s pocket; its posted expense writes Spending and Received', async () => {
    const o = await orderFor(need);
    await api('POST', `/api/spn/orders/${o}/execute`, admin, undefined, [204]);
    eq(charges(o), '1:200.00', 'one charge of 200');
    const doc = await expenseOf(o);
    eq(rows(doc), '', 'the Draft expense writes no party row');
    await postSpnPayment(fm, o, cash); // looks the document up by its SPN source (the order)
    eq(rows(doc), `1:4:2:200.00:${sp},2:5:1:200.00:-`, 'sponsor Spending Out 200 (his pocket), family Received 200');
    assertParty('order expense');
  });

  let held; let second;
  await s.proof('10', 'an empty pocket refuses the order', async () => {
    held = await addNeed('محجوز', 150);
    second = await addNeed('ثان', 150);
    const o = await orderFor(held);
    await expectError('POST', `/api/spn/orders/${o}/execute`, admin, undefined, 409, 'Spn.PocketsInsufficient');
    eq((await api('GET', `/api/spn/orders/${o}`, admin)).order.status, 'Prepared', 'still Prepared');
    eq(charges(o), '0:0.00', 'no charge');
    held = o;
  });

  await s.proof('11', 'a waiting expense holds its money until it is cancelled', async () => {
    await payIn(150);
    await api('POST', `/api/spn/orders/${held}/execute`, admin, undefined, [204]);
    const doc = await expenseOf(held);
    const o2 = await orderFor(second);
    await expectError('POST', `/api/spn/orders/${o2}/execute`, admin, undefined, 409, 'Spn.PocketsInsufficient');
    await api('POST', `/api/finance/transactions/${doc}/cancel`, fm, { reason: 'KPROOF pty: frees the hold' }, [204]);
    await api('POST', `/api/spn/orders/${o2}/execute`, admin, undefined, [204]);
    eq(charges(o2), '1:150.00', 'the second order took the freed money');
    assertParty('hold');
  });

  await s.proof('12', 'two orders executed at once: one wins, no deadlock', async () => {
    const n1 = await addNeed('سباق 1', 100);
    const n2 = await addNeed('سباق 2', 100);
    const o1 = await orderFor(n1);
    const o2 = await orderFor(n2);
    await payIn(100);
    const deadlocks = process.env.AMS_API_LOG ? apiLogCount('40P01') : null;
    const go = (o) => () => fetch(`${process.env.AMS_API_URL ?? 'http://localhost:5280'}/api/spn/orders/${o}/execute`, {
      method: 'POST', headers: { Authorization: `Bearer ${admin}` } }).then((r) => r.status);
    const codes = (await concurrently(go(o1), go(o2))).sort();
    eq(codes.join(','), '204,409', 'one executed, one refused');
    if (deadlocks !== null) eq(apiLogCount('40P01'), deadlocks, 'no 40P01 in the API log');
    assertParty('race');
  });

  // ---------- P3: the association pays the rest, post at once, the pocket cap ----------
  const { im } = f.tokens;
  const exec = (o, token, body) => fetch(`${process.env.AMS_API_URL ?? 'http://localhost:5280'}/api/spn/orders/${o}/execute`, {
    method: 'POST', headers: { Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' }, body: JSON.stringify(body) });
  const status = (o) => sql1(`select "Status" from spn."Orders" where "Id" = '${o}'`);
  const docsFor = (source) => sql1(`select count(*) from fin."FinancialTransactions" where "SourceSponsorshipDocumentId" = '${source}'`);
  const docStatus = (source) => sql1(`select "Status" from fin."FinancialTransactions" where "SourceSponsorshipDocumentId" = '${source}'`);
  const reason = 'KPROOF pty: the association pays the rest';
  let short;
  await s.proof('13', 'execute-check shows the shortfall and the choices', async () => {
    await submit(fm, await income(fm, { accountId: cash, amount: 1000 }));
    const n = await addNeed('عجز', 200);
    await payIn(50);
    short = await orderFor(n);
    const c = await api('GET', `/api/spn/orders/${short}/execute-check`, admin);
    eq(Number(c.total).toFixed(2), '200.00', 'total');
    eq(Number(c.sponsorsAvailable).toFixed(2), '50.00', 'the sponsor has 50');
    eq(Number(c.shortfall).toFixed(2), '150.00', 'short 150');
    ok(Number(c.associationAvailable) >= 150, `the association has ${c.associationAvailable}`);
    ok(c.canChargeAssociation === true && c.canPost === true, 'admin may choose and post');
    ok(c.accounts.some((a) => a.id === cash && Number(a.available) >= 200), 'the cash account is offered');
    const ci = await api('GET', `/api/spn/orders/${short}/execute-check`, im);
    ok(ci.canPost === false && ci.accounts.length === 0, 'no accounts for a user without Submit');
  });

  await s.proof('14', 'a bad choice and a missing reason are refused', async () => {
    await expectError('POST', `/api/spn/orders/${short}/execute`, admin, { choice: 'Other', reason: null, accountId: null }, 400, 'Spn.ChargeChoiceInvalid');
    await expectError('POST', `/api/spn/orders/${short}/execute`, admin, { choice: 'AssociationPaysRest', reason: '  ', accountId: null }, 400, 'Spn.ChargeReasonRequired');
    eq(status(short), '1', 'still Prepared');
  });

  await s.proof('15', 'the association choice needs its permission', async () => {
    await expectError('POST', `/api/spn/orders/${short}/execute`, im, { choice: 'AssociationPaysRest', reason, accountId: null }, 403, 'Spn.ChargeAssociationNotPermitted');
  });

  await s.proof('16', 'posting at once needs Finance.Transactions.Submit', async () => {
    await expectError('POST', `/api/spn/orders/${short}/execute`, im, { choice: 'Own', reason: null, accountId: cash }, 403, 'Spn.PostNotPermitted');
    eq(charges(short), '0:0.00', 'no charge');
  });

  await s.proof('17', 'the association pays the rest and the expense is posted at once', async () => {
    const r = await exec(short, admin, { choice: 'AssociationPaysRest', reason, accountId: cash });
    eq(r.status, 204, `execute ${await r.text()}`);
    eq(charges(short), '2:200.00', 'two charges (sponsor 50, association 150)');
    eq(sql1(`select coalesce(sum("Amount"), 0)::numeric(18,2) from spn."OrderCharges" where "OrderId" = '${short}' and "PayerKind" = 2`), '150.00', 'association charge 150');
    eq(docsFor(short), '1', 'one Finance document');
    eq(docStatus(short), '3', 'posted at once (Approved)');
    const doc = sql1(`select "Id" from fin."FinancialTransactions" where "SourceSponsorshipDocumentId" = '${short}'`);
    eq(rows(doc), `1:4:2:50.00:${sp},2:5:1:200.00:-,3:8:2:150.00:-`, 'sponsor Spending 50, family Received 200, association ChargedForOther 150');
    eq(sql1(`select count(*) from fin."PartyLedger" l join fin."PartyAccounts" a on a."Id" = l."ForPartyAccountId" where l."TransactionId" = '${doc}' and l."Kind" = 8 and a."PartyType" = 2`), '1', 'the association row names the family it paid for');
    await new Promise((res) => setTimeout(res, 4000)); // the outbox delivers SponsorOrderExecuted: a no-op now
    eq(docsFor(short), '1', 'still one document after the outbox');
    assertParty('association pays the rest');
  });

  let fits;
  await s.proof('18', 'an account that can\'t pay refuses the whole execute', async () => {
    const n = await addNeed('حساب فارغ', 100);
    await payIn(100);
    fits = await orderFor(n);
    const empty = await createAccount(fm, { nameAr: `KPROOF-PTY فارغ ${f.tag}`, fundId: GEN, opening: 0 });
    await expectError('POST', `/api/spn/orders/${fits}/execute`, admin, { choice: 'Own', reason: null, accountId: empty }, 409, 'Finance.InsufficientBalance');
    eq(status(fits), '1', 'still Prepared');
    eq(charges(fits), '0:0.00', 'no charge');
    eq(docsFor(fits), '0', 'no Finance document');
    assertParty('short account');
  });

  await s.proof('19', 'a pocket cap limits the sponsorship pocket', async () => {
    const party = sql1(`select "Id" from fin."PartyAccounts" where "PartyType" = 1 and "PartyId" = '${sponsorSupplier}'`) || fail('no sponsor account');
    await api('PUT', `/api/finance/party-accounts/${party}/pockets/limit`, fm, { fundId: GEN, sponsorshipId: sp, spendLimit: 50 }, [204]);
    await expectError('POST', `/api/spn/orders/${fits}/execute`, admin, { choice: 'Own', reason: null, accountId: null }, 409, 'Spn.PocketsInsufficient');
    await api('PUT', `/api/finance/party-accounts/${party}/pockets/limit`, fm, { fundId: GEN, sponsorshipId: sp, spendLimit: null }, [204]);
    eq(sql1(`select count(*) from fin."PartyPocketLimits" where "PartyAccountId" = '${party}' and "SponsorshipId" = '${sp}'`), '0', 'the cap is removed');
    await api('POST', `/api/spn/orders/${fits}/execute`, admin, { choice: 'Own', reason: null, accountId: null }, [204]);
    eq(charges(fits), '1:100.00', 'the order took his 100');
    let st = '';
    for (let i = 0; i < 20 && st === ''; i++) { st = docStatus(fits) ?? ''; if (st === '') await new Promise(r => setTimeout(r, 500)); }
    eq(st, '1', 'no account picked: Finance gets a Draft (through the outbox)');
  });

  await s.proof('20', 'the association has nothing in the order\'s fund', async () => {
    const start = today();
    const supplierId = (await api('POST', '/api/suppliers', admin, {
      nameAr: `KPROOF-كافل صندوق PTY ${f.tag}`, supplierType: 'DonorIndividual', phone: '0102' + String(Math.floor(Math.random() * 9e6) + 1e6),
      email: null, address: null, contactPerson: null, taxNumber: null, notes: 'KPROOF pty' }, [201])).id;
    const sp2 = (await api('POST', '/api/spn/sponsorships', admin, {
      type: 'Direct',
      sponsorship: { nameAr: `KPROOF-كفالة صندوق PTY ${f.tag}`, fundId: null, createFund: true, targetFamilies: null, startDate: start, endDate: null, notes: null },
      sponsor: { supplierId, share: 'Full', paysIn: 'Cash', durationTypeId: null, amount: null, startDate: start, endDate: null, notes: null },
    }, [201])).id;
    const fund = sql1(`select "FundId" from spn."Sponsorships" where "Id" = '${sp2}'`);
    await waitFor(() => sql1(`select "Id" from fin."Funds" where "Id" = '${fund}'`), 'the sponsorship fund');
    const n = (await api('POST', `/api/spn/families/${f.ids.beneficiary}/needs`, admin, {
      need: { beneficiaryId: null, needLineId: null, titleAr: `KPROOF صندوق PTY ${f.tag}`, kind: 'Repeating', nature: 'Cash', durationTypeId: monthly,
        dueDate: start, endDate: null, itemId: null, warehouseId: null, priceSource: 'Manual', notes: null },
      cost: { quantity: null, unitPrice: null, amount: 80 }, cashAlternative: null }, [201])).id;
    await api('POST', `/api/spn/needs/${n}/submit`, admin, undefined, [200]);
    await api('POST', `/api/spn/sponsorships/${sp2}/activate`, admin, undefined, [204]);
    await api('POST', `/api/spn/sponsorships/${sp2}/assignments`, admin, { needId: n, memberId: null, fromDate: start }, [201]);
    const member = (await api('GET', `/api/spn/sponsorships/${sp2}`, admin)).members[0].id;
    // Confirmed but not posted: the SPN fund figures see 80, the party ledger sees nothing.
    const pay = (await api('POST', `/api/spn/sponsorships/${sp2}/payments`, admin, { memberId: member, amount: 80, paidOn: start, reference: `KPROOF ${f.tag}`, notes: null }, [201])).id;
    await api('POST', `/api/spn/payments/${pay}/confirm`, admin, undefined, [204]);
    const list = await api('GET', `/api/spn/due?sponsorshipId=${sp2}`, admin);
    const row = list.rows.find((r) => r.needId === n) ?? fail('no due row');
    const o = (await api('POST', '/api/spn/orders', admin, { sponsorshipId: sp2, kind: 'Cash', rows: [{ assignmentId: row.assignmentId, day: row.day }],
      notes: `KPROOF pty ${f.tag}` }, [201])).id;
    await expectError('POST', `/api/spn/orders/${o}/execute`, admin, { choice: 'AssociationPaysRest', reason, accountId: null }, 409, 'Party.AssociationInsufficient');
    eq(status(o), '1', 'still Prepared');
    eq(charges(o), '0:0.00', 'no charge');
    assertParty('association short');
  });

  await s.proof('21', 'a payment confirmed with an account is posted at once', async () => {
    const pay = (await api('POST', `/api/spn/sponsorships/${sp}/payments`, admin, { memberId, amount: 70, paidOn: today(), reference: `KPROOF ${f.tag}`, notes: null }, [201])).id;
    const opts = await api('GET', `/api/spn/payments/${pay}/post-options`, admin);
    ok(opts.canPost === true && opts.accounts.some((a) => a.id === cash), 'the cash account is offered');
    await expectError('POST', `/api/spn/payments/${pay}/confirm`, im, { accountId: cash }, 403, 'Spn.PostNotPermitted');
    await api('POST', `/api/spn/payments/${pay}/confirm`, admin, { accountId: cash }, [204]);
    eq(docStatus(pay), '3', 'posted at once (Approved)');
    const doc = sql1(`select "Id" from fin."FinancialTransactions" where "SourceSponsorshipDocumentId" = '${pay}'`);
    eq(rows(doc), `1:1:1:70.00:${sp}`, 'sponsor Payment In 70 in the sponsorship pocket');
    await new Promise((res) => setTimeout(res, 4000));
    eq(docsFor(pay), '1', 'still one document after the outbox');
    assertParty('payment posted at once');
  });

  return s.results;
}
