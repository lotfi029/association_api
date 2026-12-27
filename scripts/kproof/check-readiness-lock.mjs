// KITCHEN-API-FIX-6 (n2, W2): the readiness-lock rule, checked by reading the source (no database, no API).
//
// Rule: every handler that refreshes readiness or closes a plan - a call to RefreshForKitchenAsync,
// RefreshForRequestAsync, PlanCompletion.TryCloseAsync, or a helper that does one (TopUpService.ApplyAsync,
// new PlanReleaseService) - takes KitchenReadinessLock.AcquireAsync as its FIRST write: before that call, and before
// any SaveChangesAsync / Execute*Async / raw SQL / FOR UPDATE / sequence number / kitchen stock write in the same
// HandleAsync. Produce takes the lock first too, so every path takes the readiness lock before any row lock and the
// two can never wait on each other in reverse order.
//
// Usage: node scripts/kproof/check-readiness-lock.mjs   (exit 1 on a violation). fix6/fin10 spawn it; the kv2 runner runs it first.
import { readdirSync, readFileSync, statSync } from 'node:fs';
import { join, relative } from 'node:path';
import { fileURLToPath } from 'node:url';

const ROOT = join(fileURLToPath(new URL('.', import.meta.url)), '..', '..');
// --kitchen-root=<dir> checks another tree (the positive control: kv2 kro).
const kitchenArg = process.argv.find((a) => a.startsWith('--kitchen-root='));
const KITCHEN = kitchenArg ? kitchenArg.slice('--kitchen-root='.length) : join(ROOT, 'src', 'Modules', 'Kitchen');

// The helpers that implement the rule themselves (they take the lock, or run only inside a caller that has it).
// KV2-K2: the KV2 helpers - LineReadiness (line status from its materials), the
// delete engine - take the lock themselves or run only under a caller that has it.
const HELPERS = new Set(['LineReadiness.cs', 'KitchenDeleteEngine.cs', 'LineMaterials.cs', 'KitchenStockPostingClient.cs']);
// The contract's WRITE calls (stock.Post*/Create*/Receive*/Cancel*) are triggers; its reads are not.
const TRIGGERS = ['LineReadiness.RefreshAsync(', 'KitchenDeleteEngine.ExecuteAsync(', 'stock.Post', 'stock.Create', 'stock.Receive', 'stock.Cancel'];
const WRITES = ['SaveChangesAsync(', 'ExecuteUpdateAsync(', 'ExecuteDeleteAsync(', 'ExecuteSql', 'SqlQuery', 'FOR UPDATE', 'FOR NO KEY UPDATE', 'DocumentNumbering.NextAsync(', 'stock.Post', 'stock.Create', 'stock.Receive', 'stock.Cancel'];
const LOCK = 'KitchenReadinessLock.AcquireAsync(';
// Produce does not refresh, but it takes stock row locks - it must take the readiness lock first as well.
// RV4 (KIT-M1): the material write-off and return confirms read the reservation before decrementing kitchen stock.
// KV2-K2: every handler that posts kitchen stock through IKitchenStockPosting (run confirm, write-off and return confirm,
// transfer receive, close-out) takes the lock first - they all change a line's materials balance.
const ALSO = ['ConfirmProductionRun.cs', 'ConfirmMaterialWriteOff.cs', 'ConfirmKitchenReturn.cs', 'ReceiveKitchenTransfer.cs', 'CloseOutProductionLine.cs', 'ApproveProductionRequest.cs'];
// RV4 (N12): the kitchen ROW lock (FOR SHARE in EnsureKitchenWritableAsync, FOR UPDATE in CloseSeason) comes BEFORE the
// readiness advisory lock - kitchen row -> readiness advisory -> document rows, never the other way round.
const ROW_LOCKS = ['EnsureKitchenWritableAsync(', 'KitchenRowLock.'];

function* walk(dir) {
  for (const name of readdirSync(dir)) {
    const p = join(dir, name);
    if (statSync(p).isDirectory()) {
      if (name !== 'bin' && name !== 'obj' && name !== 'Migrations') yield* walk(p);
    } else if (name.endsWith('.cs')) yield p;
  }
}

// Code only: drop // and /// comments so a comment naming a method is never taken for a call.
const code = (text) => text.split(/\r?\n/).map((l) => l.replace(/\/\/.*$/, '')).join('\n');
const first = (s, needles) => Math.min(...needles.map((n) => { const i = s.indexOf(n); return i < 0 ? Infinity : i; }));

