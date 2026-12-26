// association_docs#140: a loan is written off on the loan itself, in one step, and the write-off keeps its own record
// (fin.LoanWriteOffs, taken back in fin.LoanWriteOffReversals). The old way - a Draft simple entry somebody else posted - is gone, but an
// entry that waited on the day of the change is still finished or cancelled; the API makes none any more, so those are laid by psql
// (loanlib.mjs waitingWriteOff). The proofs of the old way in fin12 (7, 8, 9, 12) and fin15 (8) moved here.
//
//   0  setup: products, a funded loan account, loans paid out
//   1  one step: the record (amount, date, reason, file, who), the loan, the reports; no cash, no party row, no entry
//   2  refusals: no reason, a wrong file, an unknown loan, a loan not paid out, a pending collection
//   3  permissions: WriteOff alone, Manage alone, no fund; both do it. The reversal: as before, never without an entry permission
//   4  the double click; the database keeps one live write-off and refuses UPDATE, DELETE and TRUNCATE
//   5  the reversal: every column of the loan, its installments and allocations is what it was; a second round works
//   6  a collection of a written-off loan isn't reversed before the write-off
//   7  a waiting entry is posted (dated before a count of another account of the fund), once, with its record
//   8  a waiting reversal entry is posted; an entry older than the loan's last movement is refused
//   9  a waiting entry is cancelled, and locks an opening loan's figures until then
//  10  the migration's own copy, on old entries, rolled back: the figures of every day are the same before and after
//  11  the loan money check sees a loan and its record disagree
// Every step that changes a loan ends with the balance, loan and party checks at 0 rows.
import { readdirSync, readFileSync } from 'node:fs';
import { join } from 'node:path';
import { api, dayOffset, eq, fail, log, ok, REPO, sql1, suite, today, userToken } from './lib.mjs';
import { assertLoanConsistent, categoryId, concurrently, createAccount, expectError, financeFixture, FUND, grantPermission, setFundAccess, sqlScript } from './finlib.mjs';
import { borrower, collect, loanAccount, LOAN, loanRow, payout, product, registerLoan, setup, waitingWriteOff } from './loanlib.mjs';
import { newUser } from './rvlib.mjs';

const API = process.env.AMS_API_URL ?? 'http://localhost:5280';
const L = '/api/finance/loans';
const E = '/api/finance/entries';
const PDF = Buffer.from('%PDF-1.4\n% KPROOF write-off\n%%EOF\n', 'utf8');
const MIGRATIONS = join(REPO, 'src/Modules/Finance/Finance.Infrastructure/Persistence/Migrations');
const LOAN_CHECK = readFileSync(join(REPO, 'scripts', 'kproof', 'sql', 'fin_loan_check.sql'), 'utf8');
const PARTY_CHECK = readFileSync(join(REPO, 'scripts', 'kproof', 'sql', 'fin_party_check.sql'), 'utf8');

const cents = (n) => Math.round(Number(n) * 100) / 100;
const count = (q) => Number(sql1(`select count(*) from ${q}`));
const records = (loan) => count(`fin."LoanWriteOffs" where "LoanId" = '${loan}'`);
const live = (loan) => count(`fin."LoanWriteOffs" w where w."LoanId" = '${loan}'
  and not exists (select 1 from fin."LoanWriteOffReversals" r where r."WriteOffId" = w."Id")`);
const entryStatus = (id) => Number(sql1(`select "Status" from fin."SimpleEntries" where "Id" = '${id}'`));

/** Every column of the loan, its installments and its allocations, but the time of the last save. */
const image = (loan) => sql1(`select jsonb_build_object(
  'loan', (select to_jsonb(l) - 'UpdatedAtUtc' from fin."Loans" l where l."Id" = '${loan}'),
  'installments', (select jsonb_agg(to_jsonb(i) - 'UpdatedAtUtc' order by i."SeqNo") from fin."LoanInstallments" i where i."LoanId" = '${loan}'),
  'allocations', (select jsonb_agg(to_jsonb(a) - 'UpdatedAtUtc' order by a."Id") from fin."LoanAllocations" a where a."LoanId" = '${loan}'))::text`);

