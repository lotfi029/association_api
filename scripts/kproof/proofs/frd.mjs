// FRD (Finance UI redesign, direction C), stage 1: the five read-only API additions (association_docs
// modules/finance/ui-redesign/04-api.md), and «تمت المراجعة» on any posted document (8-10). Proofs:
//   0  setup: a KPROOF fund with accounts A (reconciled yesterday) and B, kitchen accounts K1 and K2, a KPROOF donor; the run's family
//   1  (A1) the register row names its counterparty (supplier, family, free text; null on a transfer) and carries its Notes
//   2  (A2) needsAction=true keeps waiting documents (Draft / PendingApproval) and open needs-review ones only; totalCount
//      equals the SQL count of the same rule; a posted document leaves the view
//   3  (A2) search matches the statement (Notes)
//   4  (A3) Draft income / expenses / a transfer / a reversal move pendingIn / pendingOut of both accounts, in the list and the
//      window; balance + in − out = the balance after posting them all; posting clears them; lastReconciledOn
//   5  (A3, scope) a kitchen-fund-only accountant sees only kitchen accounts (with their pending sums, an inter-fund draft
//      into K2 included, never the source account's name), 404 on another fund's,
//      and none of the other funds' documents or names
//   6  (A4) the loans dashboard's late row carries its centre and village
//   7  (A5) open=true returns exactly the rows of GET /entries/open for both sides; X-Total-Count agrees when paged
//   8  POST /transactions/{id}/review on a posted vendor-receipt expense flagged by the receipt's cancel: 409 while a Draft,
//      403 without Transactions.Reverse, 404 from another fund (and from one side of a transfer), then 204 twice; it leaves
//      needsAction, the money stays, the history names who did it, once
//   9  a flagged loan collection → 409, still flagged; the loans route still clears it
//  10  a flagged document that was reversed is cleared too
// Every money proof ends with fin_balance_check.sql AND fin_party_check.sql (0 rows each).
// Not proved: a PendingApproval document. NOAPP removed every way to make one, so only pre-NOAPP data holds them; the rule
// is the same predicate as Draft in both A2 and A3.
import { api, dayOffset, eq, fail, log, ok, sql1, suite, today, waitFor } from './lib.mjs';
import { API_URL } from '../../lib/ams-client.mjs';
import { balanceOf, categoryId, createAccount, expectError, expense, financeFixture, FUND, income, ledgerRows, reverse, submit, txn } from './finlib.mjs';
import { assertParty } from './pty.mjs';
import { borrower, collect, loanAccount, payout, product, registerLoan, setup } from './loanlib.mjs';

const T = '/api/finance/transactions';
const A = '/api/finance/accounts';
const E = '/api/finance/entries';

/** eq() over a list of values (numbers compared as numbers). */
function same(actual, expected, what) {
  const norm = (v) => v.map((x) => (typeof x === 'number' || (typeof x === 'string' && x !== '' && !Number.isNaN(Number(x)) && !x.includes('-')) ? Number(x) : x));
  if (JSON.stringify(norm(actual)) !== JSON.stringify(norm(expected))) fail(`${what}: got ${JSON.stringify(actual)}, expected ${JSON.stringify(expected)}`);
}

/** GET with the X-Total-Count header (api() returns the body only). */
async function getWithTotal(path, token) {
  const res = await fetch(API_URL + path, { headers: { authorization: `Bearer ${token}`, accept: 'application/json' } });
  if (res.status !== 200) fail(`GET ${path} -> ${res.status}`);
  return { total: Number(res.headers.get('x-total-count')), body: await res.json() };
}