const failures = [];
const checked = [];
for (const file of walk(KITCHEN)) {
  const name = file.split(/[\\/]/).pop();
  if (HELPERS.has(name)) continue;
  const src = code(readFileSync(file, 'utf8'));
  const start = src.indexOf('HandleAsync(');
  if (start < 0) continue;
  const body = src.slice(start);
  const trigger = first(body, TRIGGERS);
  if (trigger === Infinity && !ALSO.includes(name)) continue;
  const rel = relative(ROOT, file).replaceAll('\\', '/');
  const lock = body.indexOf(LOCK);
  const write = Math.min(first(body, WRITES), trigger);
  const rowLock = first(body, ROW_LOCKS);
  if (lock < 0) failures.push(`${rel}: no ${LOCK}`);
  else if (rowLock !== Infinity && rowLock > lock) failures.push(`${rel}: the kitchen row lock comes after ${LOCK} (N12 order)`);
  else if (lock > write) failures.push(`${rel}: a write or refresh comes before ${LOCK}`);
  else checked.push(rel);
}

// ---------------- The request key comes before every other lock ----------------
// Rule: each step below runs through KitchenRequestOnce.RunAsync( as the first thing its HandleAsync does, so the key's lock is
// taken before the readiness lock and every row lock; a step that takes the readiness lock takes it before its first write and
// before it reads its line. Checked per handler class, because a file may hold two. The helper itself: the key's lock, then the
// stored row, then the step, then the new row.
const ONCE = 'KitchenRequestOnce.RunAsync(';
const ONCE_STEPS = [
  ['LinePurchaseOrder.cs', 'CreateLinePurchaseOrderHandler', true],
  ['ReceiveKitchenPurchase.cs', 'ReceiveKitchenPurchaseHandler', true],
  ['ConfirmKitchenReturn.cs', 'CreateKitchenReturnHandler', true],
  ['MealsOut.cs', 'CreateMealWasteHandler', false],
  ['CreateProductionExtra.cs', 'CreateProductionExtraHandler', true],
  ['LineOtherCostHandlers.cs', 'AddLineOtherCostHandler', false],
  ['MealsToWarehouse.cs', 'MoveMealsToWarehouseHandler', true],
  ['MealsToWarehouse.cs', 'ReturnMealsToKitchenHandler', true],
];
const ONCE_HELPER = 'KitchenRequestOnce.cs';
const ONCE_HELPER_ORDER = ['AdvisoryLock.AcquireXactAsync(', 'db.HandledRequests.AsNoTracking()', 'done = await act()', 'db.HandledRequests.Add('];
const onceChecked = [];
{
  const sources = new Map([...walk(KITCHEN)].map((f) => [f.split(/[\\/]/).pop(), code(readFileSync(f, 'utf8'))]));
  for (const [file, handler, takesLock] of ONCE_STEPS) {
    const src = sources.get(file) ?? '';
    const at = src.indexOf(`class ${handler}(`);
    const next = src.indexOf(' class ', at + 6);
    const text = at < 0 ? '' : src.slice(at, next < 0 ? undefined : next);
    const handle = text.indexOf('HandleAsync(');
    const guard = text.indexOf(ONCE);
    const lock = text.indexOf(LOCK);
    if (handle < 0) failures.push(`${file}: ${handler} not found`);
    else if (guard < handle) failures.push(`${file} ${handler}: no ${ONCE}`);
    else if (/\bawait\b|\bdb\./.test(text.slice(handle, guard))) failures.push(`${file} ${handler}: something runs before ${ONCE}`);
    else if (takesLock && lock < guard) failures.push(`${file} ${handler}: no ${LOCK} inside the step`);
    else if (takesLock && lock > first(text, [...WRITES, ...TRIGGERS, 'db.ProductionLines'])) failures.push(`${file} ${handler}: a write, a refresh or the line's read comes before ${LOCK}`);
    else onceChecked.push(`${file} ${handler}`);
  }
  const helper = sources.get(ONCE_HELPER) ?? '';
  const order = ONCE_HELPER_ORDER.map((n) => helper.indexOf(n));
  if (order.some((v, i) => v < 0 || (i > 0 && v < order[i - 1]))) failures.push(`${ONCE_HELPER}: not in the order ${ONCE_HELPER_ORDER.join(' → ')}`);
  const calls = [...sources].reduce((t, [, src]) => t + src.split(ONCE).length - 1, 0);
  if (calls !== ONCE_STEPS.length) failures.push(`${ONCE} is called ${calls} times, expected the ${ONCE_STEPS.length} steps listed here`);
}
for (const c of onceChecked) console.log(`  request key first: ${c}`);

