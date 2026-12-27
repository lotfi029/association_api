// PTY (party accounts): the party ledger follows every posted money document, and per fund the cash equals the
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
//  22  (P4) a same-fund move: two Move rows sharing the move id, no document
//  23  (P4) a cross-fund move: one transfer posted at once with its move id and the two party rows
//  24  (P4) an over-move is 409 Party.PocketInsufficient with extensions.available; same pocket 400; a family is Party.NotSponsor
//  25  (P4) two moves at once that each fit alone: one 200, one 409, no 40P01 in the API log
//  26  (P4) the free pocket's fund changes only while the free pocket is empty (Party.FreeFundNotEmpty)
//  27  (P4) close: Party.NotZero until zero; closed = no move and no new money (Party.AccountClosed, the Draft stays)
//  28  (P4, rule 10) a reversal reopens a closed account
//  29  (P4, rule 10) a family with party movement can't be deleted: Beneficiary.InUse names «حساب أطراف PTY_…»
//  30  (P4, rule 10) a sponsor with party movement can't become a Vendor: Supplier.HasSponsorships names PTY_…
//  31  (P4, rule 10) merge: the merged family keeps its rows; no new money can reach it (the observable rule; see the proof)
//  32  (P4, rule 10) an inactive sponsor: new money refused at submit (Party.Inactive); moves and reversals allowed
//  33  (P4, rule 10) SPN paths with an inactive sponsor: payments stay Drafts (outbox: processed, no error); execute 409
//  34  (P5) the list: association once / only with no type, paging on a unique key, X-Total-Count after hasWaiting, facets
//  35  (P5) header, by-party and pockets agree; a party with no account shows at zero
//  36  (P5) statement: opening + rows = closing = Σ rows; counterparts (family helped / payer)
//  37  (P5) statement CSV: the formula guard; without Finance.Reports.Export 403
//  38  (P5) a Beneficiaries.Sponsorships.View-only reader: every party present, every amount null (never zero)
//  39  (P5) the transaction party filter and the detail's party lines
//  40  (P5) party-balances, association-money, family-received tie back to the ledger (+ CSV)
//  41  (rule 10) a feature can't be taken off a supplier type its suppliers still use (SupplierType.RuleInUse); restored in a finally
//  42  (close-out B) financeState on the SPN payment and order lists: Posted / Waiting / null; an inactive sponsor's payment = Waiting
//  43  (close-out C) the party list totals on the facets: the list's own filters, equal to the list rows' sums; null for a non-money reader
// Every money proof ends with fin_balance_check.sql AND fin_party_check.sql (0 rows each).
import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { api, eq, fail, familyBody, familyHead, log, ok, REPO, sql1, suite, today, userToken, waitFor } from './lib.mjs';
import { apiLogCount, assertBalanced, categoryId, concurrently, createAccount, employeeRefs, expectError, financeFixture, FUND, grantPermission, income, postSpnPayment, reverse, sqlScript, submit, fundOf } from './finlib.mjs';

export function assertParty(label) {
  assertBalanced(label);
  const problems = sqlScript(readFileSync(join(REPO, 'scripts', 'kproof', 'sql', 'fin_party_check.sql'), 'utf8'));
  if (problems) fail(`${label}: fin_party_check.sql returned rows:\n${problems}`);
  log(`  ${label}: fin_party_check.sql -> 0 rows`);
}

const rows = (txId) => sql1(`select coalesce(string_agg(a."PartyType" || ':' || e."Kind" || ':' || e."Direction" || ':' || e."Amount"
  || ':' || coalesce(e."SponsorshipId"::text, '-'), ',' order by a."PartyType", e."Direction"), '')
  from fin."PartyLedger" e join fin."PartyAccounts" a on a."Id" = e."PartyAccountId" where e."TransactionId" = '${txId}'`);

/** The sponsorship-only reader of proofs 37-38 (and the web's e2e/cloud/pty.mjs): a DEDICATED KPROOF employee with no role and
 * one per-user grant, Beneficiaries.Sponsorships.View - never a shared role user, whose permissions other proofs rely on.
 * Found by e-mail or created (idempotent); system access and its password come from userToken. */
async function sponsorshipReader(admin) {
  const email = 'kproof.ptyreader@local';
  const find = () => sql1(`select "Id", "UserName" from hr."AspNetUsers" where lower("Email") = '${email}' limit 1`);
  let row = find();
  if (!row) {
    const { department } = await employeeRefs(admin);
    await api('POST', '/api/employees', admin, {
      firstNameAr: 'KPROOF-PTY', lastNameAr: 'قارئ الكفالات', nationalId: '29001010199911', departmentId: department.id,
      hireDate: '2026-01-01', notes: 'KPROOF pty: Beneficiaries.Sponsorships.View only, no role', email,
    }, [201]);
    row = find() || fail('the reader was not created');
    log(`created the sponsorship-only reader ${row}`);
  }
  const [id, userName] = row.split(' | ');
  const user = { id, userName };
  await userToken(admin, user); // grants system access the first time (sets the kproof password)
  await grantPermission(admin, user, 'Beneficiaries.Sponsorships.View');
  return user;
}

