// KITCHEN-API-FIX-6 (n2, W2): the readiness-lock rule, checked by reading the source (no database, no API).
//
// Rule: every handler that refreshes readiness or closes a plan - a call to RefreshForKitchenAsync,
// RefreshForRequestAsync, PlanCompletion.TryCloseAsync, or a helper that does one (TopUpService.ApplyAsync,
// new PlanReleaseService) - takes KitchenReadinessLock.AcquireAsync as its FIRST write: before that call, and before
// any SaveChangesAsync / Execute*Async / raw SQL / FOR UPDATE / sequence number / kitchen stock write in the same
// HandleAsync. Produce takes the lock first too, so every path takes the readiness lock before any row lock and the
// two can never wait on each other in reverse order.
//
// Usage: node scripts/kproof/check-readiness-lock.mjs   (exit 1 on a violation). run.mjs calls it first.
import { readdirSync, readFileSync, statSync } from 'node:fs';
import { join, relative } from 'node:path';
import { fileURLToPath } from 'node:url';

const ROOT = join(fileURLToPath(new URL('.', import.meta.url)), '..', '..');
const KITCHEN = join(ROOT, 'src', 'Modules', 'Kitchen');

// The helpers that implement the rule themselves (they take the lock, or run only inside a caller that has it).
const HELPERS = new Set(['ProductionReadinessService.cs', 'PlanCompletion.cs', 'TopUpService.cs', 'PlanReleaseService.cs', 'KitchenFreeStock.cs']);
const TRIGGERS = ['RefreshForKitchenAsync(', 'RefreshForRequestAsync(', 'PlanCompletion.TryCloseAsync(', 'TopUpService.ApplyAsync(', 'new PlanReleaseService('];
const WRITES = ['SaveChangesAsync(', 'ExecuteUpdateAsync(', 'ExecuteDeleteAsync(', 'ExecuteSql', 'SqlQuery', 'FOR UPDATE', 'DocumentNumbering.NextAsync(', 'KitchenStockEngine.'];
const LOCK = 'KitchenReadinessLock.AcquireAsync(';
// Produce does not refresh, but it takes stock row locks - it must take the readiness lock first as well.
// RV4 (KIT-M1): the material write-off and return confirms read the reservation before decrementing kitchen stock.
const ALSO = ['ProduceProductionOrder.cs', 'ConfirmMaterialWriteOff.cs', 'ConfirmMaterialReturn.cs'];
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

for (const c of checked) console.log(`  lock first: ${c}`);
if (failures.length > 0) {
  for (const f of failures) console.error(`  FAIL ${f}`);
  console.error(`check-readiness-lock: ${failures.length} violation(s)`);
  process.exit(1);
}
console.log(`check-readiness-lock: ${checked.length} handlers take the readiness lock first`);