export default async function frd(f) {
  const s = suite('frd');
  const fin = await financeFixture(f, { scoped: true, loans: true });
  const fm = fin.tokens.financemanager;
  const ka = fin.tokens.kitchenaccountant;
  const tag = f.tag;
  const ctx = {};
  const list = async (qs, token = fm) => api('GET', `${T}?${qs}`, token);
  const ours = async (token = fm) => (await list(`search=${encodeURIComponent(tag)}&size=200`, token)).items;
  const account = (id, token = fm) => api('GET', `${A}/${id}`, token);
  const inList = async (id, token = fm) => (await api('GET', A, token)).find((a) => a.id === id);

  await s.proof(0, 'setup: a KPROOF fund with accounts A (reconciled yesterday) and B, K1 and K2 in the kitchen fund, a donor', async () => {
    // A and B live in a fund of this run: a reconciliation locks the entries of its whole fund (EntryRules), so it must
    // never touch the shared general fund the other runners write to.
    ctx.fund = (await api('POST', '/api/finance/funds', fm, { code: `FRD${tag}`.slice(0, 20), nameAr: `KPROOF-صندوق FRD ${tag}`, notes: null }, [201])).id;
    // A opens two days ago and is reconciled as of yesterday, so today's documents can still post to it (Finance.PeriodReconciled).
    ctx.reconciledOn = dayOffset(-1);
    ctx.Aname = `KPROOF-خزينة أ FRD ${tag}`;
    ctx.A = await createAccount(fm, { nameAr: ctx.Aname, fundId: ctx.fund, opening: 1000, date: dayOffset(-2) });
    ctx.B = await createAccount(fm, { nameAr: `KPROOF-خزينة ب FRD ${tag}`, fundId: ctx.fund, opening: 0 });
    ctx.K1 = await createAccount(fm, { nameAr: `KPROOF-خزينة مطبخ 1 FRD ${tag}`, fundId: FUND.kitchen(), opening: 500 });
    ctx.K2 = await createAccount(fm, { nameAr: `KPROOF-خزينة مطبخ 2 FRD ${tag}`, fundId: FUND.kitchen(), opening: 0 });
    ctx.donorName = `KPROOF-متبرع FRD ${tag}`;
    ctx.donor = (await api('POST', '/api/suppliers', f.tokens.admin, {
      nameAr: ctx.donorName, supplierType: 'DonorIndividual', phone: '0102' + String(Math.floor(Math.random() * 9e6) + 1e6),
      email: null, address: null, contactPerson: null, taxNumber: null, notes: 'KPROOF frd' }, [201])).id;
    ctx.family = f.ids.beneficiary;
    const fam = await api('GET', `/api/families/${ctx.family}`, f.tokens.admin);
    ctx.familyName = fam.nameAr ?? fail(`the run's family has no nameAr (${Object.keys(fam).join(', ')})`);
    const R = '/api/finance/reconciliations';
    const r = (await api('POST', R, fm, { accountId: ctx.A, kind: 'CashCount', asOfDate: ctx.reconciledOn, notes: `KPROOF FRD ${tag}` })).id;
    await api('PUT', `${R}/${r}/cash-count`, fm, { lines: [{ denomination: 200, count: 5 }] }, [204]);
    await api('POST', `${R}/${r}/submit`, fm, { reason: null }, [200, 204]);
    log(`frd 0: A ${ctx.A}, B ${ctx.B}, K1 ${ctx.K1}, K2 ${ctx.K2}; donor ${ctx.donor}; family ${ctx.family}; reconciliation ${r}`);
  });

  await s.proof(1, '(A1) counterpartyNameAr: supplier on income, family / free text on expense, null on a transfer; notes', async () => {
    ctx.statement = `KPROOF-بيان فريد FRD ${tag}`;
    ctx.inc = await income(fm, { accountId: ctx.A, amount: 200, sourceSupplierId: ctx.donor, sourceText: null, notes: ctx.statement });
    ctx.incText = await income(fm, { accountId: ctx.A, amount: 15, sourceText: `KPROOF-فاعل خير ${tag}`, notes: `KPROOF FRD ${tag}` });
    ctx.toFamily = await expense(fm, { accountId: ctx.A, amount: 30, payeeFamilyId: ctx.family, payeeText: null, notes: `KPROOF FRD ${tag}` });
    ctx.toText = await expense(fm, { accountId: ctx.A, amount: 20, payeeText: `KPROOF-مورد نصي ${tag}`, notes: `KPROOF FRD ${tag}` });
    ctx.transfer = (await api('POST', '/api/finance/transfers', fm, {
      date: today(), amount: 100, fromAccountId: ctx.A, toAccountId: ctx.B, paymentMethod: null, reference: null, notes: `KPROOF FRD ${tag}` }, [201])).id;
    const rows = await ours();
    const row = (id) => rows.find((r) => r.id === id) ?? fail(`${id} is not in the register`);
    eq(row(ctx.inc).counterpartyNameAr, ctx.donorName, 'income from a supplier: the supplier');
    eq(row(ctx.incText).counterpartyNameAr, `KPROOF-فاعل خير ${tag}`, 'income with free text: the text');
    eq(row(ctx.toFamily).counterpartyNameAr, ctx.familyName, 'expense to a family: the family');
    eq(row(ctx.toText).counterpartyNameAr, `KPROOF-مورد نصي ${tag}`, 'expense with free text: the text');
    eq(row(ctx.transfer).counterpartyNameAr, null, 'transfer: null');
    // An expense to a supplier (PayeeSupplierId). It is posted at once, so A's pending sums in proof 4 stay as they are.
    const vendorName = `KPROOF-مورد FRD ${tag}`;
    const vendor = (await api('POST', '/api/suppliers', f.tokens.admin, {
      nameAr: vendorName, supplierType: 'Vendor', phone: '0103' + String(Math.floor(Math.random() * 9e6) + 1e6),
      email: null, address: null, contactPerson: null, taxNumber: null, notes: 'KPROOF frd' }, [201])).id;
    const toSupplier = await expense(fm, { accountId: ctx.A, amount: 25, payeeSupplierId: vendor, payeeText: null, notes: `KPROOF FRD ${tag}` });
    eq((await ours()).find((r) => r.id === toSupplier)?.counterpartyNameAr, vendorName, 'expense to a supplier: the supplier');
    await submit(fm, toSupplier);
    eq(row(ctx.inc).notes, ctx.statement, 'notes = the statement');
    eq(row(ctx.transfer).notes, `KPROOF FRD ${tag}`, 'a transfer carries its notes too');
    log(`frd 1: ${rows.length} rows of this run; «${row(ctx.inc).counterpartyNameAr}», «${row(ctx.toFamily).counterpartyNameAr}»`);
  });

  await s.proof(2, '(A2) needsAction=true: waiting or open needs-review only; totalCount = SQL; a posted document leaves the view', async () => {
    const rule = (r) => r.status === 'Draft' || r.status === 'PendingApproval' || (r.needsReview && r.status !== 'Rejected' && r.status !== 'Cancelled');
    const all = await list('needsAction=true&size=200');
    ok(all.items.every(rule), 'every row is waiting or open for review');
    const sqlCount = Number(sql1(`select count(*) from fin."FinancialTransactions"
      where "Status" in (1, 2) or ("NeedsReview" and "Status" not in (4, 5))`));
    eq(all.totalCount, sqlCount, 'totalCount = the SQL count of the rule (an all-funds reader)');
    const mine = await list(`needsAction=true&search=${encodeURIComponent(tag)}&size=200`);
    for (const id of [ctx.inc, ctx.incText, ctx.toFamily, ctx.toText, ctx.transfer]) ok(mine.items.some((r) => r.id === id), `${id} (Draft) is in the view`);
    await submit(fm, ctx.incText);
    ok(!(await list(`needsAction=true&search=${encodeURIComponent(tag)}&size=200`)).items.some((r) => r.id === ctx.incText), 'posted: out of the view');
    eq((await list(`needsAction=false&search=${encodeURIComponent(tag)}&size=200`)).totalCount, (await ours()).length, 'needsAction=false: as today');
    log(`frd 2: needsAction=true ${all.totalCount} (SQL ${sqlCount}); this run ${mine.totalCount}`);
    assertParty('needs action');
  });

  await s.proof(3, '(A2) search matches the statement', async () => {
    const hit = await list(`search=${encodeURIComponent('بيان فريد FRD ' + tag)}`);
    eq(hit.totalCount, 1, 'one document');
    eq(hit.items[0].id, ctx.inc, 'the one whose statement it is');
  });

  await s.proof(4, '(A3) pendingIn / pendingOut from waiting documents; balance + in − out = after; posting clears; lastReconciledOn', async () => {
    // Waiting on A: income 200 in; expenses 30 + 20 and the transfer 100 out. On B: the transfer 100 in. incText is posted (proof 2).
    const a = await account(ctx.A);
    same([a.pendingIn, a.pendingOut], [200, 150], 'A window: in 200, out 150');
    eq(a.lastReconciledOn, ctx.reconciledOn, 'A: its last approved reconciliation');
    const b = await account(ctx.B);
    same([b.pendingIn, b.pendingOut], [100, 0], 'B window: in 100');
    eq(b.lastReconciledOn, null, 'B: never reconciled');
    const la = await inList(ctx.A); const lb = await inList(ctx.B);
    same([la.pendingIn, la.pendingOut, la.lastReconciledOn], [200, 150, ctx.reconciledOn], 'A in the list = the window');
    same([lb.pendingIn, lb.pendingOut, lb.lastReconciledOn], [100, 0, null], 'B in the list = the window');
    const afterA = a.balance + a.pendingIn - a.pendingOut; const afterB = b.balance + b.pendingIn - b.pendingOut;
    for (const id of [ctx.inc, ctx.toFamily, ctx.toText, ctx.transfer]) await submit(fm, id);
    const a2 = await account(ctx.A); const b2 = await account(ctx.B);
    same([a2.balance, a2.pendingIn, a2.pendingOut], [afterA, 0, 0], 'A posted: the balance «بعد ترحيل المسودات» said, nothing pending');
    same([b2.balance, b2.pendingIn, b2.pendingOut], [afterB, 0, 0], 'B posted: likewise');
    // A reversal waits as a Draft: it takes the income back out of A.
    ctx.rev = await reverse(fm, ctx.inc);
    const a3 = await account(ctx.A);
    same([a3.pendingIn, a3.pendingOut], [0, 200], 'a waiting reversal of the income: out 200');
    await submit(fm, ctx.rev);
    const a4 = await account(ctx.A);
    same([a4.balance, a4.pendingOut], [a3.balance - 200, 0], 'the reversal posted: cleared');
    log(`frd 4: A ${a.balance} → ${a2.balance} → ${a4.balance}; B ${b.balance} → ${b2.balance}`);
    assertParty('pending');
  });

  await s.proof(5, '(A3, scope) a kitchen-fund-only accountant: kitchen accounts with their pending sums only; 404 on another fund\'s; no other fund\'s names', async () => {
    const t = (await api('POST', '/api/finance/transfers', fm, {
      date: today(), amount: 50, fromAccountId: ctx.K1, toAccountId: ctx.K2, paymentMethod: null, reference: null, notes: `KPROOF FRD ${tag}` }, [201])).id;
    // An inter-fund draft from this run's fund into K2: the kitchen accountant sees what comes in, never A's name or sums.
    const inter = (await api('POST', '/api/finance/transfers', fm, {
      date: today(), amount: 40, fromAccountId: ctx.A, toAccountId: ctx.K2, paymentMethod: null, reference: null, notes: `KPROOF FRD ${tag}` }, [201])).id;
    const kitchen = FUND.kitchen();
    const accounts = await api('GET', A, ka);
    ok(accounts.length > 0 && accounts.every((x) => x.fundId === kitchen), 'only kitchen-fund accounts');
    const k1 = accounts.find((x) => x.id === ctx.K1) ?? fail('K1 missing'); const k2 = accounts.find((x) => x.id === ctx.K2) ?? fail('K2 missing');
    same([k1.pendingIn, k1.pendingOut, k2.pendingIn, k2.pendingOut], [0, 50, 90, 0], 'K1 out 50; K2 in 50 + 40 from the other fund');
    eq((await account(ctx.K2, ka)).pendingIn, 90, 'K2 window, same');
    eq((await account(ctx.K1, ka)).pendingOut, 50, 'K1 window, same');
    const r = await fetch(`${API_URL}${A}/${ctx.A}`, { headers: { authorization: `Bearer ${ka}` } });
    eq(r.status, 404, 'another fund\'s account by id: 404');
    const seen = await ours(ka);
    ok(seen.every((x) => x.fundId === kitchen || x.toFundId === kitchen), 'only kitchen documents in the register');
    ok(!seen.some((x) => x.counterpartyNameAr === ctx.donorName || x.counterpartyNameAr === ctx.familyName), 'no other fund\'s counterparty names');
    ok(seen.some((x) => x.id === inter), 'the inter-fund draft into K2 is in the register');
    const shown = JSON.stringify([accounts, seen, await account(ctx.K2, ka)]);
    ok(!shown.includes(ctx.Aname) && !accounts.some((x) => x.id === ctx.A), 'A: neither its name nor its sums');
    await submit(fm, t);
    await submit(fm, inter);
    eq((await account(ctx.K1, ka)).pendingOut, 0, 'posted: cleared');
    eq((await account(ctx.K2, ka)).pendingIn, 0, 'K2 posted: cleared');
    assertParty('scope');
  });

  await s.proof(6, '(A4) the loans dashboard: a late row names its centre and village; a loan not yet activated is not late', async () => {
    const st = await setup(f, fm, 'FRD');
    const p = await product(f, fm, { name: 'FRD منتج', amount: 6000, rate: 0.1, months: 6 });
    const b = (await borrower(f, fm, { center: st.center, village: st.village, name: 'مقترض FRD' })).id;
    const loan = (await api('POST', '/api/finance/loans/opening', fm, {
      borrowerId: b, newBorrower: null, productId: p, projectId: st.project, registrationDate: '2026-03-15', executionDateOverride: '2026-03-15',
      guarantor: null, notes: 'KPROOF FRD', collectedToDate: 0, asOfDate: today() }, [201])).id;
    const dashboard = () => api('GET', `/api/finance/loans/dashboard?centerId=${st.center}`, fm);
    const before = await dashboard();
    eq([before.month.lateBorrowers, before.topLate.length, before.byCenter[0].late].join(' | '), '0 | 0 | 0', 'not activated yet: not late');
    await api('POST', `/api/finance/loans/${loan}/activate`, fm, {});
    const d = await dashboard();
    eq([d.month.lateBorrowers, d.topLate.length, d.byCenter[0].late].join(' | '), '1 | 1 | 1', 'activated: late');
    const row = d.topLate.find((x) => x.loanId === loan) ?? fail('the loan is not in topLate');
    eq(row.centerNameAr, `KPROOF-مركز FRD ${tag}`, 'centre');
    eq(row.villageNameAr, `KPROOF-قرية FRD ${tag}`, 'village');
    ok(row.late > 0, 'late');
    log(`frd 6: ${row.number} late ${row.late}, «${row.centerNameAr}» / «${row.villageNameAr}»`);
  });

  await s.proof(7, '(A5) open=true = /entries/open (weOwe ∪ owedToUs); X-Total-Count agrees when paged', async () => {
    const entry = (o) => ({
      template: o.template, date: today(), amount: o.amount, fundId: ctx.fund, fromPlace: null, toPlace: null,
      fromCategoryId: o.fromCategoryId ?? null, toCategoryId: o.toCategoryId ?? null, partySupplierId: null, partyText: `KPROOF FRD ${tag}`,
      relatedTransactionId: null, sourceEntryId: null, description: `KPROOF FRD ${tag}`, reason: null, reference: null,
    });
    const bill = (await api('POST', E, fm, entry({ template: 'Bill', amount: 70, toCategoryId: sql1(`select "Id" from fin."TransactionCategories" where "Code" = 'GENERAL-EXP'`) }), [201])).id;
    const owed = (await api('POST', E, fm, entry({ template: 'OwedToUs', amount: 40, fromCategoryId: sql1(`select "Id" from fin."TransactionCategories" where "Code" = 'DONATIONS'`) }), [201])).id;
    await api('POST', `${E}/${bill}/submit`, fm, undefined, [204]);
    await api('POST', `${E}/${owed}/submit`, fm, undefined, [204]);
    const weOwe = await api('GET', `${E}/open?side=weOwe`, fm);
    const owedToUs = await api('GET', `${E}/open?side=owedToUs`, fm);
    const expected = new Set([...weOwe, ...owedToUs].map((x) => x.entryId));
    ok(expected.has(bill) && expected.has(owed), 'both new entries are open');
    const open = await api('GET', `${E}?open=true`, fm);
    eq(open.length, expected.size, 'open=true: as many rows as both sides');
    ok(open.every((x) => expected.has(x.id)), 'open=true: exactly those rows');
    const inFund = await api('GET', `${E}?open=true&fundId=${ctx.fund}`, fm);
    same(inFund.map((x) => x.id).sort(), [bill, owed].sort(), 'open=true in this run\'s fund: its two entries');
    const paged = await getWithTotal(`${E}?open=true&page=0&pageSize=5`, fm);
    eq(paged.total, expected.size, 'X-Total-Count = the open count');
    ok(paged.body.length <= 5, 'one page');
    log(`frd 7: open ${expected.size} (weOwe ${weOwe.length} + owedToUs ${owedToUs.length})`);
    assertParty('open entries');
  });

  const review = (token, id, expected = [204]) => api('POST', `${T}/${id}/review`, token, undefined, expected);
  const inNeedsAction = async (id) => (await list(`needsAction=true&search=${encodeURIComponent(tag)}&size=200`)).items.some((r) => r.id === id);
  /** A vendor receipt into the main warehouse (no fund of its own: the general fund) and the Draft expense its event makes. */
  const receiptExpense = async (label) => {
    const receipt = await f.receipt(f.ids.main, [[await f.product(label), 2, 15]]);
    const id = await waitFor(() => sql1(`select "Id" from fin."FinancialTransactions" where "SourceReceiptId" = '${receipt}'`), 'the receipt\'s Draft expense');
    return { receipt, id };
  };
  /** Posts that Draft from the general account G, then cancels the receipt: the posted expense is flagged by the event. */
  const postAndFlag = async ({ receipt, id }) => {
    const d = await txn(fm, id);
    await api('PUT', `${T}/${id}`, fm, {
      date: d.date, amount: d.amount, accountId: ctx.G, categoryId: d.categoryId ?? categoryId('STORE-PURCH'), paymentMethod: null, sourceSupplierId: null,
      sourceText: null, payeeSupplierId: d.payeeSupplierId, payeeFamilyId: null, payeeText: null, reference: d.reference, notes: `KPROOF FRD ${tag}`,
      fromAccountId: null, toAccountId: null }, [204]);
    await submit(fm, id);
    eq((await txn(fm, id)).needsReview, false, 'posted, not flagged yet');
    await f.cancelEntry(receipt);
    await waitFor(() => sql1(`select 1 from fin."FinancialTransactions" where "Id" = '${id}' and "NeedsReview"`), 'the posted expense flagged');
  };

  await s.proof(8, 'review: a posted expense flagged by its receipt\'s cancel: Draft 409, no permission 403, another fund 404; 204 twice, out of needsAction, money unchanged, named in the history', async () => {
    ctx.G = await createAccount(fm, { nameAr: `KPROOF-خزينة عامة FRD ${tag}`, fundId: FUND.general(), opening: 1000 });
    const doc = await receiptExpense('FRD8');
    const { id } = doc;
    await expectError('POST', `${T}/${id}/review`, fm, undefined, 409, 'Finance.ReviewNotPosted');
    await postAndFlag(doc);
    const flagged = await txn(fm, id);
    eq(flagged.status, 'Approved', 'still posted');
    ok(flagged.needsReview && flagged.needsReviewReason, 'flagged, with its reason');
    ok(await inNeedsAction(id), 'in needsAction=true');

    // The loans officer holds Loans.Manage, not Transactions.Reverse; the kitchen accountant holds Reverse on the kitchen fund only.
    await expectError('POST', `${T}/${id}/review`, fin.tokens.loansofficer, undefined, 403);
    await expectError('POST', `${T}/${id}/review`, ka, undefined, 404, 'Finance.TransactionNotFound');
    // A transfer needs both funds, as reverse does: the kitchen accountant reads this one from its K2 side.
    const inter = (await api('POST', '/api/finance/transfers', fm, {
      date: today(), amount: 10, fromAccountId: ctx.A, toAccountId: ctx.K2, paymentMethod: null, reference: null, notes: `KPROOF FRD ${tag}` }, [201])).id;
    await submit(fm, inter);
    eq((await txn(ka, inter)).id, inter, 'the kitchen accountant reads the transfer');
    await expectError('POST', `${T}/${inter}/review`, ka, undefined, 404, 'Finance.TransactionNotFound');
    eq((await txn(fm, id)).needsReview, true, 'still flagged after the refusals');

    const money = () => `${balanceOf(ctx.G)} | ${ledgerRows(id)}`;
    const before = money();
    await review(fm, id);
    await review(fm, id);
    const after = await txn(fm, id);
    same([after.status, after.needsReview, after.needsReviewReason], ['Approved', false, null], 'posted, the flag and its reason cleared');
    ok(!await inNeedsAction(id), 'out of needsAction=true');
    eq(money(), before, 'balance and ledger rows unchanged');

    const me = fin.users.financemanager.id;
    const audits = (await api('GET', `${T}/${id}/history`, fm)).filter((h) => h.kind === 'Audit' && h.employeeId === me && h.changedColumns?.includes('"NeedsReview"'));
    eq(audits.length, 1, 'one history row for the review (the second call wrote nothing)');
    ok(audits[0].employeeNameAr, 'it names who did it');
    log(`frd 8: ${after.number} «${flagged.needsReviewReason}» reviewed by «${audits[0].employeeNameAr}»; G balance | ledger rows ${before}`);
    assertParty('review');
  });

  await s.proof(9, 'review: a flagged loan collection → 409, still flagged; the loans route clears it', async () => {
    const st = await setup(f, fm, 'FRD9');
    const p = await product(f, fm, { name: 'FRD9 منتج', amount: 6000, rate: 0.1, months: 6 });
    const b = (await borrower(f, fm, { center: st.center, village: st.village, name: 'مقترض FRD9' })).id;
    const account9 = await loanAccount(f, fm, { label: 'خزينة FRD9', fund: 10000 });
    const loan = await registerLoan(fm, { borrowerId: b, productId: p, projectId: st.project });
    await payout(fm, fm, loan, account9);
    // The installment is 900 (5,400 over 6 months); 500 differs by more than 0.50.
    const c = await collect(fm, fm, loan, account9, 500);
    const flagged = await txn(fm, c);
    same([flagged.status, flagged.needsReview], ['Approved', true], 'posted and flagged');
    await expectError('POST', `${T}/${c}/review`, fm, undefined, 409, 'Finance.ReviewLoanCollection');
    eq((await txn(fm, c)).needsReview, true, 'still flagged');
    await api('POST', `/api/finance/loans/collections/${c}/review`, fin.tokens.accountant, undefined, [204]);
    eq((await txn(fm, c)).needsReview, false, 'the loans route clears it');
    log(`frd 9: ${flagged.number} «${flagged.needsReviewReason}»`);
    assertParty('review of a collection');
  });

  await s.proof(10, 'review: a flagged document that was reversed is cleared too', async () => {
    const doc = await receiptExpense('FRD10');
    await postAndFlag(doc);
    const rev = await reverse(fm, doc.id);
    await submit(fm, rev);
    const reversed = await txn(fm, doc.id);
    same([reversed.status, reversed.reversedByTransactionId, reversed.needsReview], ['Approved', rev, true], 'reversed and still flagged');
    const balance = balanceOf(ctx.G);
    await review(fm, doc.id);
    eq((await txn(fm, doc.id)).needsReview, false, 'cleared');
    ok(!await inNeedsAction(doc.id), 'out of needsAction=true');
    eq(balanceOf(ctx.G), balance, 'balance unchanged');
    log(`frd 10: ${reversed.number} reversed by ${reversed.reversedByNumber}, reviewed`);
    assertParty('review of a reversed document');
  });

  return s.results;
}