export default async function pty(f) {
  const s = suite('pty');
  const { admin } = f.tokens;
  const fin = await financeFixture(f);
  const fm = fin.tokens.financemanager;
  const GEN = FUND.general();
  const cash = await createAccount(fm, { nameAr: `KPROOF-PTY خزينة ${f.tag}`, fundId: GEN, opening: 0 });

  await s.proof('1', 'the party ledger is insert-only', async () => {
    // A fresh database has no party row yet (the seed writes one only for existing cash), so the row trigger has nothing to
    // fire on: the statement-level TRUNCATE trigger is the proof there. Both run inside an explicit transaction that is
    // always rolled back: sqlScript is psql with ON_ERROR_STOP and no --single-transaction, so a refusal ends the session
    // (the open transaction is discarded) and, were the trigger missing, the trailing ROLLBACK undoes the statement.
    // lock_timeout keeps the ACCESS EXCLUSIVE request of TRUNCATE from waiting behind the running API.
    const before = sql1(`select count(*) from fin."PartyLedger"`);
    const empty = before === '0';
    let refused = false;
    try {
      sqlScript(empty
        ? `begin; set local lock_timeout = '5s'; truncate fin."PartyLedger"; rollback;`
        : `begin; update fin."PartyLedger" set "Amount" = "Amount" where "Id" = (select "Id" from fin."PartyLedger" limit 1); rollback;`);
    } catch (e) {
      // Only the trigger's own refusal counts (a lock timeout or any other error is not a proof).
      refused = /fin\.PartyLedger is insert-only/.test(`${e.stderr ?? ''}${e.message ?? ''}`);
      if (!refused) fail(`unexpected error: ${(e.stderr ?? e.message ?? '').toString().slice(0, 300)}`);
    }
    ok(refused, empty ? 'TRUNCATE on fin.PartyLedger refused (empty ledger)' : 'UPDATE on fin.PartyLedger refused');
    eq(sql1(`select count(*) from fin."PartyLedger"`), before, 'the party ledger is unchanged');
  });

  await s.proof('2', 'at most one association account; the invariant holds', async () => {
    // UX_PartyAccounts_Party (NULLS NOT DISTINCT) allows one association row. A fresh database with no cash has none yet: the
    // seed opens it only for existing cash, and the first association movement opens it (proof 3).
    const assoc = sql1(`select count(*) from fin."PartyAccounts" where "PartyType" = 3`);
    ok(assoc === '0' || assoc === '1', `at most one association account (${assoc})`);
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
      date: today(), amount: 300, accountId: cash, fundId: fundOf(cash), categoryId: categoryId('DONATIONS'), paymentMethod: null, sourceSupplierId: f.ids.donor,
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
      date: today(), amount: 120, accountId: cash, fundId: fundOf(cash), categoryId: categoryId('GENERAL-EXP'), paymentMethod: null, payeeSupplierId: null,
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
      need: { beneficiaryId: null, titleAr: `KPROOF مصروف PTY ${f.tag}`, kind: 'Repeating', nature: 'Cash', durationTypeId: monthly,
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
      need: { beneficiaryId: null, titleAr: `KPROOF ${title} PTY ${f.tag}`, kind: 'Repeating', nature: 'Cash', durationTypeId: monthly,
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

  // Fresh-database setup for 10-19: an order is created only for rows the SPN fund can fund (SpnDisbursement: the fund's
  // running balance, received - spent, advances a row its sponsor has not paid). On a long-lived database older spn runs
  // leave room in the General fund; a fresh one has only proof 8's 200, spent by proof 9. So ANOTHER KPROOF sponsor confirms
  // 1000 in the General fund (an SPN receipt; its Finance Draft is left unposted). It lands in that sponsor's pocket only,
  // never in ours - our sponsor's pockets stay empty, so 10-19 still prove the same pocket refusals.
  {
    const start = today();
    const other = (await api('POST', '/api/suppliers', admin, {
      nameAr: `KPROOF-كافل رصيد PTY ${f.tag}`, supplierType: 'DonorIndividual', phone: '0103' + String(Math.floor(Math.random() * 9e6) + 1e6),
      email: null, address: null, contactPerson: null, taxNumber: null, notes: 'KPROOF pty headroom' }, [201])).id;
    const spH = (await api('POST', '/api/spn/sponsorships', admin, {
      type: 'Direct',
      sponsorship: { nameAr: `KPROOF-كفالة رصيد PTY ${f.tag}`, fundId: GEN, createFund: false, targetFamilies: null, startDate: start, endDate: null, notes: null },
      sponsor: { supplierId: other, share: 'Full', paysIn: 'Cash', durationTypeId: null, amount: null, startDate: start, endDate: null, notes: null },
    }, [201])).id;
    const nH = (await api('POST', `/api/spn/families/${f.ids.beneficiary}/needs`, admin, {
      need: { beneficiaryId: null, titleAr: `KPROOF رصيد PTY ${f.tag}`, kind: 'Repeating', nature: 'Cash', durationTypeId: monthly,
        dueDate: start, endDate: null, itemId: null, warehouseId: null, priceSource: 'Manual', notes: null },
      cost: { quantity: null, unitPrice: null, amount: 10 }, cashAlternative: null }, [201])).id;
    await api('POST', `/api/spn/needs/${nH}/submit`, admin, undefined, [200]);
    await api('POST', `/api/spn/sponsorships/${spH}/activate`, admin, undefined, [204]);
    await api('POST', `/api/spn/sponsorships/${spH}/assignments`, admin, { needId: nH, memberId: null, fromDate: start }, [201]);
    const mH = (await api('GET', `/api/spn/sponsorships/${spH}`, admin)).members[0].id;
    const payH = (await api('POST', `/api/spn/sponsorships/${spH}/payments`, admin, { memberId: mH, amount: 1000, paidOn: start, reference: `KPROOF ${f.tag}`, notes: null }, [201])).id;
    await api('POST', `/api/spn/payments/${payH}/confirm`, admin, undefined, [204]);
    log('  setup: another sponsor confirmed 1000 in the General fund (SPN headroom for orders)');
  }

  let held; let second;
  await s.proof('10','an empty pocket refuses the order', async () => {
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
      need: { beneficiaryId: null, titleAr: `KPROOF صندوق PTY ${f.tag}`, kind: 'Repeating', nature: 'Cash', durationTypeId: monthly,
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

  // ---------------- P4: moves, free fund, close, rule 10 ----------------
  const KIT = FUND.kitchen();
  const kitCash = await createAccount(fm, { nameAr: `KPROOF-PTY خزينة مطبخ ${f.tag}`, fundId: KIT, opening: 0 });
  await submit(fm, await income(fm, { accountId: cash, amount: 2000 })); // room for the expenses below (association money)
  const partyOf = (supplierId) => sql1(`select "Id" from fin."PartyAccounts" where "PartyType" = 1 and "PartyId" = '${supplierId}'`);
  const pocket = (account, fund, sponsorship) => sql1(`select coalesce(sum(case when "Direction" = 1 then "Amount" else -"Amount" end), 0)::numeric(18,2)
    from fin."PartyLedger" where "PartyAccountId" = '${account}' and "FundId" = '${fund}' and "SponsorshipId" ${sponsorship ? `= '${sponsorship}'` : 'is null'}`);
  const accountStatus = (account) => sql1(`select "Status" from fin."PartyAccounts" where "Id" = '${account}'`);
  const txStatus = (id) => sql1(`select "Status" from fin."FinancialTransactions" where "Id" = '${id}'`);
  const move = (account, body, expected = [200]) => api('POST', `/api/finance/party-accounts/${account}/moves`, fm,
    { fromSponsorshipId: null, toSponsorshipId: null, date: null, fromAccountId: null, toAccountId: null, ...body }, expected);
  // A Direct sponsorship in the General fund with one monthly cash need for the fixture family; returns its ids.
  const sponsorWith = async (label, needAmount) => {
    const start = today();
    const supplier = (await api('POST', '/api/suppliers', admin, {
      nameAr: `KPROOF-كافل ${label} PTY ${f.tag}`, supplierType: 'DonorIndividual', phone: '0104' + String(Math.floor(Math.random() * 9e6) + 1e6),
      email: null, address: null, contactPerson: null, taxNumber: null, notes: 'KPROOF pty p4' }, [201])).id;
    const spId = (await api('POST', '/api/spn/sponsorships', admin, {
      type: 'Direct',
      sponsorship: { nameAr: `KPROOF-كفالة ${label} PTY ${f.tag}`, fundId: GEN, createFund: false, targetFamilies: null, startDate: start, endDate: null, notes: null },
      sponsor: { supplierId: supplier, share: 'Full', paysIn: 'Cash', durationTypeId: null, amount: null, startDate: start, endDate: null, notes: null },
    }, [201])).id;
    const needId = (await api('POST', `/api/spn/families/${f.ids.beneficiary}/needs`, admin, {
      need: { beneficiaryId: null, titleAr: `KPROOF ${label} PTY ${f.tag}`, kind: 'Repeating', nature: 'Cash', durationTypeId: monthly,
        dueDate: start, endDate: null, itemId: null, warehouseId: null, priceSource: 'Manual', notes: null },
      cost: { quantity: null, unitPrice: null, amount: needAmount }, cashAlternative: null }, [201])).id;
    await api('POST', `/api/spn/needs/${needId}/submit`, admin, undefined, [200]);
    await api('POST', `/api/spn/sponsorships/${spId}/activate`, admin, undefined, [204]);
    await api('POST', `/api/spn/sponsorships/${spId}/assignments`, admin, { needId, memberId: null, fromDate: start }, [201]);
    const member = (await api('GET', `/api/spn/sponsorships/${spId}`, admin)).members[0].id;
    return { supplier, sp: spId, need: needId, member };
  };
  // A payment of `amount`, confirmed and posted at once into the sponsorship's pocket; returns the payment id.
  const paid = async (x, amount) => {
    const pay = (await api('POST', `/api/spn/sponsorships/${x.sp}/payments`, admin, { memberId: x.member, amount, paidOn: today(), reference: `KPROOF ${f.tag}`, notes: null }, [201])).id;
    await api('POST', `/api/spn/payments/${pay}/confirm`, admin, { accountId: cash }, [204]);
    return pay;
  };
  const social = (await api('POST', '/api/social-statuses', admin, { nameAr: `KPROOF-حالة PTY ${f.tag}` })).id;
  const caseType = (await api('POST', '/api/case-types', admin, { nameAr: `KPROOF-نوع PTY ${f.tag}` })).id;
  const docOf = (source) => sql1(`select "Id" from fin."FinancialTransactions" where "SourceSponsorshipDocumentId" = '${source}'`);

  let s1; let p1; let pay1;
  await s.proof('22', 'a same-fund move: two Move rows sharing the move id, no document; the invariant holds', async () => {
    s1 = await sponsorWith('نقل', 50);
    pay1 = await paid(s1, 300);
    p1 = partyOf(s1.supplier) || fail('no party account after the posted payment');
    const r = await move(p1, { fromFundId: GEN, fromSponsorshipId: s1.sp, toFundId: GEN, amount: 100 });
    eq(r.transferId, null, 'no money document for a same-fund move');
    eq(Number(r.fromBalance).toFixed(2), '200.00', 'the sponsorship pocket 300 -> 200');
    eq(Number(r.toBalance).toFixed(2), '100.00', 'the free pocket 0 -> 100');
    eq(sql1(`select count(*) || ':' || string_agg(distinct "Kind"::text, ',') || ':' || count(distinct "Direction")
      from fin."PartyLedger" where "MoveId" = '${r.moveId}' and "TransactionId" is null`), '2:9:2', 'two Move rows (Out + In) with one move id');
    assertParty('same-fund move');
  });

  await s.proof('23', 'a cross-fund move: one transfer posted at once with its move id and the two party rows', async () => {
    const r = await move(p1, { fromFundId: GEN, toFundId: KIT, amount: 60 });
    ok(r.transferId && r.transferNumber, `a transfer ${r.transferNumber}`);
    eq(txStatus(r.transferId), '3', 'the transfer is posted (Approved)');
    eq(sql1(`select "PartyMoveId" from fin."FinancialTransactions" where "Id" = '${r.transferId}'`), r.moveId, 'the transfer carries the move id');
    eq(rows(r.transferId), '1:9:1:60.00:-,1:9:2:60.00:-', 'sponsor Move In 60 (Kitchen fund) and Out 60 (General fund); no association row');
    eq(pocket(p1, GEN, null), '40.00', 'free pocket in the General fund 100 -> 40');
    eq(pocket(p1, KIT, null), '60.00', 'free pocket in the Kitchen fund 0 -> 60');
    assertParty('cross-fund move');
  });

  await s.proof('24', 'an over-move is refused with the available amount; same pocket 400; a family account is not a sponsor', async () => {
    const body = await expectError('POST', `/api/finance/party-accounts/${p1}/moves`, fm, { fromFundId: GEN, fromSponsorshipId: s1.sp, toFundId: GEN,
      toSponsorshipId: null, amount: 500, date: null, fromAccountId: null, toAccountId: null }, 409, 'Party.PocketInsufficient');
    eq(Number(body.available).toFixed(2), '200.00', 'extensions.available = the sponsorship pocket (200)');
    await expectError('POST', `/api/finance/party-accounts/${p1}/moves`, fm, { fromFundId: GEN, fromSponsorshipId: s1.sp, toFundId: GEN,
      toSponsorshipId: s1.sp, amount: 10, date: null, fromAccountId: null, toAccountId: null }, 400, 'Party.MoveSamePocket');
    const family = sql1(`select "Id" from fin."PartyAccounts" where "PartyType" = 2 and "PartyId" = '${f.ids.beneficiary}'`) || fail('no family account');
    await expectError('POST', `/api/finance/party-accounts/${family}/moves`, fm, { fromFundId: GEN, fromSponsorshipId: null, toFundId: GEN,
      toSponsorshipId: s1.sp, amount: 10, date: null, fromAccountId: null, toAccountId: null }, 409, 'Party.NotSponsor');
    assertParty('refused moves');
  });

  await s.proof('25', 'two moves at once that each fit alone: one 200, one 409, no deadlock', async () => {
    const deadlocks = process.env.AMS_API_LOG ? apiLogCount('40P01') : null;
    const go = () => () => fetch(`${process.env.AMS_API_URL ?? 'http://localhost:5280'}/api/finance/party-accounts/${p1}/moves`, {
      method: 'POST', headers: { Authorization: `Bearer ${fm}`, 'Content-Type': 'application/json' },
      body: JSON.stringify({ fromFundId: GEN, fromSponsorshipId: s1.sp, toFundId: GEN, toSponsorshipId: null, amount: 150, date: null, fromAccountId: null, toAccountId: null }),
    }).then((r) => r.status);
    const codes = (await concurrently(go(), go())).sort();
    eq(codes.join(','), '200,409', 'one moved, one refused');
    if (deadlocks !== null) eq(apiLogCount('40P01'), deadlocks, 'no 40P01 in the API log');
    eq(pocket(p1, GEN, s1.sp), '50.00', 'the sponsorship pocket 200 -> 50, never below zero');
    assertParty('concurrent moves');
  });

  await s.proof('26', 'the free pocket\'s fund changes only while the free pocket is empty', async () => {
    await expectError('PUT', `/api/finance/party-accounts/${p1}/free-fund`, fm, { fundId: KIT }, 409, 'Party.FreeFundNotEmpty');
    await move(p1, { fromFundId: GEN, toFundId: GEN, toSponsorshipId: s1.sp, amount: Number(pocket(p1, GEN, null)) });
    eq(pocket(p1, GEN, null), '0.00', 'the General free pocket is emptied');
    await api('PUT', `/api/finance/party-accounts/${p1}/free-fund`, fm, { fundId: KIT }, [204]);
    eq(sql1(`select "FreeFundId" from fin."PartyAccounts" where "Id" = '${p1}'`), KIT, 'the free pocket is now in the Kitchen fund');
    assertParty('free fund');
  });

  await s.proof('27', 'close: refused while not zero; at zero it closes; no move and no new money afterwards', async () => {
    await expectError('POST', `/api/finance/party-accounts/${p1}/close`, fm, undefined, 409, 'Party.NotZero');
    await move(p1, { fromFundId: KIT, toFundId: GEN, toSponsorshipId: s1.sp, amount: 60 }); // all of it back where it was paid in
    eq(pocket(p1, GEN, s1.sp), '300.00', 'the sponsorship pocket holds the whole 300 again');
    const rev = await reverse(fm, docOf(pay1));
    await submit(fm, rev);
    eq(pocket(p1, GEN, s1.sp), '0.00', 'the payment reversed: the pocket is zero');
    await api('POST', `/api/finance/party-accounts/${p1}/close`, fm, undefined, [204]);
    eq(accountStatus(p1), '2', 'Closed');
    await expectError('POST', `/api/finance/party-accounts/${p1}/moves`, fm, { fromFundId: GEN, fromSponsorshipId: s1.sp, toFundId: GEN,
      toSponsorshipId: null, amount: 1, date: null, fromAccountId: null, toAccountId: null }, 409, 'Party.AccountClosed');
    const gift = (await api('POST', '/api/finance/incomes', fm, {
      date: today(), amount: 25, accountId: cash, fundId: fundOf(cash), categoryId: categoryId('DONATIONS'), paymentMethod: null, sourceSupplierId: s1.supplier,
      sourceText: null, reference: null, notes: 'KPROOF', kitchenId: null, seasonId: null }, [201])).id;
    await expectError('POST', `/api/finance/transactions/${gift}/submit`, fm, undefined, 409, 'Party.AccountClosed');
    eq(txStatus(gift), '1', 'the donation stays a Draft');
    assertParty('closed account');
  });

  await s.proof('28', 'a reversal reopens a closed account (a reversal is the only undo and is never refused for the party\'s state)', async () => {
    const s2 = await sponsorWith('إعادة فتح', 100);
    await paid(s2, 100);
    const p2 = partyOf(s2.supplier);
    const list = await api('GET', `/api/spn/due?sponsorshipId=${s2.sp}`, admin);
    const row = list.rows.find((r) => r.needId === s2.need) ?? fail('no due row');
    const o = (await api('POST', '/api/spn/orders', admin, { sponsorshipId: s2.sp, kind: 'Cash', rows: [{ assignmentId: row.assignmentId, day: row.day }],
      notes: `KPROOF pty ${f.tag}` }, [201])).id;
    await api('POST', `/api/spn/orders/${o}/execute`, admin, { choice: 'Own', reason: null, accountId: cash }, [204]);
    const expense = docOf(o) || fail('no order expense');
    eq(txStatus(expense), '3', 'the order expense is posted at once');
    eq(pocket(p2, GEN, s2.sp), '0.00', 'the order spent the whole pocket');
    await api('POST', `/api/finance/party-accounts/${p2}/close`, fm, undefined, [204]);
    eq(accountStatus(p2), '2', 'Closed');
    const rev = await reverse(fm, expense);
    await submit(fm, rev);
    eq(txStatus(rev), '3', 'the reversal is posted');
    eq(accountStatus(p2), '1', 'the account is Active again');
    eq(pocket(p2, GEN, s2.sp), '100.00', 'the pocket holds the money again');
    ok(rows(rev).includes(`1:10:1:100.00:${s2.sp}`), `sponsor Reversal In 100 (${rows(rev)})`);
    assertParty('reversal reopens');
  });

  await s.proof('29', 'a family with party movement cannot be deleted: Beneficiary.InUse names its party account', async () => {
    const fam = (await api('POST', '/api/families', admin, familyBody({ fullNameAr: `KPROOF-أسرة حذف PTY ${f.tag}`, socialStatusId: social,
      caseTypeIds: [caseType], head: familyHead(`KPROOF-أسرة حذف PTY ${f.tag}`) }))).id;
    const e = (await api('POST', '/api/finance/expenses', fm, {
      date: today(), amount: 30, accountId: cash, fundId: fundOf(cash), categoryId: categoryId('GENERAL-EXP'), paymentMethod: null, payeeSupplierId: null,
      payeeFamilyId: fam, payeeText: null, reference: null, notes: 'KPROOF', kitchenId: null, seasonId: null, productionOrderId: null }, [201])).id;
    await submit(fm, e);
    const number = sql1(`select "Number" from fin."PartyAccounts" where "PartyType" = 2 and "PartyId" = '${fam}'`) || fail('no family party account');
    await api('PUT', `/api/families/${fam}/active`, admin, { isActive: false }, [204]);
    const body = await expectError('DELETE', `/api/families/${fam}`, admin, undefined, 409, 'Beneficiary.InUse');
    ok((body.usages ?? []).some((u) => u.kindAr === `حساب أطراف ${number}` && u.count === 1), `the usages list «حساب أطراف ${number}: 1»`);
    eq(sql1(`select count(*) from ben."Families" where "Id" = '${fam}'`), '1', 'the family is still there');
  });

  await s.proof('30', 'a sponsor with party movement cannot become a Vendor: Supplier.HasSponsorships names his PTY_ account', async () => {
    // The fixture donor gave a Donation in proof 4 and has no sponsorship: only the party ledger names him.
    const number = sql1(`select "Number" from fin."PartyAccounts" where "PartyType" = 1 and "PartyId" = '${f.ids.donor}'`) || fail('no donor account');
    const name = sql1(`select "NameAr" from sup."Suppliers" where "Id" = '${f.ids.donor}'`);
    const body = await expectError('PUT', `/api/suppliers/${f.ids.donor}`, admin, { nameAr: name, supplierType: 'Vendor', phone: null, email: null,
      address: null, contactPerson: null, taxNumber: null, notes: null }, 409, 'Supplier.HasSponsorships');
    ok(JSON.stringify(body).includes(number), `the refusal names ${number}`);
    eq(sql1(`select t."Code" from sup."Suppliers" s join sup."SupplierTypes" t on t."Id" = s."SupplierTypeId" where s."Id" = '${f.ids.donor}'`), 'DonorIndividual',
      'the type is unchanged');
  });

  await s.proof('31', 'merge (rule 10): a merged family keeps its rows; no new money can reach it (path recorded)', async () => {
    // Path used: none can post new money to a merged family - the expense payee guard refuses an inactive family at create
    // (Finance.BeneficiaryInactive), the merge refuses pending payee documents, open loans and live sponsorship needs. So the
    // survivor-first resolution in PartyLedgerWriter is defensive; this proof asserts what is observable (recorded as a gap).
    const mk = async (label) => {
      const id = (await api('POST', '/api/families', admin, familyBody({ fullNameAr: `KPROOF-${label} PTY ${f.tag}`, socialStatusId: social,
        caseTypeIds: [caseType], head: familyHead(`KPROOF-${label} PTY ${f.tag}`) }))).id;
      return { id, head: sql1(`select "Id" from ben."Beneficiaries" where "FamilyId" = '${id}' and "IsHead"`) };
    };
    const a = await mk('دمج مصدر');
    const b = await mk('دمج هدف');
    const e = (await api('POST', '/api/finance/expenses', fm, {
      date: today(), amount: 40, accountId: cash, fundId: fundOf(cash), categoryId: categoryId('GENERAL-EXP'), paymentMethod: null, payeeSupplierId: null,
      payeeFamilyId: a.id, payeeText: null, reference: null, notes: 'KPROOF', kitchenId: null, seasonId: null, productionOrderId: null }, [201])).id;
    await submit(fm, e);
    const accountA = sql1(`select "Id" from fin."PartyAccounts" where "PartyType" = 2 and "PartyId" = '${a.id}'`) || fail('no account for A');
    const before = sql1(`select count(*) from fin."PartyLedger" where "PartyAccountId" = '${accountA}'`);
    await api('POST', `/api/families/${a.id}/merge`, admin, { intoFamilyId: b.id, relations: [{ beneficiaryId: a.head, relation: 'Brother' }],
      reasonKind: 'Other', reasonText: 'KPROOF pty دمج' }, [204]);
    eq(sql1(`select coalesce("MergedIntoId"::text, '-') from ben."Families" where "Id" = '${a.id}'`), b.id, 'A is merged into B');
    eq(sql1(`select count(*) from fin."PartyLedger" where "PartyAccountId" = '${accountA}'`), before, 'A keeps its party rows (BR-007)');
    await expectError('POST', '/api/finance/expenses', fm, {
      date: today(), amount: 5, accountId: cash, fundId: fundOf(cash), categoryId: categoryId('GENERAL-EXP'), paymentMethod: null, payeeSupplierId: null,
      payeeFamilyId: a.id, payeeText: null, reference: null, notes: 'KPROOF', kitchenId: null, seasonId: null, productionOrderId: null },
      409, 'Finance.BeneficiaryInactive');
    eq(sql1(`select count(*) from fin."PartyAccounts" where "PartyType" = 2 and "PartyId" = '${b.id}'`), '0', 'nothing was attributed to B either');
    assertParty('merge');
  });

  let s3; let p3; let draftBefore; let order3;
  await s.proof('32', 'an inactive sponsor: new money refused at submit; moves and reversals still allowed', async () => {
    s3 = await sponsorWith('موقوف', 70);
    const big = await paid(s3, 200);
    await paid(s3, 50);
    p3 = partyOf(s3.supplier);
    // Prepared while active: a donation Draft, a payment (confirmed after), and an order (executed after).
    draftBefore = (await api('POST', '/api/finance/incomes', fm, {
      date: today(), amount: 15, accountId: cash, fundId: fundOf(cash), categoryId: categoryId('DONATIONS'), paymentMethod: null, sourceSupplierId: s3.supplier,
      sourceText: null, reference: null, notes: 'KPROOF', kitchenId: null, seasonId: null }, [201])).id;
    const list = await api('GET', `/api/spn/due?sponsorshipId=${s3.sp}`, admin);
    const row = list.rows.find((r) => r.needId === s3.need) ?? fail('no due row');
    order3 = (await api('POST', '/api/spn/orders', admin, { sponsorshipId: s3.sp, kind: 'Cash', rows: [{ assignmentId: row.assignmentId, day: row.day }],
      notes: `KPROOF pty ${f.tag}` }, [201])).id;
    await api('PUT', `/api/suppliers/${s3.supplier}/active`, admin, { isActive: false }, [204]);
    await expectError('POST', `/api/finance/transactions/${draftBefore}/submit`, fm, undefined, 409, 'Party.Inactive');
    eq(txStatus(draftBefore), '1', 'the donation stays a Draft');
    await move(p3, { fromFundId: GEN, fromSponsorshipId: s3.sp, toFundId: GEN, amount: 50 });
    eq(pocket(p3, GEN, null), '50.00', 'an inactive sponsor may still move his own money');
    const rev = await reverse(fm, docOf(big));
    await submit(fm, rev);
    eq(txStatus(rev), '3', 'the reversal of his payment is posted');
    eq(pocket(p3, GEN, s3.sp), '0.00', 'the sponsorship pocket 200 -> 0');
    assertParty('inactive sponsor');
  });

  await s.proof('33', 'SPN paths with an inactive sponsor: payments kept as Drafts (never a retry loop), the order refused', async () => {
    // (a) confirmed WITH an account: 204, the document stays a Draft (Waiting), no party row.
    const payA = (await api('POST', `/api/spn/sponsorships/${s3.sp}/payments`, admin, { memberId: s3.member, amount: 20, paidOn: today(), reference: `KPROOF ${f.tag}`, notes: null }, [201])).id;
    await api('POST', `/api/spn/payments/${payA}/confirm`, admin, { accountId: cash }, [204]);
    const docA = docOf(payA) || fail('no document for the payment');
    eq(txStatus(docA), '1', 'post at once fell back to a Draft');
    eq(rows(docA), '', 'no party row');
    // (b) confirmed WITHOUT an account: the outbox Draft is made, the message is processed once, with no error.
    const payB = (await api('POST', `/api/spn/sponsorships/${s3.sp}/payments`, admin, { memberId: s3.member, amount: 30, paidOn: today(), reference: `KPROOF ${f.tag}`, notes: null }, [201])).id;
    await api('POST', `/api/spn/payments/${payB}/confirm`, admin, undefined, [204]);
    const docB = await waitFor(() => docOf(payB), 'the outbox Draft');
    eq(txStatus(docB), '1', 'the outbox made a Draft');
    eq(sql1(`select count(*) || ':' || count(*) filter (where processed_utc is not null and error is null) from shared.outbox_messages
      where type like '%SponsorPaymentConfirmed%' and content->>'paymentId' = '${payB}'`), '1:1', 'one message, processed, no error');
    // (c) submitting either Draft is refused while he is inactive (the outbox Draft gets its account first, as in Finance).
    const d = await api('GET', `/api/finance/transactions/${docB}`, fm);
    await api('PUT', `/api/finance/transactions/${docB}`, fm, {
      date: d.date, amount: d.amount, accountId: cash, categoryId: d.categoryId, paymentMethod: null, sourceSupplierId: d.sourceSupplierId,
      sourceText: d.sourceText, payeeSupplierId: null, payeeFamilyId: null, payeeText: null, reference: d.reference, notes: d.notes,
      fromAccountId: null, toAccountId: null }, [204]);
    for (const d of [docA, docB]) {
      await expectError('POST', `/api/finance/transactions/${d}/submit`, fm, undefined, 409, 'Party.Inactive');
      eq(txStatus(d), '1', 'still a Draft');
    }
    // (d) an order that spends for him is refused, nothing written.
    await expectError('POST', `/api/spn/orders/${order3}/execute`, admin, { choice: 'Own', reason: null, accountId: null }, 409, 'Party.Inactive');
    eq(charges(order3), '0:0.00', 'no charge');
    eq(docsFor(order3), '0', 'no Finance document');
    assertParty('inactive sponsor, SPN');
  });

  // ---------------- P5: reads, statement, reports, party filter ----------------
  const API = process.env.AMS_API_URL ?? 'http://localhost:5280';
  const withTotal = async (path, token) => {
    const r = await fetch(`${API}${path}`, { headers: { Authorization: `Bearer ${token}` } });
    if (r.status !== 200) fail(`GET ${path} -> ${r.status}`);
    return { rows: await r.json(), total: Number(r.headers.get('x-total-count')) };
  };
  const PA = '/api/finance/party-accounts';
  const balanceOf = (account) => sql1(`select coalesce(sum(case when "Direction" = 1 then "Amount" else -"Amount" end), 0)::numeric(18,2)
    from fin."PartyLedger" where "PartyAccountId" = '${account}'`);
  const s2Supplier = sql1(`select "Id" from sup."Suppliers" where "NameAr" = 'KPROOF-كافل إعادة فتح PTY ${f.tag}'`) || fail('no s2 sponsor');
  const p2 = partyOf(s2Supplier);
  const money = (v) => (v === null || v === undefined ? v : Number(v).toFixed(2));

  await s.proof('34', 'the party list: association once and only with no type; paging stable on a unique key; totals after hasWaiting; facets agree', async () => {
    const all = await withTotal(PA, fm);
    eq(all.total, all.rows.length, 'no page: the whole list, X-Total-Count = its length');
    eq(all.rows.filter((r) => r.partyType === 'Association').length, 1, 'the association row once with no type');
    const sponsorsOnly = await withTotal(`${PA}?type=Sponsor`, fm);
    eq(sponsorsOnly.rows.filter((r) => r.partyType === 'Association').length, 0, 'no association row with type=Sponsor');
    eq(sponsorsOnly.total, all.rows.filter((r) => r.partyType === 'Sponsor').length, 'type=Sponsor counts the sponsors only (association not counted)');
    const p0 = await withTotal(`${PA}?type=Sponsor&page=0&pageSize=5`, fm);
    const p1 = await withTotal(`${PA}?type=Sponsor&page=1&pageSize=5`, fm);
    eq(p0.total, sponsorsOnly.total, 'paged X-Total-Count = the unpaged count');
    const key = (r) => `${r.partyType}:${r.partyId}`;
    ok(!p1.rows.some((r) => p0.rows.map(key).includes(key(r))), 'pages 0 and 1 share no row');
    eq([...p0.rows, ...p1.rows].map(key).join('|'), sponsorsOnly.rows.slice(0, 10).map(key).join('|'), 'pages 0+1 = the first 10 of the unpaged list, same order');
    const waiting = await withTotal(`${PA}?hasWaiting=true&page=0&pageSize=500`, fm);
    ok(waiting.rows.every((r) => r.hasWaiting === true), 'hasWaiting=true keeps only parties with waiting lines');
    eq(waiting.total, all.rows.filter((r) => r.hasWaiting).length, 'X-Total-Count counts after the hasWaiting filter');
    ok(waiting.rows.some((r) => r.partyId === s3.supplier), 'the inactive sponsor\'s Drafts make him waiting');
    const facets = await api('GET', `${PA}/facets`, fm);
    eq(facets.total, all.rows.length, 'facets total = the list');
    for (const t of ['Sponsor', 'Family', 'Association']) {
      eq(facets.facets.type[t], all.rows.filter((r) => r.partyType === t).length, `facet type ${t} = the list's ${t} rows`);
    }
    eq(facets.facets.hasWaiting.true, waiting.total, 'facet hasWaiting=true = the filtered total');
    const row = all.rows.find((r) => r.id === p2) ?? fail('s2 not in the list');
    eq(money(row.balance), balanceOf(p2), 'a row\'s balance = Σ its party rows');
  });

  await s.proof('35', 'header, by-party and pockets agree; a party with no account shows at zero', async () => {
    const head = await api('GET', `${PA}/${p2}`, fm);
    const byParty = await api('GET', `${PA}/by-party?type=Sponsor&partyId=${s2Supplier}`, fm);
    eq(byParty.id, p2, 'by-party finds the account');
    eq(money(head.balance), balanceOf(p2), 'header balance = Σ rows');
    eq(money(byParty.balance), money(head.balance), 'by-party = header');
    eq(money(Number(head.totalIn) - Number(head.totalOut)), money(head.balance), 'in − out = balance');
    const pockets = await api('GET', `${PA}/${p2}/pockets`, fm);
    eq(money(pockets.reduce((a, p) => a + Number(p.balance), 0)), money(head.balance), 'Σ pockets = balance');
    ok(pockets.some((p) => p.sponsorshipNumber && p.fundNameAr), 'a sponsorship pocket carries its number and fund name');
    const fresh = (await api('POST', '/api/suppliers', admin, { nameAr: `KPROOF-كافل بلا حساب PTY ${f.tag}`, supplierType: 'DonorIndividual',
      phone: null, email: null, address: null, contactPerson: null, taxNumber: null, notes: 'KPROOF pty p5' }, [201])).id;
    const zero = await api('GET', `${PA}/by-party?type=Sponsor&partyId=${fresh}`, fm);
    eq(`${zero.id}|${zero.number}|${money(zero.balance)}`, 'null|null|0.00', 'no account yet: id and number null, balance 0');
    const listed = (await api('GET', `${PA}?type=Sponsor&search=${encodeURIComponent('بلا حساب PTY ' + f.tag)}`, fm));
    eq(listed.length === 1 && listed[0].id === null && money(listed[0].balance) === '0.00', true, 'the list shows him at zero');
    await api('GET', `${PA}/by-party?type=Association`, fm);
  });

  await s.proof('36', 'statement: opening + rows = closing = the pocket sum; the counterpart names the family helped / the payer', async () => {
    const st = await api('GET', `${PA}/${p2}/statement?from=${today()}&to=${today()}`, fm);
    const net = st.rows.reduce((a, r) => a + Number(r.in ?? 0) - Number(r.out ?? 0), 0);
    eq(money(Number(st.opening) + net), money(st.closing), 'opening + Σ(in − out) = closing');
    eq(money(st.closing), balanceOf(p2), 'closing = Σ the account\'s rows (all dated today)');
    eq(money(st.rows.at(-1).running), money(st.closing), 'the last running balance = closing');
    const famName = sql1(`select "NameAr" from ben."Families" where "Id" = '${f.ids.beneficiary}'`);
    ok(st.rows.some((r) => r.kind === 'Spending' && r.counterpartNameAr === famName), `the order's Spending row names the family «${famName}»`);
    const famAccount = sql1(`select "Id" from fin."PartyAccounts" where "PartyType" = 2 and "PartyId" = '${f.ids.beneficiary}'`);
    const fs2 = await api('GET', `${PA}/${famAccount}/statement`, fm);
    ok(fs2.rows.some((r) => r.kind === 'Received' && r.counterpartNameAr), 'a family Received row names who paid');
  });

  const sponsorOnly = await sponsorshipReader(admin);
  const so = await userToken(admin, sponsorOnly);

  await s.proof('37', 'statement CSV: the formula guard; no Reports.Export is 403', async () => {
    const formula = (await api('POST', '/api/suppliers', admin, { nameAr: `=KPROOF-كافل CSV PTY ${f.tag}`, supplierType: 'DonorIndividual',
      phone: null, email: null, address: null, contactPerson: null, taxNumber: null, notes: 'KPROOF pty p5' }, [201])).id;
    const gift = (await api('POST', '/api/finance/incomes', fm, {
      date: today(), amount: 12, accountId: cash, fundId: fundOf(cash), categoryId: categoryId('DONATIONS'), paymentMethod: null, sourceSupplierId: formula,
      sourceText: null, reference: null, notes: 'KPROOF', kitchenId: null, seasonId: null }, [201])).id;
    await submit(fm, gift);
    const acct = partyOf(formula);
    const r = await fetch(`${API}${PA}/${acct}/statement?format=csv`, { headers: { Authorization: `Bearer ${fm}` } });
    eq(r.status, 200, 'CSV 200');
    const text = await r.text();
    ok(text.includes(`'=KPROOF-كافل CSV PTY`), 'the formula-looking name starts with an apostrophe');
    ok(text.includes('تبرع'), 'the kind is the Arabic word');
    await expectError('GET', `${PA}/${acct}/statement?format=csv`, so, undefined, 403, 'Report.ExportNotPermitted');
  });

  await s.proof('38', 'a Sponsorships.View-only reader: every party present (no fund scope), every amount null - never zero', async () => {
    await expectError('GET', '/api/finance/transactions', so, undefined, 403, undefined);
    const list = await api('GET', `${PA}?type=Sponsor`, so);
    const row = list.find((r) => r.id === p2) ?? fail('the sponsor is missing for the redacted reader');
    eq(`${row.balance}|${row.waiting}`, 'null|null', 'list amounts null');
    const head = await api('GET', `${PA}/by-party?type=Sponsor&partyId=${s2Supplier}`, so);
    eq(`${head.balance}|${head.totalIn}|${head.totalOut}|${head.waiting}`, 'null|null|null|null', 'header amounts null');
    const pockets = await api('GET', `${PA}/${p2}/pockets`, so);
    ok(pockets.length > 0 && pockets.every((p) => p.balance === null && p.waiting === null && p.spendLimit === null), 'pockets listed, amounts null');
    const st = await api('GET', `${PA}/${p2}/statement`, so);
    ok(st.rows.length > 0 && st.opening === null && st.closing === null && st.rows.every((x) => x.in === null && x.out === null && x.running === null),
      'statement rows listed, amounts null');
    await expectError('GET', '/api/finance/reports/party-balances', so, undefined, 403, undefined);
  });

  await s.proof('39', 'the transaction party filter returns only that party\'s documents; the detail carries its party lines', async () => {
    const page = await api('GET', `/api/finance/transactions?partyType=Sponsor&partyId=${s2Supplier}&size=200`, fm);
    ok(page.items.length > 0 && page.items.every((t) => t.party?.id === s2Supplier && t.party.type === 'Sponsor'), 'every row is his');
    const ids = sql1(`select string_agg(distinct "TransactionId"::text, ',') from fin."PartyLedger" where "PartyAccountId" = '${p2}' and "TransactionId" is not null`).split(',');
    ok(ids.every((id) => page.items.some((t) => t.id === id)), 'every document with his party rows is listed');
    eq(page.totalCount, page.items.length, 'the total counts the filtered rows');
    await expectError('GET', `/api/finance/transactions?partyType=Sponsor`, fm, undefined, 400, undefined);
    const detail = await api('GET', `/api/finance/transactions/${ids[0]}`, fm);
    ok(detail.partyLines?.length > 0 && detail.partyLines.every((l) => l.posted === true), 'a posted document lists its party rows');
  });

  await s.proof('40', 'reports tie back to the ledger: party-balances, association-money, family-received (+ CSV)', async () => {
    const pb = await api('GET', '/api/finance/reports/party-balances?type=Sponsor', fm);
    eq(money(pb.lines.filter((l) => l.accountId === p2).reduce((a, l) => a + Number(l.balance), 0)), balanceOf(p2), 'his lines = his balance');
    eq(money(pb.total), money(pb.lines.reduce((a, l) => a + Number(l.balance), 0)), 'total = Σ lines');
    const am = await api('GET', '/api/finance/reports/association-money', fm);
    const assoc = sql1(`select coalesce(sum(case when e."Direction" = 1 then e."Amount" else -e."Amount" end), 0)::numeric(18,2)
      from fin."PartyLedger" e join fin."PartyAccounts" a on a."Id" = e."PartyAccountId" where a."PartyType" = 3 and e."FundId" = '${GEN}'`);
    eq(money(am.lines.find((l) => l.fundId === GEN)?.balance), assoc, 'the General fund line = the association pocket');
    const fr = await api('GET', `/api/finance/reports/family-received?familyId=${f.ids.beneficiary}`, fm);
    const first = `${today().slice(0, 8)}01`;
    const received = sql1(`select coalesce(sum(case when e."Direction" = 1 then e."Amount" else -e."Amount" end), 0)::numeric(18,2)
      from fin."PartyLedger" e join fin."PartyAccounts" a on a."Id" = e."PartyAccountId"
      where a."PartyType" = 2 and a."PartyId" = '${f.ids.beneficiary}' and e."Kind" in (5, 10) and e."Date" between '${first}' and '${today()}'`);
    eq(money(fr.total), received, 'family-received total = Σ Received (less reversals) this month');
    ok(fr.lines.some((l) => l.payerType === 'Sponsor'), 'a sponsor is named as payer');
    const csv = await fetch(`${API}/api/finance/reports/party-balances?format=csv`, { headers: { Authorization: `Bearer ${fm}` } });
    eq(csv.status, 200, 'party-balances CSV 200');
    ok((await csv.text()).includes('أرصدة الكفلاء'), 'the CSV has its Arabic title');
  });

  // ---------------- the supplier-type rule (rule 10 follow-up) ----------------
  await s.proof('41', 'a feature cannot be taken off a supplier type its suppliers still use (SupplierType.RuleInUse); the rule is always restored', async () => {
    const RULE = '/api/suppliers/type-rules/Sponsorship';
    const rule = async () => (await api('GET', '/api/suppliers/type-rules', admin)).find((r) => r.feature === 'Sponsorship') ?? fail('no Sponsorship rule');
    const sorted = (ids) => [...ids].sort().join(',');
    const original = (await rule()).supplierTypeIds;
    const donorType = sql1(`select "SupplierTypeId" from sup."Suppliers" where "Id" = '${f.ids.donor}'`);
    const number = sql1(`select "Number" from fin."PartyAccounts" where "PartyType" = 1 and "PartyId" = '${f.ids.donor}'`) || fail('no donor account');
    ok(original.includes(donorType), 'the type of the fixture donor is in the Sponsorship rule');
    // The proof edits the real rule: whatever happens below (a refusal, a crash, the fail-first run that really removes the
    // type), the finally puts the original rule back and reads it back.
    try {
      const t0 = Date.now();
      const body = await expectError('PUT', RULE, admin, { supplierTypeIds: original.filter((id) => id !== donorType) }, 409, 'SupplierType.RuleInUse');
      log(`  the refused check took ${Date.now() - t0} ms for ${(body.numbers ?? []).length} numbers`);
      ok((body.numbers ?? []).includes(number), `the numbers extension names ${number}`);
      eq(body.numbers.join(','), [...new Set(body.numbers)].sort().join(','), 'numbers are distinct and sorted');
      ok(body.numbers.length > 20 ? String(body.detail).includes('غيرها') : !String(body.detail).includes('غيرها'),
        `the message lists at most 20 (${body.numbers.length} in use)`);
      eq(sorted((await rule()).supplierTypeIds), sorted(original), 'the rule is unchanged');
      const unused = (await api('POST', '/api/suppliers/types', admin, { nameAr: `KPROOF-نوع قاعدة PTY ${f.tag}`, sortOrder: null }, [201])).id;
      await api('PUT', RULE, admin, { supplierTypeIds: [...original, unused] }, [204]);
      ok((await rule()).supplierTypeIds.includes(unused), 'a type with no supplier is added');
      await api('PUT', RULE, admin, { supplierTypeIds: original }, [204]);
      eq(sorted((await rule()).supplierTypeIds), sorted(original), 'and removed again (204): the rule is the original');
    } finally {
      await api('PUT', RULE, admin, { supplierTypeIds: original }, [204]);
      const back = sorted((await rule()).supplierTypeIds) === sorted(original);
      log(`  finally: the Sponsorship rule is the original again: ${back}`);
      if (!back) fail('the Sponsorship rule was not restored');
    }
  });


  // ---------------- close-out B: financeState on the SPN payment and order lists ----------------
  await s.proof('42', 'financeState on the SPN lists: Posted / Waiting / null, one state read per page; an inactive sponsor stays Waiting', async () => {
    const x = await sponsorWith('حالة المالية', 60);
    const payState = async (spId, id) => {
      const list = await api('GET', `/api/spn/payments?sponsorshipId=${spId}&page=0&pageSize=100`, admin);
      return (list.find((r) => r.id === id) ?? fail(`payment ${id} not listed`)).financeState ?? null;
    };
    const posted = await paid(x, 100);
    eq(await payState(x.sp, posted), 'Posted', 'confirmed with an account: Posted');
    const draft = (await api('POST', `/api/spn/sponsorships/${x.sp}/payments`, admin, { memberId: x.member, amount: 20, paidOn: today(), reference: `KPROOF ${f.tag}`, notes: null }, [201])).id;
    await api('POST', `/api/spn/payments/${draft}/confirm`, admin, undefined, [204]);
    await waitFor(() => docOf(draft), 'the outbox Draft');
    eq(await payState(x.sp, draft), 'Waiting', 'confirmed without an account: Waiting (a Finance Draft)');
    const pending = (await api('POST', `/api/spn/sponsorships/${x.sp}/payments`, admin, { memberId: x.member, amount: 5, paidOn: today(), reference: `KPROOF ${f.tag}`, notes: null }, [201])).id;
    eq(await payState(x.sp, pending), null, 'a pending payment: null (no Finance document expected)');
    const due = await api('GET', `/api/spn/due?sponsorshipId=${x.sp}`, admin);
    const row = due.rows.find((r) => r.needId === x.need) ?? fail('no due row');
    const o = (await api('POST', '/api/spn/orders', admin, { sponsorshipId: x.sp, kind: 'Cash', rows: [{ assignmentId: row.assignmentId, day: row.day }],
      notes: `KPROOF pty ${f.tag}` }, [201])).id;
    const orderState = async () => ((await api('GET', `/api/spn/orders?sponsorshipId=${x.sp}&page=0&pageSize=100`, admin)).find((r) => r.id === o) ?? fail('order not listed')).financeState ?? null;
    eq(await orderState(), null, 'a prepared order: null');
    await api('POST', `/api/spn/orders/${o}/execute`, admin, { choice: 'Own', reason: null, accountId: cash }, [204]);
    eq(await orderState(), 'Posted', 'executed with an account: Posted (the list)');
    eq((await api('GET', `/api/spn/orders/${o}`, admin)).order.financeState, 'Posted', 'and the order detail');
    // The inactive sponsor of proof 32 (s3): his payment confirmed WITH an account stays a Draft - Waiting, not Posted.
    const kept = (await api('POST', `/api/spn/sponsorships/${s3.sp}/payments`, admin, { memberId: s3.member, amount: 15, paidOn: today(), reference: `KPROOF ${f.tag}`, notes: null }, [201])).id;
    await api('POST', `/api/spn/payments/${kept}/confirm`, admin, { accountId: cash }, [204]);
    eq(await payState(s3.sp, kept), 'Waiting', 'the payment of an inactive sponsor, confirmed with an account: Waiting');
  });

  // ---------------- close-out C: the party list totals ----------------
  await s.proof('43', 'party list totals: the facets answer sponsors / association / waiting for the list’s own filters; null for a non-money reader', async () => {
    const sum = (rows, keep, pick) => rows.filter(keep).reduce((a, r) => a + Number(pick(r) ?? 0), 0).toFixed(2);
    const check = async (qs, label) => {
      const rows = await api('GET', `${PA}${qs ? '?' + qs : ''}`, fm);
      const fac = await api('GET', `${PA}/facets${qs ? '?' + qs : ''}`, fm);
      ok(fac.totals, `${label}: totals present`);
      eq(Number(fac.totals.sponsors).toFixed(2), sum(rows, (r) => r.partyType === 'Sponsor', (r) => r.balance), `${label}: sponsors = Σ the listed sponsors`);
      eq(Number(fac.totals.association).toFixed(2), sum(rows, (r) => r.partyType === 'Association', (r) => r.balance), `${label}: association = the listed association row`);
      eq(Number(fac.totals.waiting).toFixed(2), sum(rows, (r) => r.partyType !== 'Family', (r) => r.waiting), `${label}: waiting = Σ the listed non-family waiting`);
    };
    await check('', 'no filter');
    await check('type=Sponsor', 'type=Sponsor');
    await check(`search=${encodeURIComponent('PTY ' + f.tag)}`, 'a search');
    await check('hasWaiting=true', 'hasWaiting');
    // Against SQL: the ledger sum of exactly the listed sponsors' accounts (the list shows sponsor-type suppliers only; a
    // supplier switched to a non-sponsor type keeps its PTY_ account but is not a listed sponsor).
    const all = await api('GET', `${PA}/facets`, fm);
    const listedIds = (await api('GET', `${PA}?type=Sponsor`, fm)).filter((r) => r.id).map((r) => `'${r.id}'`);
    const sponsorsSql = sql1(`select coalesce(sum(case when e."Direction" = 1 then e."Amount" else -e."Amount" end), 0)::numeric(18,2)
      from fin."PartyLedger" e where e."PartyAccountId" in (${listedIds.join(',') || 'null'})`);
    eq(Number(all.totals.sponsors).toFixed(2), sponsorsSql, 'sponsors total = the SQL ledger sum of the listed sponsors (an all-funds reader)');
    const redacted = await api('GET', `${PA}/facets`, so);
    eq(redacted.totals ?? null, null, 'a sponsorship-only reader: totals null');
  });
  return s.results;
}