// ---------------- KXF-3 (L4): the extra lock comes after the readiness lock, in EVERY Kitchen file ----------------
// R1: every extra write takes kitchen row → KitchenReadinessLock → ExtraLock (FOR UPDATE + status re-read). Every call to
// ExtraLock.LockAsync( - or to a helper that takes it without the readiness lock itself (EXTRA_LOCK_HELPERS) - must have
// KitchenReadinessLock.AcquireAsync( earlier in the same method (the text from its enclosing HandleAsync( / method start).
// Scans every .cs under src/Modules/Kitchen, not only command handlers.
const EXTRA_LOCK = 'ExtraLock.LockAsync(';
const EXTRA_LOCK_HELPERS = ['ExtraDocuments.ReRequestAsync(', 'ExtraPurchaseInbox.ReceivedAsync(', 'ExtraPurchaseInbox.CancelledAsync('];
// The helpers themselves: ExtraLock defines the lock; the two helpers run only under a caller that holds the readiness lock
// (their callers are checked through EXTRA_LOCK_HELPERS).
const EXTRA_LOCK_DEFINERS = new Set(['ExtraLock.cs', 'ExtraDocuments.cs', 'ExtraPurchaseInbox.cs']);
// The start of the member declaration enclosing position i: the last line before it that declares a method (an access
// modifier and a parameter list) - a local function inside a handler has no access modifier, so it never counts.
const memberStart = (src, i) => {
  let start = 0;
  for (const m of src.slice(0, i).matchAll(/\n[ \t]*(?:public|internal|private|protected)\b[^\n;=]*\(/g)) start = m.index;
  return start;
};
const extraChecked = [];
for (const file of walk(KITCHEN)) {
  const name = file.split(/[\\/]/).pop();
  if (EXTRA_LOCK_DEFINERS.has(name)) continue;
  const src = code(readFileSync(file, 'utf8'));
  const rel = relative(ROOT, file).replaceAll('\\', '/');
  let calls = 0;
  for (const needle of [EXTRA_LOCK, ...EXTRA_LOCK_HELPERS]) {
    for (let i = src.indexOf(needle); i >= 0; i = src.indexOf(needle, i + 1)) {
      calls += 1;
      const methodStart = memberStart(src, i);
      const lock = src.lastIndexOf(LOCK, i);
      if (lock < 0 || lock < methodStart) failures.push(`${rel}: ${needle} without ${LOCK} before it in the same method (R1)`);
    }
  }
  if (calls > 0) extraChecked.push(`${rel} (${calls})`);
}
for (const c of extraChecked) console.log(`  extra lock after readiness: ${c}`);

// ---------------- Finance rev. 2 (plan §6): the money-approval lock order ----------------
// Rule (RAP 2026-12: PayrollLock, rank 0, left with payroll): document row (TransactionLock) → sponsorship (SponsorshipLedger.LockAsync) →
// sponsor key (SponsorLock.AcquireAsync, RVF) → settled entry / entry (EntryLock.LockAsync) → loan + installments (LoanLedger.LockAsync / ReturnPayoutAsync) →
// PTY party keys (PartyLocks.AccountKey / PocketKey: the party pocket keys, sorted, both funds of a move) → accounts (LockAccountsAsync;
// TransactionApproval.ApproveAsync ends in it). The CLAUDE.md global order: document → loan / entry → party pocket keys → accounts. In TransactionApproval.cs the text order must be document → sponsorship → loan → entry → accounts
// (a document carries at most one of the three, CK_FinancialTransactions_OneLink), with PTY's PartyLedgerWriter.PlanAsync (which
// takes the party keys) between the entry and the accounts; in every other Finance handler (each
// HandleAsync segment) no lock may come after one that ranks lower. An entry approval takes the entry before the loan.
// --finance-root=<dir> checks another tree (the positive control).
const financeArg = process.argv.find((a) => a.startsWith('--finance-root='));
const FINANCE = financeArg ? financeArg.slice('--finance-root='.length) : join(ROOT, 'src', 'Modules', 'Finance');
const RANK = [
  ['TransactionLock.LockAsync(', 1],
  ['SponsorshipLedger.LockAsync(', 2],
  ['SponsorLock.AcquireAsync(', 2], // RVF (H3): the per-sponsor key - after the document (and sponsorship row), before accounts
  ['EntryLock.LockAsync(', 3],
  ['LoanProductLock.LockAsync(', 3.5], // the loan product's row - before any loan, party key or account
  ['LoanLedger.LockAsync(', 4],
  ['LoanLedger.ReturnPayoutAsync(', 4],
  ['PartyLocks.AccountKey(', 4.5], // PTY: party keys - after the loan / entry, before the accounts
  ['PartyLocks.PocketKey(', 4.5],
  ['MoneyLedgerEngine.LockAccountsAsync(', 5],
  ['MoneyLedgerEngine.LockAccountForEditAsync(', 5],
  ['TransactionApproval.ApproveAsync(', 5], // PTY: posts (and so locks the accounts) - e.g. a cross-fund move after its pocket keys
];
const APPROVAL_ORDER = ['TransactionLock.LockAsync(', 'SponsorshipLedger.LockAsync(', 'LoanLedger.LockAsync(', 'EntryLock.LockAsync(', 'PartyLedgerWriter.PlanAsync(', 'MoneyLedgerEngine.LockAccountsAsync('];
// association_docs#133: the strength of the account lock. Postings lock the accounts in id order FOR NO KEY UPDATE: a document saved
// earlier in the same transaction holds FOR KEY SHARE on its account, and under FOR UPDATE two such postings waited for each other
// (40P01). The one full FOR UPDATE is LockAccountForEditAsync, the first thing its handler awaits, so it never waits while it
// holds something. No other Finance file locks an account row itself.
const ACCOUNT_LOCKS = [
  ['LockAccountsAsync', 'ORDER BY \\"Id\\" FOR NO KEY UPDATE"'],
  ['LockAccountForEditAsync', '= {accountId} FOR UPDATE"'],
];
const EDIT_LOCK = 'MoneyLedgerEngine.LockAccountForEditAsync(';
const RAW_ACCOUNT_LOCK = /FinancialAccounts\\?"[^;]*\bFOR (?:NO KEY UPDATE|UPDATE|KEY SHARE|SHARE)\b/;
const RAW_FUND_LOCK = /\bFunds\\?"[^;]*\bFOR (?:NO KEY UPDATE|UPDATE|KEY SHARE|SHARE)\b/;
const financeChecked = [];
for (const file of walk(FINANCE)) {
  const name = file.split(/[\\/]/).pop();
  const src = code(readFileSync(file, 'utf8'));
  const rel = relative(ROOT, file).replaceAll('\\', '/');
  if (name === 'MoneyLedgerEngine.cs') {
    for (const [method, lock] of ACCOUNT_LOCKS) {
      const at = src.search(new RegExp(`public static (?:async )?Task ${method}\\(`));
      const body = at < 0 ? '' : src.slice(at, src.indexOf('.ToListAsync(', at));
      if (!body.includes(`FinancialAccounts\\"`) || !body.includes(lock)) failures.push(`${rel}: ${method} does not lock the account rows with «${lock}»`);
      else financeChecked.push(`${rel} (${method})`);
    }
    // association_docs#214: the funds are the last lock - inside the engine, in id order, after the accounts of the same posting.
    const post = src.slice(src.indexOf('Task<Result> PostAsync('), src.indexOf('Task<Result> CheckFundsAsync('));
    const accountsAt = post.indexOf('await LockAccountsAsync(');
    const fundsAt = post.indexOf('await CheckFundsAsync(');
    const fundLock = src.slice(src.indexOf('Task LockFundsAsync('));
    if (accountsAt < 0 || fundsAt < accountsAt) failures.push(`${rel}: PostAsync does not check the funds after it locks the accounts`);
    else if (!fundLock.includes('fin.\\"Funds\\"') || !fundLock.includes('ORDER BY \\"Id\\" FOR NO KEY UPDATE"')) failures.push(`${rel}: LockFundsAsync does not lock the fund rows in id order`);
    else financeChecked.push(`${rel} (accounts, then funds)`);
    continue;
  }
  if (RAW_FUND_LOCK.test(src)) failures.push(`${rel}: locks a fund row itself - only MoneyLedgerEngine does`);
  if (RAW_ACCOUNT_LOCK.test(src)) failures.push(`${rel}: locks an account row itself - only MoneyLedgerEngine does`);
  const edit = src.indexOf(EDIT_LOCK);
  if (edit >= 0) {
    const before = src.slice(src.lastIndexOf('HandleAsync(', edit), edit).replace(/await\s*$/, '');
    if (/\bawait\b|\bdb\./.test(before)) failures.push(`${rel}: something runs before ${EDIT_LOCK}`);
    else financeChecked.push(`${rel} (edit lock first)`);
  }
  // association_docs#157: a caller that locks the funds locks no account or document after it, posting aside (it takes its own again).
  for (const body of src.split('HandleAsync(')) {
    const funds = body.indexOf('MoneyLedgerEngine.LockFundsAsync(');
    if (funds < 0) continue;
    const next = body.slice(funds).search(/MoneyLedgerEngine\.(LockAccountsAsync|LockAccountForEditAsync|LockMainBoxAsync)\(|TransactionLock\.LockAsync\(|MainBox\.LockAsync\(/);
    if (next >= 0) failures.push(`${rel}: locks an account or a document after the funds - the funds are the last lock`);
    else financeChecked.push(`${rel} (funds last)`);
  }
  if (name === 'LoanLedger.cs') continue;
  if (name === 'PartyLedgerWriter.cs') {
    // PTY: the writer takes party keys only - it runs BEFORE the account lock (APPROVAL_ORDER), so it must never lock or post
    // accounts itself, and it must take at least one party key.
    const party = src.indexOf('PartyLocks.');
    const engine = src.search(/MoneyLedgerEngine\.(LockAccountsAsync|LockAccountForEditAsync|PostAsync)\(/);
    if (party < 0 || engine >= 0) failures.push(`${rel}: the party writer must take party keys and never lock or post accounts`);
    else financeChecked.push(`${rel} (party keys only)`);
    continue;
  }
  if (name === 'TransactionApproval.cs') {
    const at = APPROVAL_ORDER.map((n) => src.indexOf(n)).filter((i) => i >= 0);
    if (at.length < 4 || at.some((v, i) => i > 0 && v < at[i - 1])) failures.push(`${rel}: approval locks are not in the order ${APPROVAL_ORDER.join(' → ')}`);
    else financeChecked.push(`${rel} (${at.length} locks in order)`);
    continue;
  }
  src.split('HandleAsync(').slice(1).forEach((body, n) => {
    const seen = [];
    for (const [needle, rank] of RANK) {
      for (let i = body.indexOf(needle); i >= 0; i = body.indexOf(needle, i + 1)) seen.push({ i, rank, needle });
    }
    if (seen.length < 2) return;
    seen.sort((a, b) => a.i - b.i);
    for (let k = 1; k < seen.length; k++) {
      if (seen[k].rank < seen[k - 1].rank) {
        failures.push(`${rel} (handler ${n + 1}): ${seen[k].needle} comes after ${seen[k - 1].needle}`);
        return;
      }
    }
    financeChecked.push(`${rel} (handler ${n + 1})`);
  });
}
for (const c of financeChecked) console.log(`  finance lock order: ${c}`);


// ---------------- NWF N2: the from-needs presses take the need keys first ----------------
// Rule (lock order, N2 report): family link keys (FamilyLinkLock, shared; Beneficiaries' Move / Merge take them exclusive
// first) → need keys (NeedLocks.Keys, sorted, AcquireXactAsync) → every Inventory row lock, document number, purchase-order
// lock and save. In NeedPressUnit.cs the need keys come before the first write anywhere in the file (the per-kind helpers
// sit below HandleAsync and run only from it), the family keys before the need keys, and every helper call after the
// need keys. The orchestrator (NeedPress.cs) writes nothing: each unit runs in its own scope.
// --needs-root=<dir> checks another tree (the positive control).
const needsArg = process.argv.find((a) => a.startsWith('--needs-root='));
const NEEDS = needsArg ? needsArg.slice('--needs-root='.length) : join(ROOT, 'src', 'Modules', 'Inventory', 'Inventory.Application', 'Features', 'Needs');
const NEED_KEYS = 'NeedLocks.Keys(';
const FAMILY_KEYS = 'FamilyLinkLock.KeyFor';
const NEED_WRITES = ['SaveChangesAsync(', 'ExecuteUpdateAsync(', 'ExecuteDeleteAsync(', 'ExecuteSql', 'SqlQuery', 'FOR UPDATE', 'FOR NO KEY UPDATE', 'ForWriteAsync(',
  'DocumentNumbering.NextAsync(', 'DocumentNumber.NextAsync(', 'PurchaseOrderLock.', 'DocumentPosting.', 'LendingHandOver.ApplyAsync('];
const NEED_HELPERS = ['IssueAsync(', 'LendAsync(', 'BuyAsync('];
const needsChecked = [];
{
  const unitFile = join(NEEDS, 'NeedPressUnit.cs');
  const unit = code(readFileSync(unitFile, 'utf8'));
  const rel = relative(ROOT, unitFile).replaceAll('\\', '/');
  const keys = unit.indexOf(NEED_KEYS);
  const family = unit.indexOf(FAMILY_KEYS);
  const handle = unit.indexOf('HandleAsync(');
  const write = first(unit, NEED_WRITES);
  const handleBody = unit.slice(handle, unit.indexOf('private async', handle) < 0 ? undefined : unit.indexOf('private async', handle));
  const helperCall = first(handleBody, NEED_HELPERS.map((h) => ` ${h}`).concat(NEED_HELPERS.map((h) => `(${h}`)));
  const keysInHandle = handleBody.indexOf(NEED_KEYS);
  if (keys < 0 || keysInHandle < 0) failures.push(`${rel}: no ${NEED_KEYS} in HandleAsync`);
  else if (write < keys) failures.push(`${rel}: a write comes before the need keys (${NEED_KEYS})`);
  else if (family < 0 || family > keys) failures.push(`${rel}: the family link keys must come before the need keys`);
  else if (helperCall < keysInHandle) failures.push(`${rel}: a press helper runs before the need keys`);
  else needsChecked.push(rel);

  const pressFile = join(NEEDS, 'NeedPress.cs');
  const press = code(readFileSync(pressFile, 'utf8'));
  const prel = relative(ROOT, pressFile).replaceAll('\\', '/');
  if (first(press, NEED_WRITES) !== Infinity) failures.push(`${prel}: the orchestrator writes - every write belongs in a NeedPressUnit scope`);
  else needsChecked.push(prel);
}
// NWF N3: the Finance press (one file: the orchestrator ExpenseFromNeedsHandler, then the unit NeedExpenseUnitHandler).
// Same rule: in the unit the family key, then the need keys, before any write - Finance's own locks (TransactionLock, the
// shared «ترحيل» path TransactionSubmit, the account lock inside it) and the numbering included; the orchestrator writes
// nothing. --fin-needs-root=<dir> checks another tree (the positive control).
const finNeedsArg = process.argv.find((a) => a.startsWith('--fin-needs-root='));
const FIN_NEEDS = finNeedsArg ? finNeedsArg.slice('--fin-needs-root='.length) : join(ROOT, 'src', 'Modules', 'Finance', 'Finance.Application', 'Features', 'Needs');
{
  const file = join(FIN_NEEDS, 'ExpenseFromNeeds.cs');
  const text = code(readFileSync(file, 'utf8'));
  const rel = relative(ROOT, file).replaceAll('\\', '/');
  const unitAt = text.indexOf('class NeedExpenseUnitHandler');
  const pressAt = text.indexOf('class ExpenseFromNeedsHandler');
  const writes = NEED_WRITES.concat(['TransactionLock.', 'TransactionSubmit.', 'TransactionApproval.', 'MoneyLedgerEngine.']);
  if (unitAt < 0 || pressAt < 0 || pressAt > unitAt) failures.push(`${rel}: expected the orchestrator, then NeedExpenseUnitHandler`);
  else {
    const press = text.slice(pressAt, unitAt);
    const unit = text.slice(unitAt);
    const keys = unit.indexOf(NEED_KEYS);
    const family = unit.indexOf(FAMILY_KEYS);
    const write = first(unit, writes);
    if (first(press, writes) !== Infinity) failures.push(`${rel}: the orchestrator writes - every write belongs in a NeedExpenseUnitHandler scope`);
    else if (keys < 0) failures.push(`${rel}: no ${NEED_KEYS} in NeedExpenseUnitHandler`);
    else if (write < keys) failures.push(`${rel}: a write comes before the need keys (${NEED_KEYS})`);
    else if (family < 0 || family > keys) failures.push(`${rel}: the family link key must come before the need keys`);
    else needsChecked.push(rel);
  }
}
for (const c of needsChecked) console.log(`  need keys first: ${c}`);


for (const c of checked) console.log(`  lock first: ${c}`);
if (failures.length > 0) {
  for (const f of failures) console.error(`  FAIL ${f}`);
  console.error(`check-readiness-lock: ${failures.length} violation(s)`);
  process.exit(1);
}
console.log(`check-readiness-lock: ${checked.length} handlers take the readiness lock first; ${onceChecked.length} steps take the request key before it; ${extraChecked.length} files take the extra lock after it; ${financeChecked.length} finance lock-order checks pass; ${needsChecked.length} need-press files take the need keys first (Inventory + Finance)`);
