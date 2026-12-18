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
// Every money proof ends with fin_balance_check.sql AND fin_party_check.sql (0 rows each).
import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { api, eq, fail, log, ok, REPO, sql1, suite, today, waitFor } from './lib.mjs';
import { assertBalanced, categoryId, createAccount, financeFixture, FUND, income, reverse, sqlScript, submit } from './finlib.mjs';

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

  await s.proof('8', 'an SPN payment lands in the sponsor\'s pocket of that sponsorship', async () => {
    const start = today();
    const monthly = sql1(`select "Id" from spn."DurationTypes" where "Unit" = 3 and "Every" = 1 and "IsActive" limit 1`) || fail('no monthly duration type');
    const supplierId = (await api('POST', '/api/suppliers', admin, {
      nameAr: `KPROOF-كافل PTY ${f.tag}`, supplierType: 'DonorIndividual', phone: '0101' + String(Math.floor(Math.random() * 9e6) + 1e6),
      email: null, address: null, contactPerson: null, taxNumber: null, notes: 'KPROOF pty' }, [201])).id;
    const sp = (await api('POST', '/api/spn/sponsorships', admin, {
      type: 'Direct',
      sponsorship: { nameAr: `KPROOF-كفالة PTY ${f.tag}`, fundId: GEN, createFund: false, targetFamilies: null, startDate: start, endDate: null, notes: null },
      sponsor: { supplierId, share: 'Full', paysIn: 'Cash', durationTypeId: null, amount: null, startDate: start, endDate: null, notes: null },
    }, [201])).id;
    const need = (await api('POST', `/api/spn/families/${f.ids.beneficiary}/needs`, admin, {
      need: { beneficiaryId: null, needLineId: null, titleAr: `KPROOF مصروف PTY ${f.tag}`, kind: 'Repeating', nature: 'Cash', durationTypeId: monthly,
        dueDate: start, endDate: null, itemId: null, warehouseId: null, priceSource: 'Manual', notes: null },
      cost: { quantity: null, unitPrice: null, amount: 200 }, cashAlternative: null }, [201])).id;
    await api('POST', `/api/spn/needs/${need}/submit`, admin, undefined, [200]);
    await api('POST', `/api/spn/sponsorships/${sp}/activate`, admin, undefined, [204]);
    await api('POST', `/api/spn/sponsorships/${sp}/assignments`, admin, { needId: need, memberId: null, fromDate: start }, [201]);
    const memberId = (await api('GET', `/api/spn/sponsorships/${sp}`, admin)).members[0].id;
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

  return s.results;
}