/** «طلب إعفاء»: the multipart form of the loan's window. Returns { status, data }. */
async function writeOff(token, loan, { reason = 'KPROOF وفاة المستفيد', file = null } = {}) {
  const form = new FormData();
  form.append('reason', reason);
  if (file) form.append('file', new Blob([file.bytes]), file.name);
  const res = await fetch(`${API}${L}/${loan}/write-off`, {
    method: 'POST', headers: { authorization: `Bearer ${token}`, accept: 'application/json' }, body: form });
  const text = await res.text();
  let data;
  try { data = JSON.parse(text); } catch { data = text; }
  log(`  POST ${L}/${loan}/write-off -> ${res.status} ${data?.title ?? ''}`);
  return { status: res.status, data };
}
const written = async (token, loan, opts) => {
  const r = await writeOff(token, loan, opts);
  if (r.status !== 201) fail(`write-off -> ${r.status} ${r.data?.title ?? ''} ${r.data?.detail ?? ''}`);
  return r.data.id;
};
const refused = async (token, loan, status, code, opts) => {
  const r = await writeOff(token, loan, opts);
  eq(r.status, status, 'write-off status');
  if (code) eq(r.data?.title, code, 'write-off code');
};

export default async function lwo1(f) {
  const s = suite('lwo1');
  const { admin } = f.tokens;
  const fin = await financeFixture(f, { loans: true });
  const fm = fin.tokens.financemanager;
  const acc = fin.tokens.accountant;
  const officer = fin.tokens.loansofficer;
  const fmId = fin.users.financemanager.id;
  const loanFund = FUND.loan();
  const ctx = {};

  const checks = (label) => {
    assertLoanConsistent(label);
    eq(sqlScript(PARTY_CHECK), '', `${label}: fin_party_check.sql`);
  };
  const outstanding = async (asOf = today()) => {
    const p = await api('GET', `/api/finance/reports/position?asOf=${asOf}`, fm);
    return cents(p.funds.find((x) => x.fundId === loanFund)?.loans ?? 0);
  };
  const summary = () => api('GET', `${L}/fund-summary`, fm);
  const detail = (loan, token = fm) => api('GET', `${L}/${loan}`, token);
  const reversePath = (loan, id) => `${L}/${loan}/write-offs/${id}/reverse`;
  const remaining = async (loan) => (await detail(loan)).loan.figures.remaining;
  const newBorrower = async (name) => (await borrower(f, acc, { center: ctx.base.center, village: ctx.base.village, name })).id;
  /** A loan of 1,200 in 12 months, paid out on `date`, with `collected` collected the same day. */
  const activeLoan = async (name, { date = today(), collected = 0 } = {}) => {
    const loan = await registerLoan(acc, { borrowerId: await newBorrower(name), productId: ctx.product, projectId: ctx.base.project, registrationDate: date });
    await payout(acc, fm, loan, ctx.account, { date });
    if (collected) await collect(acc, fm, loan, ctx.account, collected, { date });
    eq(loanRow(loan).status, LOAN.Active, `${name}: Active`);
    return loan;
  };

  await s.proof(0, 'Setup: a center, a product (1,200 / 12), a loan account funded 41 days back, a loan with 250 collected', async () => {
    ctx.base = await setup(f, fm, 'LWO');
    ctx.product = await product(f, fm, { name: 'LWO 1200', amount: 1200, rate: 0, months: 12 });
    ctx.account = await loanAccount(f, fm, { label: 'خزينة LWO', fund: 30000, date: dayOffset(-41) });
    ctx.loan = await activeLoan('إعفاء', { collected: 250 });
    checks('lwo1 0');
  });

  await s.proof(1, 'One step: the loan is written off, the record keeps amount, date, reason, file and who; the reports drop by T; no cash, party row or entry', async () => {
    ctx.before = image(ctx.loan);
    ctx.owed = await outstanding();
    const s0 = await summary();
    const rows0 = { ledger: count('fin."MoneyLedger"'), party: count('fin."PartyLedger"'), entries: count('fin."SimpleEntries"') };
    const reason = `KPROOF وفاة المستفيد ${f.tag}`;
    const id = await written(fm, ctx.loan, { reason, file: { name: 'شهادة الوفاة.pdf', bytes: PDF } });
    ctx.writeOff = id;

    eq(sql1(`select "Amount" || ' ' || "Date" || ' ' || "Reason" || ' ' || "AttachmentFileName" || ' ' || "WrittenOffBy" || ' ' || coalesce("SourceEntryId"::text, '-')
      from fin."LoanWriteOffs" where "Id" = '${id}' and "LoanId" = '${ctx.loan}'`), `950.00 ${today()} ${reason} شهادة الوفاة.pdf ${fmId} -`, 'the record');
    eq(loanRow(ctx.loan).status, LOAN.WrittenOff, 'WrittenOff');
    const d = await detail(ctx.loan);
    eq(d.loan.figures.remaining, 0, 'nothing remains');
    eq(d.loan.figures.displayStatus, 'WrittenOff', 'معفى');
    eq(d.loan.writtenOffAmount, 950, 'writtenOffAmount');
    eq(d.writeOffs.length, 1, 'the loan shows its write-off');
    const w = d.writeOffs[0];
    eq(`${w.id} ${w.date} ${w.amount} ${w.reason} ${w.hasAttachment} ${w.attachmentFileName} ${w.writtenOffBy} ${w.reversal}`,
      `${id} ${today()} 950 ${reason} true شهادة الوفاة.pdf ${fmId} null`, 'the write-off as the loan page reads it');
    ok(w.writtenOffByName, 'the name of who did it');

    const s1 = await summary();
    eq(cents(s0.outstandingWithBorrowers - s1.outstandingWithBorrowers), 950, 'fund summary: outstanding');
    eq(cents(s1.writeOffs - s0.writeOffs), 950, 'fund summary: write-offs');
    eq(s1.closingCash, s0.closingCash, 'fund summary: cash');
    eq(cents(ctx.owed - await outstanding()), 950, '«ما نملكه وما علينا»: the loans');
    eq(count('fin."MoneyLedger"'), rows0.ledger, 'no MoneyLedger row');
    eq(count('fin."PartyLedger"'), rows0.party, 'no PartyLedger row');
    eq(count('fin."SimpleEntries"'), rows0.entries, 'no simple entry');

    const file = await fetch(`${API}${L}/${ctx.loan}/write-offs/${id}/attachment`, { headers: { authorization: `Bearer ${acc}` } });
    eq(file.status, 200, 'the file opens for who sees the loan');
    ok(Buffer.from(await file.arrayBuffer()).equals(PDF), 'the same bytes');
    await expectError('GET', `${L}/${ctx.loan}/write-offs/${id}/attachment`, f.tokens.cook, undefined, 403);
    checks('lwo1 1');
  });

  await s.proof(2, 'Refusals: no reason, a wrong file, an unknown loan, a loan not paid out, a pending collection - and nothing is saved', async () => {
    const loan = await activeLoan('رفض');
    ctx.spare = loan;
    const before = image(loan);
    await refused(fm, loan, 400, null, { reason: '   ' });
    await refused(fm, loan, 400, 'Finance.AttachmentContentMismatch', { file: { name: 'x.pdf', bytes: Buffer.from('MZ not a pdf') } });
    await refused(fm, loan, 400, 'Finance.AttachmentExtension', { file: { name: 'x.exe', bytes: Buffer.from('MZ') } });
    await refused(fm, '00000000-0000-0000-0000-000000000001', 404, 'Loan.NotFound');
    const draft = await registerLoan(acc, { borrowerId: await newBorrower('مسودة'), productId: ctx.product, projectId: ctx.base.project });
    await refused(fm, draft, 409, 'Loan.NotActive');

    // No route leaves a collection pending any more (NOAPP); one from before may still be there.
    const pending = sql1('select gen_random_uuid()');
    sqlScript(`INSERT INTO fin."FinancialTransactions"("Id","Number","Type","Date","Amount","AccountId","FundId","FundKind","IsInterFund","CategoryId","LoanId","Status",
        "IsSystemGenerated","NeedsReview","IsActive","CreatedAtUtc","CreatedBy","Source")
      VALUES ('${pending}', 'KPW-P-${f.tag}', 1, '${today()}', 100, '${ctx.account}', '${loanFund}', 4, false, '${categoryId('LOAN-REPAY')}', '${loan}', 2, false, false, true, now(), '${fmId}', 5);`);
    try {
      await refused(fm, loan, 409, 'Loan.HasPendingCollections');
    } finally {
      await api('POST', `/api/finance/transactions/${pending}/cancel`, fm, { reason: 'KPROOF' }, [204]);
    }

    eq(image(loan), before, 'the loan is untouched');
    eq(records(loan) + records(draft), 0, 'no record');
    checks('lwo1 2');
  });

  await s.proof(3, 'Permissions: WriteOff alone, Manage alone and no fund are refused; both write it off. Without an entry permission the reversal stays refused', async () => {
    const loan = await activeLoan('صلاحيات');
    await refused(acc, loan, 403); // Manage, no WriteOff
    await refused(officer, loan, 403);
    const user = await newUser(admin, 'lwo1ask');
    for (const p of ['Finance.Loans.View', 'Finance.Loans.WriteOff']) await grantPermission(admin, user, p);
    await refused(await userToken(admin, user), loan, 403); // could ask before, never post
    await grantPermission(admin, user, 'Finance.Loans.Manage');
    const both = await userToken(admin, user);
    await refused(both, loan, 404, 'Loan.NotFound');
    eq(records(loan), 0, 'nothing written so far');
    await setFundAccess(admin, loanFund, user.id, true);
    const id = await written(both, loan);
    eq(sql1(`select "WrittenOffBy" from fin."LoanWriteOffs" where "Id" = '${id}'`), user.id, 'who did it');
    await expectError('POST', reversePath(loan, id), both, { reason: 'KPROOF' }, 403);
    await expectError('POST', reversePath(loan, id), officer, { reason: 'KPROOF' }, 403);
    eq(live(loan), 1, 'still written off');
    checks('lwo1 3');
  });

  await s.proof(4, 'The double click writes one record; the database keeps one live write-off and refuses UPDATE, DELETE and TRUNCATE', async () => {
    const loan = await activeLoan('نقرتان');
    const pair = await concurrently(() => writeOff(fm, loan), () => writeOff(fm, loan));
    eq(pair.map((r) => r.status).sort().join(' '), '201 409', 'one of the two');
    eq(pair.find((r) => r.status === 409).data.title, 'Loan.NotActive', 'the other finds it written off');
    eq(records(loan), 1, 'one record');

    const attempt = (op, statement) => `BEGIN ${statement}; INSERT INTO proof_result VALUES ('${op}', 'NO ERROR');
  EXCEPTION WHEN others THEN INSERT INTO proof_result VALUES ('${op}', SQLERRM); END;`;
    const out = sqlScript(`
BEGIN;
CREATE TEMP TABLE proof_result(op text, outcome text) ON COMMIT DROP;
DO $proof$
DECLARE kept uuid;
BEGIN
  SELECT "Id" INTO kept FROM fin."LoanWriteOffs" WHERE "LoanId" = '${loan}';
  ${attempt('second', `INSERT INTO fin."LoanWriteOffs"("Id","LoanId","Amount","Date","Reason","WrittenOffBy","WrittenOffAtUtc")
    VALUES (gen_random_uuid(), '${loan}', 1, current_date, 'KPROOF', gen_random_uuid(), now())`)}
  INSERT INTO fin."LoanWriteOffReversals"("Id","WriteOffId","Date","Reason","ReversedBy","ReversedAtUtc")
    VALUES (gen_random_uuid(), kept, current_date, 'KPROOF', gen_random_uuid(), now());
  ${attempt('reversed twice', `INSERT INTO fin."LoanWriteOffReversals"("Id","WriteOffId","Date","Reason","ReversedBy","ReversedAtUtc")
    VALUES (gen_random_uuid(), kept, current_date, 'KPROOF', gen_random_uuid(), now())`)}
  ${attempt('update', 'UPDATE fin."LoanWriteOffs" SET "Amount" = 1 WHERE "Id" = kept')}
  ${attempt('delete', 'DELETE FROM fin."LoanWriteOffReversals" WHERE "WriteOffId" = kept')}
  ${attempt('delete write-off', 'DELETE FROM fin."LoanWriteOffs" WHERE "Id" = kept')}
  ${attempt('update reversal', 'UPDATE fin."LoanWriteOffReversals" SET "Reason" = \'x\' WHERE "WriteOffId" = kept')}
  ${attempt('truncate', 'TRUNCATE fin."LoanWriteOffs" CASCADE')}
  ${attempt('truncate reversals', 'TRUNCATE fin."LoanWriteOffReversals"')}
END $proof$;
SELECT op || ' => ' || outcome FROM proof_result;
ROLLBACK;
`);
    log(`lwo1 4:\n${out}`);
    const lines = Object.fromEntries(out.split('\n').map((l) => l.split(' => ')));
    ok(/already has a live write-off/.test(lines.second ?? ''), 'a second live write-off is refused');
    ok(/UX_LoanWriteOffReversals_WriteOffId/.test(lines['reversed twice'] ?? ''), 'a second reversal is refused');
    for (const op of ['update', 'delete', 'delete write-off', 'update reversal', 'truncate', 'truncate reversals']) ok(/is insert-only/.test(lines[op] ?? ''), `${op} is refused`);
    eq(live(loan), 1, 'rolled back');
    checks('lwo1 4');
  });

  await s.proof(5, 'The reversal needs a reason, is dated today and gives back exactly the loan it was; then it is collected and written off again', async () => {
    await expectError('POST', reversePath(ctx.loan, ctx.writeOff), fm, { reason: '' }, 400);
    await expectError('POST', reversePath(ctx.spare, ctx.writeOff), fm, { reason: 'KPROOF' }, 404, 'Loan.WriteOffNotFound'); // another loan's
    const forgiven = await outstanding(); // other loans were paid out since proof 1
    await api('POST', reversePath(ctx.loan, ctx.writeOff), acc, { reason: 'KPROOF سُجّل بالخطأ' }, [204]); // Manage and Entries.Create, as before
    eq(image(ctx.loan), ctx.before, 'every column of the loan, its installments and its allocations');
    eq(cents(await outstanding() - forgiven), 950, '«ما نملكه وما علينا» is back');
    const w = (await detail(ctx.loan)).writeOffs[0];
    eq(`${w.reversal?.date} ${w.reversal?.reason} ${w.reversal?.reversedBy}`, `${today()} KPROOF سُجّل بالخطأ ${fin.users.accountant.id}`, 'the reversal on the loan page');
    ok(w.reversal.reversedByName, 'the name of who took it back');
    await expectError('POST', reversePath(ctx.loan, ctx.writeOff), fm, { reason: 'KPROOF' }, 409, 'Loan.InvalidTransition');
    checks('lwo1 5 reversed');

    await collect(acc, fm, ctx.loan, ctx.account, 50);
    ctx.second = await written(fm, ctx.loan);
    const d = await detail(ctx.loan);
    eq(d.writeOffs.map((x) => `${x.amount}:${x.reversal !== null}`).join(' '), '900:false 950:true', 'both rounds, newest first');
    eq(live(ctx.loan), 1, 'one live');
    checks('lwo1 5');
  });

  await s.proof(6, 'A collection of a written-off loan is reversed only after the write-off (409 Loan.ReverseWriteOffFirst)', async () => {
    const c = sql1(`select "Id" from fin."FinancialTransactions" where "LoanId" = '${ctx.loan}' and "Type" = 1 and "Amount" = 50`);
    const body = await expectError('POST', `/api/finance/transactions/${c}/reverse`, fm, { reason: 'KPROOF' }, 409, 'Loan.ReverseWriteOffFirst');
    ok(body.detail.includes('اعكس الإعفاء أولًا'), 'the Arabic text names the order');
    eq(count(`fin."FinancialTransactions" where "ReversesTransactionId" = '${c}'`), 0, 'no reversal saved');
  });

  await s.proof(7, 'A waiting entry from before is posted by the old route, once, with its record - also when an account of the fund was counted after its date', async () => {
    const day = dayOffset(-35);
    const loan = await activeLoan('مسودة قديمة', { date: dayOffset(-40) });
    // The loan's own dates decide: a count of another account of the fund, five days after the entry, closes nothing for it.
    const R = '/api/finance/reconciliations';
    const counted = await createAccount(fm, { nameAr: `KPROOF-خزينة جرد LWO ${f.tag}`, fundId: loanFund, opening: 1000, date: dayOffset(-39) });
    const r = (await api('POST', R, fm, { accountId: counted, kind: 'CashCount', asOfDate: dayOffset(-30), notes: `KPROOF LWO ${f.tag}` })).id;
    await api('PUT', `${R}/${r}/cash-count`, fm, { lines: [{ denomination: 200, count: 5 }] }, [204]);
    await api('POST', `${R}/${r}/submit`, fm, { reason: null }, [200, 204]);

    const entry = waitingWriteOff(f, loan, { date: day, createdBy: fmId, reason: 'KPROOF طلب قديم' });
    await refused(fm, loan, 409, 'Loan.WriteOffDraftWaiting');
    const owed = { dayBefore: await outstanding(dayOffset(-36)), day: await outstanding(day), now: await outstanding() };
    await expectError('POST', `${E}/${entry}/submit`, f.tokens.cook, undefined, 403);
    await setFundAccess(admin, loanFund, fin.users.loansofficer.id, true);
    await api('POST', `${E}/${entry}/submit`, officer, undefined, [204]); // Loans.Manage posts it, as before
    eq(entryStatus(entry), 3, 'the entry is posted');
    eq(loanRow(loan).status, LOAN.WrittenOff, 'the loan is WrittenOff');
    eq(sql1(`select "Amount" || ' ' || "Date" || ' ' || "Reason" || ' ' || "WrittenOffBy" from fin."LoanWriteOffs" where "SourceEntryId" = '${entry}'`),
      `1200.00 ${day} KPROOF طلب قديم ${fin.users.loansofficer.id}`, 'its record');
    eq(cents(owed.dayBefore - await outstanding(dayOffset(-36))), 0, 'the day before it: the same');
    eq(cents(owed.day - await outstanding(day)), 1200, 'from its own date: down by T');
    eq(cents(owed.now - await outstanding()), 1200, 'today: down by T');
    await expectError('POST', `${E}/${entry}/submit`, fm, undefined, 409, 'Entry.InvalidTransition');
    eq(records(loan), 1, 'one record');
    eq(sqlScript('BEGIN; SELECT fin.copy_loan_write_offs(); ROLLBACK;'), '0', 'the copy at the next start finds nothing to add');

    // Taken back on the loan, not by a new mirror entry; the old entry does not stay standing.
    await expectError('POST', `${E}/${entry}/reverse`, fm, { reason: 'KPROOF' }, 409, 'Entry.WriteOffOnLoan');
    await api('POST', reversePath(loan, (await detail(loan)).writeOffs[0].id), fm, { reason: 'KPROOF' }, [204]);
    eq(entryStatus(entry), 6, 'the entry is Reversed too');
    eq(await remaining(loan), 1200, 'the loan owes it again');
    eq(await outstanding(), owed.now, 'what borrowers owe is back');
    eq(sqlScript('BEGIN; SELECT fin.copy_loan_write_offs(); ROLLBACK;'), '0', 'and still nothing to copy');
    checks('lwo1 7');
  });

  await s.proof(8, 'A waiting reversal entry is posted and gets its record; an entry whose amount or date the loan has moved past is refused (409 Loan.WriteOffStale)', async () => {
    const loan = await activeLoan('عكس قديم');
    const before = image(loan);
    const entry = waitingWriteOff(f, loan, { createdBy: fmId, status: 2 }); // Pending: left from the approvals
    await api('POST', `${E}/${entry}/submit`, fm, undefined, [204]);
    const mirror = waitingWriteOff(f, loan, { createdBy: fmId, reason: 'KPROOF عكس قديم', reversalOf: entry });
    await api('POST', `${E}/${mirror}/submit`, fm, undefined, [204]);
    eq(`${entryStatus(entry)} ${entryStatus(mirror)}`, '6 3', 'the pair');
    eq(sql1(`select r."Date" || ' ' || r."Reason" from fin."LoanWriteOffReversals" r join fin."LoanWriteOffs" w on w."Id" = r."WriteOffId" where w."SourceEntryId" = '${entry}'`),
      `${today()} KPROOF عكس قديم`, 'the reversal record');
    eq(image(loan), before, 'the loan is what it was');

    const stale = waitingWriteOff(f, loan, { createdBy: fmId });
    await collect(acc, fm, loan, ctx.account, 100);
    await expectError('POST', `${E}/${stale}/submit`, fm, undefined, 409, 'Loan.WriteOffStale');
    await api('POST', `${E}/${stale}/cancel`, fm, undefined, [204]);
    const early = waitingWriteOff(f, loan, { createdBy: fmId, date: dayOffset(-1) }); // T fits, but the collection is of today
    await expectError('POST', `${E}/${early}/submit`, fm, undefined, 409, 'Loan.WriteOffStale');
    await api('POST', `${E}/${early}/cancel`, fm, undefined, [204]);
    eq(live(loan), 0, 'not written off');
    checks('lwo1 8');
  });

  await s.proof(9, 'A waiting entry is cancelled: no record, the loan is untouched, and it can be written off on the loan; until then it locks an opening loan', async () => {
    const loan = await activeLoan('إلغاء قديم');
    const before = image(loan);
    const entry = waitingWriteOff(f, loan, { createdBy: fmId });
    await api('POST', `${E}/${entry}/cancel`, fm, undefined, [204]);
    eq(entryStatus(entry), 5, 'Cancelled');
    eq(records(loan), 0, 'no record');
    eq(image(loan), before, 'the loan is untouched');
    await written(fm, loan);

    const opening = (await api('POST', `${L}/opening`, fm, {
      borrowerId: await newBorrower('قائم'), newBorrower: null, productId: ctx.product, projectId: ctx.base.project, registrationDate: dayOffset(-40),
      executionDateOverride: dayOffset(-40), guarantor: null, notes: 'KPROOF', collectedToDate: 300, asOfDate: today(),
    }, [201])).id;
    await api('POST', `${L}/${opening}/activate`, fm, undefined, [204]);
    const waiting = waitingWriteOff(f, opening, { createdBy: fmId });
    await expectError('POST', `${L}/${opening}/cancel`, fm, { reason: 'KPROOF' }, 409, 'Loan.OpeningLocked');
    await api('POST', `${E}/${waiting}/cancel`, fm, undefined, [204]);
    const owed = await outstanding();
    const id = await written(fm, opening);
    eq(cents(owed - await outstanding()), 900, 'an opening loan: what remains leaves the position');
    await api('POST', reversePath(opening, id), fm, { reason: 'KPROOF' }, [204]);
    await api('POST', `${L}/${opening}/cancel`, fm, { reason: 'KPROOF أدخل خطأ' }, [204]);
    checks('lwo1 9');
  });

  await s.proof(10, 'The migration\'s own copy on old entries (rolled back): two rounds, the file, who and when; every day\'s figure is the same; a second run adds nothing', async () => {
    const file = readdirSync(MIGRATIONS).find((n) => /^\d{14}_LoanWriteOffs\.cs$/.test(n)) ?? fail('the LoanWriteOffs migration is missing');
    const source = readFileSync(join(MIGRATIONS, file), 'utf8');
    const copy = source.match(/"""\s*(CREATE OR REPLACE FUNCTION fin\.copy_loan_write_offs\(\)[\s\S]*?)"""/)?.[1] ?? fail('the copy function is not in the migration');
    ok(source.includes('PERFORM fin.copy_loan_write_offs()'), 'the migration runs it');
    const loan = await activeLoan('نسخ', { date: dayOffset(-40) });
    const nobody = await activeLoan('بلا منفذ');
    const other = await activeLoan('ينتظر');
    const number = sql1(`select "Number" from fin."Loans" where "Id" = '${loan}'`);

    const category = categoryId('WRITE-OFF');
    const [first, back, second, orphan] = [1, 2, 3, 4].map(() => sql1('select gen_random_uuid()'));
    let n = 0;
    const row = (id, loanId, status, date, by, { reversalOf = null, reversedBy = null, file: path = null } = {}) => `INSERT INTO fin."SimpleEntries"("Id","Number","Template","Date","Amount",
        "FromPlace","ToPlace","FromCategoryId","ToCategoryId","FundId","LoanId","Description","Reason","Status","ReversalOfId","AttachmentPath","AttachmentFileName","AttachmentContentType",
        "IsSystemGenerated","IsActive","CreatedAtUtc","CreatedBy","ApprovedBy","ApprovedAtUtc")
      VALUES ('${id}', 'KPM${f.tag}${(n += 1)}', 5, '${date}', 1200, ${reversalOf ? '1, 6' : '6, 1'}, ${reversalOf ? `'${category}', NULL` : `NULL, '${category}'`}, '${loanFund}', '${loanId}',
        'KPROOF', 'KPROOF ${date}', ${status}, ${reversalOf ? `'${reversalOf}'` : 'NULL'}, ${path ? `'${path}', 'old.pdf', 'application/pdf'` : 'NULL, NULL, NULL'},
        false, true, '${date}'::timestamptz, ${by}, ${by}, '${date}'::timestamptz + interval '10 hours');
      ${reversedBy ? `UPDATE fin."SimpleEntries" SET "Status" = 6, "ReversedByEntryId" = '${id}' WHERE "Id" = '${reversedBy}';` : ''}`;
    // The figure of one day, as the reports read it: before the change from the entries, after it from the record.
    const old = `(select coalesce(sum(e."Amount"), 0) from fin."SimpleEntries" e where e."LoanId" = '${loan}' and e."Template" = 5 and e."ReversalOfId" is null and e."Date" <= d.day
      and (e."Status" = 3 or e."Status" = 6 and not exists (select 1 from fin."SimpleEntries" m where m."Id" = e."ReversedByEntryId" and m."Date" <= d.day)))`;
    const now = `(select coalesce(sum(w."Amount"), 0) from fin."LoanWriteOffs" w where w."LoanId" = '${loan}' and w."Date" <= d.day
      and not exists (select 1 from fin."LoanWriteOffReversals" r where r."WriteOffId" = w."Id" and r."Date" <= d.day))`;
    const who = `'${fmId}'`;
    const out = sqlScript(`
BEGIN;
${row(first, loan, 3, dayOffset(-20), who)}
${row(back, loan, 3, dayOffset(-15), who, { reversalOf: first, reversedBy: first })}
${row(second, loan, 3, dayOffset(-10), who, { file: 'Finance/Entry/old.pdf' })}
${row(orphan, nobody, 3, dayOffset(-10), 'NULL')}
${row(sql1('select gen_random_uuid()'), other, 1, dayOffset(-5), who)}
UPDATE fin."Loans" SET "WrittenOffAmount" = 1200, "Status" = 6 WHERE "Id" = '${loan}';
CREATE TEMP TABLE lwo_days ON COMMIT DROP AS
  SELECT g::date AS day FROM generate_series('${dayOffset(-25)}'::timestamp, '${today()}'::timestamp, interval '1 day') g;
CREATE TEMP TABLE lwo_old ON COMMIT DROP AS SELECT d.day, ${old} AS amount FROM lwo_days d;
${copy}
SELECT 'first ' || fin.copy_loan_write_offs();
SELECT 'again ' || fin.copy_loan_write_offs();
SELECT 'days ' || count(*) || ' written-off ' || count(*) FILTER (WHERE x.was > 0) || ' differ ' || count(*) FILTER (WHERE x.was <> x.is_now)
  FROM (SELECT o.amount AS was, ${now} AS is_now FROM lwo_days d JOIN lwo_old o ON o.day = d.day) x;
SELECT 'record ' || w."Date" || ' ' || w."Amount" || ' ' || w."Reason" || ' ' || coalesce(w."AttachmentPath" || ' ' || w."AttachmentFileName", '-')
    || ' ' || (w."WrittenOffBy" = e."ApprovedBy" AND w."WrittenOffAtUtc" = e."ApprovedAtUtc")::text
    || ' ' || coalesce(r."Date" || ' ' || r."Reason" || ' ' || (r."ReversedBy" = m."ApprovedBy" AND r."ReversedAtUtc" = m."ApprovedAtUtc")::text, '-')
  FROM fin."LoanWriteOffs" w JOIN fin."SimpleEntries" e ON e."Id" = w."SourceEntryId" LEFT JOIN fin."LoanWriteOffReversals" r ON r."WriteOffId" = w."Id"
    LEFT JOIN fin."SimpleEntries" m ON m."Id" = e."ReversedByEntryId" WHERE w."LoanId" = '${loan}' ORDER BY w."Date";
SELECT 'left out ' || count(*) FROM fin."LoanWriteOffs" WHERE "LoanId" IN ('${nobody}', '${other}');
SELECT 'check ' || count(*) FROM (${LOAN_CHECK.trim().replace(/;$/, '')}
) c WHERE c.item = '${number}';
ROLLBACK;
`);
    log(`lwo1 10:\n${out}`);
    const line = (key) => out.split('\n').filter((l) => l.startsWith(`${key} `)).map((l) => l.slice(key.length + 1));
    eq(line('first')[0], '3', 'two write-offs and one reversal copied');
    eq(line('again')[0], '0', 'a second run adds nothing');
    eq(line('days')[0], '26 written-off 16 differ 0', 'the written-off amount of every day');
    eq(line('record').join(' | '), [
      `${dayOffset(-20)} 1200.00 KPROOF ${dayOffset(-20)} - true ${dayOffset(-15)} KPROOF ${dayOffset(-15)} true`,
      `${dayOffset(-10)} 1200.00 KPROOF ${dayOffset(-10)} Finance/Entry/old.pdf old.pdf true -`,
    ].join(' | '), 'the two rounds: date, amount, reason, file, who and when');
    eq(line('left out')[0], '0', 'the entry with nobody on it is left out (and named in a WARNING); a waiting one is not a write-off');
    eq(line('check')[0], '0', 'the loan and its record agree');
    eq(records(loan), 0, 'rolled back');
    checks('lwo1 10');
  });

  await s.proof(11, 'fin_loan_check.sql shows a loan whose written-off amount is not its record\'s (rolled back)', async () => {
    const number = sql1(`select "Number" from fin."Loans" where "Id" = '${ctx.loan}'`);
    const out = sqlScript(`BEGIN;\nUPDATE fin."Loans" SET "WrittenOffAmount" = "WrittenOffAmount" - 1 WHERE "Id" = '${ctx.loan}';\n${LOAN_CHECK}\nROLLBACK;\n`);
    eq(out, `writeoff|${number}|899.00|900.00`, 'the one problem');
    checks('lwo1 11');
  });

  return s.results;
}
