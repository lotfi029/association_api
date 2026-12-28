// FINANCE F3 (docs/FINANCE-EXEC-PLAN.md §6): income and expense - draft, submit, approve, reject, cancel, reverse,
// attachment, history, approvals. Non-admin users throughout: kproof.accountant (creates/submits/reverses, no approve),
// kproof.financemanager (approves), kproof.kitchenaccountant (Kitchen fund only), the Cook (no Finance permission).
// Every money proof ends with fin_balance_check.sql. Each proof uses its own fresh KPROOF account.
import { api, dayOffset, eq, log, ok, request, sql, sql1, suite, today } from './lib.mjs';
import {
  approve, assertBalanced, balanceOf, categoryId, concurrently, createAccount, expectError, expense, financeFixture, FUND, income,
  ledgerRows, reverse, setSetting, submit, txn, fundOf,
} from './finlib.mjs';

const statusOf = (id) => sql1(`select "Status" from fin."FinancialTransactions" where "Id" = '${id}'`);

export default async function fin3(f) {
  const s = suite('fin3');
  const { admin, cook } = f.tokens;
  const fin = await financeFixture(f, { scoped: true });
  const acc = fin.tokens.accountant;
  const fm = fin.tokens.financemanager;
  const kacc = fin.tokens.kitchenaccountant;
  const GEN = FUND.general();
  const KIT = FUND.kitchen();
  let n = 0;
  const account = async (opening = 0, fundId = GEN, type = 'Cash') => createAccount(fm, { nameAr: `KPROOF-F3 ${f.tag}-${++n}`, fundId, opening, type });

  await s.proof(1, 'Income: draft → submit → approve posts one Income row; Balance = ledger; the status trail is complete', async () => {
    const a = await account();
    const i = await income(acc, { accountId: a, amount: 250.5 });
    eq(statusOf(i), '1', 'Draft');
    eq(ledgerRows(i), 0, 'a draft posts nothing');
    await submit(acc, i);
    eq(ledgerRows(i), 0, 'a pending document posts nothing');
    await approve(fm, i);
    eq(balanceOf(a), 250.5, 'balance');
    eq(sql(`select "EntryType" || ' ' || "Amount" from fin."MoneyLedger" where "TransactionId" = '${i}'`), '2 250.50', 'one Income row');
    const detail = await txn(acc, i);
    ok(/^INC_\d{6}$/.test(detail.number), `number ${detail.number}`);
    eq(detail.status, 'Approved', 'status');
    const trail = sql(`select coalesce("FromStatus"::text, '-') || '>' || "ToStatus" from fin."TransactionStatusHistory" where "TransactionId" = '${i}' order by "AtUtc", "Id"`);
    eq(trail, '->1\n1>2\n2>3', 'status history');
    const history = await api('GET', `/api/finance/transactions/${i}/history`, acc);
    ok(history.filter((h) => h.kind === 'Status').length === 3 && history.some((h) => h.kind === 'Audit'), 'history: status rows + audit rows');
    log(`fin3 1: ${detail.number} approved, balance ${balanceOf(a)}, trail ${trail.replace(/\n/g, ' ')}`);
    assertBalanced('fin3 1');
  });

  await s.proof(2, 'Expense larger than the balance: 409 Finance.InsufficientBalance at submit, nothing posted', async () => {
    const a = await account(100);
    const e = await expense(acc, { accountId: a, amount: 100.01 });
    await expectError('POST', `/api/finance/transactions/${e}/submit`, acc, undefined, 409, 'Finance.InsufficientBalance');
    eq(statusOf(e), '1', 'still a draft');
    eq(balanceOf(a), 100, 'balance untouched');
  });

  await s.proof(3, 'R3 race: income 700+300 approved, E1 500 + E2 500 submitted, the 300 reversed → E1/E2 approved concurrently: one 200, one 409 InsufficientBalance', async () => {
    const a = await account();
    const i700 = await income(acc, { accountId: a, amount: 700 });
    const i300 = await income(acc, { accountId: a, amount: 300 });
    for (const i of [i700, i300]) { await submit(acc, i); await approve(fm, i); }
    eq(balanceOf(a), 1000, 'balance 1000');
    const e1 = await expense(acc, { accountId: a, amount: 500 });
    const e2 = await expense(acc, { accountId: a, amount: 500 });
    await submit(acc, e1);
    await submit(acc, e2); // 500 ≤ 1000 − 500 reserved
    const rev = await reverse(acc, i300); // R3: creating a reversal is exempt from the reservation (1000 − 1000 reserved)
    await approve(fm, rev);
    eq(balanceOf(a), 700, 'balance 700 after the reversal');
    const [r1, r2] = await concurrently(
      () => request('POST', `/api/finance/transactions/${e1}/approve`, { token: fm }),
      () => request('POST', `/api/finance/transactions/${e2}/approve`, { token: fm }));
    log(`fin3 3: E1 -> ${r1.status} ${r1.data?.title ?? ''}; E2 -> ${r2.status} ${r2.data?.title ?? ''}`);
    const statuses = [r1.status, r2.status].sort();
    eq(statuses.join(','), '200,409', 'one 200, one 409');
    ok([r1, r2].find((r) => r.status === 409).data.title === 'Finance.InsufficientBalance', '409 is InsufficientBalance');
    eq(balanceOf(a), 200, 'balance 200');
    eq(ledgerRows(e1) + ledgerRows(e2), 1, 'exactly one expense posted');
    assertBalanced('fin3 3');
  });

  await s.proof(4, 'R2 race: two concurrent approvals of the SAME transaction → one 200, one 409 Finance.InvalidTransition, one ledger row', async () => {
    const a = await account();
    const i = await income(acc, { accountId: a, amount: 90 });
    await submit(acc, i);
    const [r1, r2] = await concurrently(
      () => request('POST', `/api/finance/transactions/${i}/approve`, { token: fm }),
      () => request('POST', `/api/finance/transactions/${i}/approve`, { token: fm }));
    log(`fin3 4: -> ${r1.status} ${r1.data?.title ?? ''}; -> ${r2.status} ${r2.data?.title ?? ''}`);
    eq([r1.status, r2.status].sort().join(','), '200,409', 'one 200, one 409');
    ok([r1, r2].find((r) => r.status === 409).data.title === 'Finance.InvalidTransition', '409 is InvalidTransition');
    eq(ledgerRows(i), 1, 'exactly one ledger row');
    eq(balanceOf(a), 90, 'posted once');
    assertBalanced('fin3 4');
  });

  await s.proof(5, 'O3 self-approval: 200 with the default setting; 409 Finance.SelfApproval with RequireDifferentApprover=true', async () => {
    const a = await account();
    const own = await income(fm, { accountId: a, amount: 10 });
    await submit(fm, own);
    await approve(fm, own); // default false: a creator holding Approve may approve their own
    eq(statusOf(own), '3', 'approved by its creator');
    try {
      await setSetting(admin, 'Finance.RequireDifferentApprover', 'true');
      const own2 = await income(fm, { accountId: a, amount: 11 });
      await submit(fm, own2);
      await expectError('POST', `/api/finance/transactions/${own2}/approve`, fm, undefined, 409, 'Finance.SelfApproval');
      const queue = await api('GET', '/api/finance/approvals?size=200', fm);
      ok(!queue.items.some((t) => t.id === own2), 'strict mode hides my own from my queue');
      await approve(admin, own2);
      eq(statusOf(own2), '3', 'a different approver approves it');
    } finally {
      await setSetting(admin, 'Finance.RequireDifferentApprover', 'false');
    }
    assertBalanced('fin3 5');
  });

  await s.proof(6, 'Edits and inputs: an Approved document 409 NotEditable; a future date 400; category mismatch 409; reserved category 409; method/account 409', async () => {
    const a = await account(50);
    const i = await income(acc, { accountId: a, amount: 5 });
    await submit(acc, i);
    await approve(fm, i);
    const body = { date: sql1(`select "Date" from fin."FinancialTransactions" where "Id" = '${i}'`), amount: 6, accountId: a, categoryId: categoryId('DONATIONS'),
      paymentMethod: null, sourceSupplierId: null, sourceText: null, payeeSupplierId: null, payeeFamilyId: null, payeeText: null,
      reference: null, notes: null, kitchenId: null, seasonId: null, fromAccountId: null, toAccountId: null };
    await expectError('PUT', `/api/finance/transactions/${i}`, acc, body, 409, 'Finance.NotEditable');
    await expectError('POST', '/api/finance/incomes', acc, incomeBody(a, 'DONATIONS', { date: dayOffset(1) }), 400, 'Finance.FutureDate');
    await expectError('POST', '/api/finance/incomes', acc, incomeBody(a, 'GENERAL-EXP'), 409, 'Finance.CategoryMismatch');
    // Ticket 137: KITCHEN-PURCH fits any fund, so the mismatch is a category the user made for the Kitchen fund.
    await api('POST', '/api/finance/categories', fm, { code: `F3K${f.tag}`, nameAr: `KPROOF-F3 للمطبخ ${f.tag}`, direction: 'Expense', appliesTo: 'Kitchen', parentId: null }, [201]);
    await expectError('POST', '/api/finance/expenses', acc, expenseBody(a, `F3K${f.tag}`), 409, 'Finance.CategoryMismatch');
    await expectError('POST', '/api/finance/incomes', acc, incomeBody(a, 'SPONSOR'), 409, 'Finance.CategoryReserved');
    await expectError('POST', '/api/finance/incomes', acc, incomeBody(a, 'DONATIONS', { paymentMethod: 'Cheque' }), 409, 'Finance.PaymentMethodMismatch');
    await expectError('POST', '/api/finance/incomes', acc, incomeBody(a, 'DONATIONS', { kitchenId: f.ids.kitchen }), 400, 'Finance.KitchenOnlyOnKitchenFund');
    await expectError('POST', '/api/finance/incomes', acc, { ...incomeBody(a, 'DONATIONS'), amount: -1 }, 400); // 0 is a Draft that waits for its amount (dft1)
  });

  await s.proof(7, 'Permissions and scope: the Cook 403; the kitchen-only accountant 404 on a General expense; a non-creator 403 NotCreator', async () => {
    const g = await account(40);
    const e = await expense(acc, { accountId: g, amount: 5 });
    await expectError('POST', '/api/finance/incomes', cook, incomeBody(g, 'DONATIONS'), 403);
    await expectError('GET', '/api/finance/transactions', cook, undefined, 403);
    await expectError('GET', `/api/finance/transactions/${e}`, kacc, undefined, 404, 'Finance.TransactionNotFound');
    await expectError('POST', `/api/finance/transactions/${e}/submit`, kacc, undefined, 404, 'Finance.TransactionNotFound');
    await expectError('POST', `/api/finance/transactions/${e}/approve`, acc, undefined, 403);
    const list = await api('GET', '/api/finance/transactions?size=200', kacc);
    ok(list.items.every((t) => t.fundId === KIT || t.toFundId === KIT), 'the kitchen accountant sees Kitchen-fund documents only');
    // A Kitchen-fund draft of the kitchen accountant: the other accountant (AllFunds, Create, no Approve) is not its creator.
    const k = await account(0, KIT);
    const mine = await income(kacc, { accountId: k, amount: 7 });
    const edit = { date: sql1(`select "Date" from fin."FinancialTransactions" where "Id" = '${mine}'`), amount: 8, accountId: k, categoryId: categoryId('DONATIONS'),
      paymentMethod: null, sourceSupplierId: null, sourceText: null, payeeSupplierId: null, payeeFamilyId: null, payeeText: null,
      reference: null, notes: null, kitchenId: null, seasonId: null, fromAccountId: null, toAccountId: null };
    await expectError('PUT', `/api/finance/transactions/${mine}`, acc, edit, 403, 'Finance.NotCreator');
    await expectError('POST', `/api/finance/transactions/${mine}/cancel`, acc, { reason: 'x' }, 403, 'Finance.NotCreator');
    await api('PUT', `/api/finance/transactions/${mine}`, kacc, edit, [204]);
    await api('POST', `/api/finance/transactions/${mine}/cancel`, kacc, { reason: null }, [204]);
    eq(statusOf(mine), '5', 'the creator cancelled it');
  });

  await s.proof(8, 'Reject needs a reason (400) and posts nothing; a rejected document is final', async () => {
    const a = await account();
    const i = await income(acc, { accountId: a, amount: 33 });
    await submit(acc, i);
    await expectError('POST', `/api/finance/transactions/${i}/reject`, fm, { reason: '' }, 400);
    await api('POST', `/api/finance/transactions/${i}/reject`, fm, { reason: 'KPROOF: wrong amount' }, [204]);
    eq(statusOf(i), '4', 'Rejected');
    eq(ledgerRows(i), 0, 'nothing posted');
    await expectError('POST', `/api/finance/transactions/${i}/approve`, fm, undefined, 409, 'Finance.InvalidTransition');
    await expectError('POST', `/api/finance/transactions/${i}/cancel`, fm, { reason: 'x' }, 409, 'Finance.InvalidTransition');
  });

  await s.proof(9, 'Reversal: balances restored exactly; twice 409; a reversal of a reversal 409; reversing spent income 409; a rejected reversal frees a new one', async () => {
    const a = await account();
    const i = await income(acc, { accountId: a, amount: 120 });
    await submit(acc, i);
    await approve(fm, i);
    const rev = await reverse(acc, i);
    await expectError('POST', `/api/finance/transactions/${i}/reverse`, acc, { reason: 'again' }, 409, 'Finance.AlreadyReversed');
    const revDetail = await txn(acc, rev);
    ok(/^REV_\d{6}$/.test(revDetail.number) && revDetail.status === 'PendingApproval' && revDetail.reversesTransactionId === i, 'a pending REV_');
    await api('POST', `/api/finance/transactions/${rev}/reject`, fm, { reason: 'KPROOF: not yet' }, [204]);
    const rev2 = await reverse(acc, i); // the live-reversal index lets a new one through after a rejection
    await approve(fm, rev2);
    eq(balanceOf(a), 0, 'balance restored to 0');
    eq(sql(`select "EntryType" || ' ' || "Amount" from fin."MoneyLedger" where "TransactionId" = '${rev2}'`), '9 -120.00', 'one ReversalOut row');
    eq((await txn(acc, i)).reversedByTransactionId, rev2, 'the original points at its reversal');
    await expectError('POST', `/api/finance/transactions/${i}/reverse`, acc, { reason: 'third' }, 409, 'Finance.AlreadyReversed');
    await expectError('POST', `/api/finance/transactions/${rev2}/reverse`, acc, { reason: 'x' }, 409, 'Finance.CannotReverseReversal');

    const b = await account();
    const inc = await income(acc, { accountId: b, amount: 100 });
    await submit(acc, inc);
    await approve(fm, inc);
    const spend = await expense(acc, { accountId: b, amount: 100 });
    await submit(acc, spend);
    await approve(fm, spend);
    const revSpent = await reverse(acc, inc); // creation allowed (R3) ...
    await expectError('POST', `/api/finance/transactions/${revSpent}/approve`, fm, undefined, 409, 'Finance.InsufficientBalance'); // ... the approval is not
    eq(balanceOf(b), 0, 'nothing posted');
    assertBalanced('fin3 9');
  });

  await s.proof(10, 'Kitchen dimension on a Kitchen-fund document: a season of another kitchen 409; the right kitchen + season 201', async () => {
    const k = await account(0, KIT);
    const other = (await api('POST', '/api/kitchens', admin, { nameAr: `KPROOF-مطبخ آخر ${f.tag}`, location: null })).id;
    await expectError('POST', '/api/finance/incomes', acc, incomeBody(k, 'DONATIONS', { kitchenId: other, seasonId: f.ids.season }), 409, 'Finance.SeasonNotOfKitchen');
    await expectError('POST', '/api/finance/incomes', acc, incomeBody(k, 'DONATIONS', { kitchenId: '00000000-0000-0000-0000-00000000000a' }), 404, 'Finance.KitchenNotFound');
    const ok1 = await income(acc, { accountId: k, amount: 3, kitchenId: f.ids.kitchen, seasonId: f.ids.season });
    const d = await txn(acc, ok1);
    ok(d.kitchenNameAr && d.seasonNameAr && d.fundKind === 'Kitchen', 'kitchen and season named');
  });

  await s.proof(11, 'Attachment (D-FIN-23): a valid PDF on a draft round-trips; wrong magic bytes 400; .exe 400; after submit 409', async () => {
    const a = await account();
    const i = await income(acc, { accountId: a, amount: 1 });
    const pdf = Buffer.concat([Buffer.from('%PDF-1.4\n'), Buffer.alloc(100, 0x20), Buffer.from('\n%%EOF\n')]);
    eq((await upload(acc, i, pdf, 'invoice.pdf')).status, 204, 'upload');
    const download = await fetch(`${process.env.AMS_API_URL ?? 'http://localhost:5280'}/api/finance/transactions/${i}/attachment`, { headers: { authorization: `Bearer ${acc}` } });
    eq(download.status, 200, 'download');
    ok(Buffer.from(await download.arrayBuffer()).equals(pdf), 'the same bytes');
    eq(download.headers.get('content-type'), 'application/pdf', 'content type from the extension');
    const wrong = await upload(acc, i, Buffer.from('not a pdf'), 'invoice.pdf');
    eq(`${wrong.status} ${wrong.data?.title}`, '400 Finance.AttachmentContentMismatch', 'magic bytes');
    const exe = await upload(acc, i, Buffer.from('MZ....'), 'tool.exe');
    eq(`${exe.status} ${exe.data?.title}`, '400 Finance.AttachmentExtension', 'extension');
    await submit(acc, i);
    const late = await upload(acc, i, pdf, 'invoice.pdf');
    eq(`${late.status} ${late.data?.title}`, '409 Finance.NotEditable', 'not a draft any more');
    ok((await txn(acc, i)).hasAttachment, 'the first file is still attached');
  });

  await s.proof(12, 'Approvals queue lists pending documents in scope; the register filters by status and type', async () => {
    const a = await account();
    const i = await income(acc, { accountId: a, amount: 2 });
    await submit(acc, i);
    const queue = await api('GET', '/api/finance/approvals?size=200', fm);
    ok(queue.items.some((t) => t.id === i), 'my queue has it');
    const pending = await api('GET', `/api/finance/transactions?status=PendingApproval&type=Income&accountId=${a}`, acc);
    eq(pending.totalCount, 1, 'filtered register');
    await expectError('GET', '/api/finance/transactions?status=Sideways', acc, undefined, 400);
    await api('POST', `/api/finance/transactions/${i}/cancel`, acc, { reason: null }, [204]);
  });

  return s.results;

  function incomeBody(accountId, category, extra = {}) {
    return { date: today(), amount: 1, accountId, fundId: fundOf(accountId), categoryId: categoryId(category), paymentMethod: null, sourceSupplierId: null,
      sourceText: null, reference: null, notes: null, kitchenId: null, seasonId: null, ...extra };
  }

  function expenseBody(accountId, category, extra = {}) {
    return { date: today(), amount: 1, accountId, fundId: fundOf(accountId), categoryId: categoryId(category), paymentMethod: null, payeeSupplierId: null,
      payeeFamilyId: null, payeeText: null, reference: null, notes: null, kitchenId: null, seasonId: null, productionOrderId: null, ...extra };
  }

  async function upload(token, id, bytes, fileName) {
    const form = new FormData();
    form.append('file', new Blob([bytes]), fileName);
    const r = await fetch(`${process.env.AMS_API_URL ?? 'http://localhost:5280'}/api/finance/transactions/${id}/attachment`, {
      method: 'PUT', headers: { authorization: `Bearer ${token}` }, body: form });
    const text = await r.text();
    let data;
    try { data = JSON.parse(text); } catch { data = text; }
    log(`  PUT /api/finance/transactions/${id}/attachment (${fileName}) -> ${r.status} ${data?.title ?? ''}`);
    return { status: r.status, data };
  }
}
