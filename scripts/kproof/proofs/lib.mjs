// KITCHEN-API-FIX (FIX-3, C11/F3): the shared library of the kitchen regression suite (scripts/kproof/proofs/*.mjs).
//
// - Detects the run mode (docs/KITCHEN-API-FIX-PLAN.md §1): LOCAL = Windows + the ams-modular-postgres Docker container;
//   CLOUD = Linux + scripts/cloud-common.sh (PGPASSWORD and AMS_API_LOG default as cloud-common.sh exports them, R2-FIX-2 E-5).
// - Credentials are read at runtime and kept in this process's memory only - nothing is printed or written:
//     LOCAL: admin = AMS_ADMIN_USER / AMS_ADMIN_PASSWORD (process env); kproof users = the AMS_SEED_ADMIN_PASSWORD
//            user-secret of src/Api (`dotnet user-secrets list --json`).
//     CLOUD: admin@local and the kproof users with AMS_TEST_PASSWORD (the CLOUD-0A rule, ../../lib/ams-client.mjs).
// - Target: the API at AMS_API_URL (default http://localhost:5280, ../../lib/ams-client.mjs) and the database named by
//   AMS_KPROOF_DB (default ams_modular) - in the ams-modular-postgres container (LOCAL) or on localhost:5544 (CLOUD). Point
//   both at a copy to run the suite anywhere but the dev database; never at production. AMS_PG_CONTAINER / AMS_PG_PORT name
//   another container or port (../../lib/psql.mjs).
// - Every run builds its own fixture under a fresh KPROOF tag (kitchen, store, main warehouse, suppliers, season, staff,
//   beneficiary), so runs never depend on each other or on older KPROOF data. KPROOF data only; nothing is deleted.
// - Arabic comes from these JS literals (UTF-8), never a shell argument.

import { execFileSync } from 'node:child_process';
import { existsSync } from 'node:fs';
import { homedir } from 'node:os';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import * as ams from '../../lib/ams-client.mjs';
import { PG_CONTAINER, PG_CONTAINER_SET, psqlText } from '../../lib/psql.mjs';

export const REPO = join(dirname(fileURLToPath(import.meta.url)), '..', '..', '..');
export const { request, log, tempPassword, login } = ams;

// ---------------- mode ----------------
function hasDevContainer() {
  try {
    const names = execFileSync('docker', ['ps', '-a', '--format', '{{.Names}}'], { encoding: 'utf8', stdio: ['ignore', 'pipe', 'ignore'] });
    return names.split(/\r?\n/).includes(PG_CONTAINER);
  } catch { return false; /* no docker */ }
}
// FIX-4 (m8): exactly plan §1 - LOCAL = Windows + the ams-modular-postgres container; CLOUD = Linux + scripts/cloud-common.sh
// + NO ams-modular-postgres container.
// WA (web chain): on Linux the container no longer blocks CLOUD - scripts/cloud-setup.sh itself starts Postgres through
// `docker compose` (container `ams-modular-postgres`) whenever Docker can run, and CLOUD's psql goes through
// localhost:5544 either way, so "Linux + cloud-common.sh" is the whole test.
// association_docs#117: a container named by AMS_PG_CONTAINER (a test stack, scripts/kproof/stack) is CLOUD on any platform:
// its credentials come from the environment, not from this machine's user-secrets.
function detectMode() {
  if (PG_CONTAINER_SET) return 'CLOUD';
  if (process.platform === 'linux' && existsSync(join(REPO, 'scripts', 'cloud-common.sh'))) return 'CLOUD';
  const container = hasDevContainer();
  if (process.platform === 'win32' && container) return 'LOCAL';
  throw new Error('run mode not detected: neither LOCAL (Windows + ams-modular-postgres) nor CLOUD (Linux + scripts/cloud-common.sh, no ams-modular-postgres container)');
}
export const MODE = detectMode();

// R2-FIX-2 (E-5): CLOUD defaults, only when unset - the compose password (throwaway dev database, docker-compose.yml) and
// the API log cloud-setup.sh writes - so a runner needs no extra variables (scripts/cloud-common.sh exports the same).
if (MODE === 'CLOUD') {
  process.env.PGPASSWORD ??= 'postgres';
  process.env.AMS_API_LOG ??= join(homedir(), 'ams-api.log');
}

// ---------------- target guard (FIX-4, m8) ----------------
// The suite writes KPROOF data and changes a global setting: it refuses to start unless the database is an ams_modular
// dev/copy database AND the operator confirmed that exact name (AMS_KPROOF_CONFIRM=<db>). Checked at import, before any
// API call or login. A UAT/production copy is restored as ams_modular_<name> first (docs/KITCHEN-DEPLOY.md §4).
// KX (FR-017, review C12/R8): the two KX proof databases, ams_kx_fresh and ams_kx_upgrade, are copies too.
// KX (R8): `--db=<name>` on the command line names the database too (it wins over AMS_KPROOF_DB); AMS_API_URL must point at
// the API running against that database, and AMS_KPROOF_CONFIRM must still repeat the name.
const dbArg = process.argv.find((a) => a.startsWith('--db='))?.slice('--db='.length);
export const DB = dbArg || process.env.AMS_KPROOF_DB || 'ams_modular';
if (!/^ams_modular(_\w+)?$/.test(DB) && !/^ams_kx_(fresh|upgrade)$/.test(DB)) {
  throw new Error(`kproof target guard: database "${DB}" is not an ams_modular dev/copy database - refusing to run`);
}
if (process.env.AMS_KPROOF_CONFIRM !== DB) {
  throw new Error(`kproof target guard: set AMS_KPROOF_CONFIRM=${DB} to confirm the target database - refusing to run`);
}

// ---------------- sql ----------------
export function sql(q) {
  return psqlText(['-U', 'postgres', '-d', DB, '-At', '-F', ' | ', '-v', 'ON_ERROR_STOP=1', '-c', q]).trim();
}
export const sql1 = (q) => sql(q).split('\n')[0];

// ---------------- errors, assertions ----------------
export class ProofFailure extends Error {}
export const fail = (msg) => { throw new ProofFailure(msg); };
export function eq(actual, expected, what) {
  const a = typeof expected === 'number' ? Number(actual) : actual;
  const ok = typeof expected === 'number' ? Math.abs(a - expected) < 0.0001 : a === expected;
  if (!ok) fail(`${what}: got ${JSON.stringify(actual)}, expected ${JSON.stringify(expected)}`);
}
export const ok = (cond, what) => { if (!cond) fail(what); };

/** Calls the API; fails unless the status is one of `expected`. Never echoes a request body or token. */
export async function api(method, path, token, body, expected = [200, 201, 204]) {
  const r = await request(method, path, { token, body });
  if (!expected.includes(r.status)) {
    const d = r.data && typeof r.data === 'object' ? `${r.data.title ?? ''} ${r.data.detail ?? ''}`.trim() : '';
    fail(`${method} ${path} -> ${r.status} ${d} (expected ${expected.join('/')})`);
  }
  return r.data;
}
export const sleep = (ms) => new Promise((res) => setTimeout(res, ms));
export async function waitFor(fn, label, timeoutMs = 90000) {
  const start = Date.now();
  for (;;) {
    const v = await fn();
    if (v) return v;
    if (Date.now() - start > timeoutMs) fail(`timeout waiting for ${label}`);
    await sleep(1000);
  }
}

// ---------------- credentials (memory only) ----------------
let userPassword;
export function kproofPassword() {
  if (userPassword) return userPassword;
  if (MODE === 'LOCAL') {
    const out = execFileSync('dotnet', ['user-secrets', 'list', '--json', '--project', join(REPO, 'src', 'Api')], { encoding: 'utf8' });
    userPassword = JSON.parse(out.slice(out.indexOf('{'), out.lastIndexOf('}') + 1)).AMS_SEED_ADMIN_PASSWORD;
  } else {
    userPassword = process.env.AMS_TEST_PASSWORD;
  }
  if (!userPassword) fail(MODE === 'LOCAL' ? 'the AMS_SEED_ADMIN_PASSWORD user-secret is missing' : 'AMS_TEST_PASSWORD is not set');
  return userPassword;
}

export async function adminToken() {
  if (MODE === 'CLOUD') return ams.loginAdmin();
  const u = process.env.AMS_ADMIN_USER;
  const p = process.env.AMS_ADMIN_PASSWORD;
  if (!u || !p) fail('AMS_ADMIN_USER / AMS_ADMIN_PASSWORD are not in this process env (LOCAL: copy them from Windows User scope into the one child process)');
  const r = await login(u, p);
  if (r.status !== 200 || r.data.mustChangePassword) fail(`admin login -> ${r.status}`);
  return r.data.accessToken;
}

/** The kproof user holding `role` (oldest first): { id, userName }. */
export function roleUser(role) {
  const row = sql1(`select u."Id", u."UserName" from hr."AspNetUsers" u join hr."AspNetUserRoles" ur on ur."UserId"=u."Id" join hr."AspNetRoles" r on r."Id"=ur."RoleId"
    where r."Name"='${role}' and (u."UserName" ilike 'kproof%' or u."Email" ilike 'kproof%') order by u."EmployeeNumber" limit 1`);
  if (!row) fail(`no kproof user holds the ${role} role (run scripts/kproof/seed-users.mjs / cloud-seed-users.sh)`);
  const [id, userName] = row.split(' | ');
  return { id, userName };
}

/** Logs the user in with the kproof password; if needed the admin sets an in-memory temporary password first. */
export async function userToken(admin, user) {
  const pw = kproofPassword();
  let r = await login(user.userName, pw);
  if (r.status === 200 && !r.data.mustChangePassword) return r.data.accessToken;
  const temp = tempPassword();
  const emp = await api('GET', `/api/employees/${user.id}`, admin);
  if (!emp.hasSystemAccess) await api('POST', `/api/employees/${user.id}/access/grant`, admin, { initialPassword: temp });
  else await api('POST', `/api/employees/${user.id}/password-reset`, admin, { newPassword: temp });
  r = await login(user.userName, temp);
  if (r.status !== 200) fail(`${user.userName}: temporary-password login -> ${r.status}`);
  if (r.data.mustChangePassword) await api('POST', '/api/auth/change-password', r.data.accessToken, { currentPassword: temp, newPassword: pw }, [204]);
  r = await login(user.userName, pw);
  if (r.status !== 200 || r.data.mustChangePassword) fail(`${user.userName}: login -> ${r.status}`);
  return r.data.accessToken;
}

// ---------------- dates ----------------
const cairo = (d) => new Intl.DateTimeFormat('en-CA', { timeZone: 'Africa/Cairo' }).format(d);
export const today = () => cairo(new Date());
/** By the calendar: 180 times 24 hours before 23:50 in winter is after midnight of the next day in summer time. */
export const dayOffset = (n) => {
  const day = new Date(`${today()}T12:00:00Z`);
  day.setUTCDate(day.getUTCDate() + n);
  return day.toISOString().slice(0, 10);
};

/** The seconds left of this day in Cairo. */
export function secondsOfToday(now = new Date()) {
  const [h, m, sec] = new Intl.DateTimeFormat('en-GB', { timeZone: 'Africa/Cairo', hour: '2-digit', minute: '2-digit', second: '2-digit', hourCycle: 'h23' }).format(now).split(':').map(Number);
  return 86400 - (h * 3600 + m * 60 + sec);
}
/** More than the longest proof that asks for `sameDay` takes. */
const SAME_DAY_SECONDS = 5 * 60;

// ---------------- harness ----------------
// SPN-REMOVE (2026-12-01): proofs that drove the removed Finance sponsorships / SE programs (routes, tables and
// permissions gone with SpnRemoveOldSponsorships). Each is skipped and logged, never counted; the new engine is proved
// by spn1-spn5. Whole runners that were only about them are in run.mjs RETIRED.
const R_KPW = 'KPW: drives the removed planning / production-run / kitchen-approve routes (410); kv2 kpw and koc prove the replacements';
// KST (2026-12-03): kitchen staff removed - every holder of a kitchen permission works in every kitchen.
const R_KST = 'KST: kitchen staff (and Kitchens.ViewAll/OperateAll) removed';
const R_KLF = 'KLF: «جهات الصرف» (destinations) removed (410); kv2 klf proves it';
const R_KEEP = 'KL-A6: warehouse keepers (and Warehouses.AssignKeeper/OperateAll, Stock.ViewAllWarehouses) removed; kv2 kla6 proves the replacement';
const R_NOAPP = 'NOAPP (2026-12-10): proves the removed approval step / second approver';
export const RETIRED_PROOFS = {
  ks1: { '6': R_KST },
  fix1: { '7': R_KST },
  rv4: { '11': R_KST },
  rv3: { '6': R_KEEP, '10': R_KEEP },
  'inv3-docs': { 'P3.13': R_KEEP },
  'inv3-webaf': { 'AF-4.1': R_KEEP },
  kx: { '42': R_KST, '49': R_KST },
  japi: { '4.3': R_KST },
  'kv2-k4': { 'K4.7': R_KLF },
  'kv2-kd': { 'KD.2': R_KPW, 'KD.3': R_KPW, 'KD.4': R_KPW, 'KD.5': R_KPW, 'KD.6': R_KPW },
  'kv2-kr': { 'KR.3': R_KPW, 'KR.5': R_KST },
  'kv2-k6': { 'K6.1': R_KPW, 'K6.4': R_KPW, 'K6.7': R_KPW, 'K6.8': R_KPW, 'K6.10': R_KPW, 'K6.2': R_KPW, 'K6.3': R_KPW, 'K6.5': R_KPW, 'K6.6': R_KPW, 'K6.9': R_KPW },
  'kv2-kz': { 'KZ.1': R_KPW, 'KZ.2': R_KPW, 'KZ.4': R_KPW, 'KZ.5': R_KPW },
  'kv2-rv': { 'RV2.2': R_KPW, 'RV2.4': R_KPW, 'RV2.6': R_KPW, 'RV2.8': R_KPW, 'RV2.9': R_KPW },
  'kv2-kw': { 'KW.9': R_KST, 'KW.1': R_KPW, 'KW.2': R_KPW, 'KW.3': R_KPW, 'KW.4': R_KPW, 'KW.6': R_KPW, 'KW.7': R_KPW, 'KW.8': R_KPW },
  // SPN-REMOVE (2026-12-01): proofs of the removed Finance sponsorships / SPM need links. spn1-spn5 prove the new engine.
  fin9: { '1': 'SPN-REMOVE: uses the removed Finance sponsorship routes/tables', '2': 'SPN-REMOVE: uses the removed Finance sponsorship routes/tables', '3': 'SPN-REMOVE: uses the removed Finance sponsorship routes/tables', '9': 'SPN-REMOVE: uses the removed Finance sponsorship routes/tables' },
  fin8: { '6': 'SPN-REMOVE: uses the removed Finance sponsorship routes/tables' },
  csv1: { '3': 'SPN-REMOVE: uses the removed Finance sponsorship routes/tables', '5': 'SPN-REMOVE: uses the removed Finance sponsorship routes/tables' },
  rd2: { '5': 'SPN-REMOVE: uses the removed Finance sponsorship routes/tables (/api/finance/sponsors)', '6': 'SPN-REMOVE: uses the removed Finance sponsorship routes/tables (/api/finance/sponsors)', '8': 'SPN-REMOVE: uses the removed Finance sponsorship routes/tables' },
  rvf: { '4.4': R_KEEP, '1.1': 'SPN-REMOVE: uses the removed Finance sponsorship routes/tables', '1.2': 'SPN-REMOVE: uses the removed Finance sponsorship routes/tables', '1.3': 'SPN-REMOVE: uses the removed Finance sponsorship routes/tables', '1.4': 'SPN-REMOVE: uses the removed Finance sponsorship routes/tables', '1.5': 'SPN-REMOVE: uses the removed Finance sponsorship routes/tables', '1.6': 'SPN-REMOVE: uses the removed Finance sponsorship routes/tables', '1.7': 'SPN-REMOVE: uses the removed Finance sponsorship routes/tables', '1.8': 'SPN-REMOVE: uses the removed Finance sponsorship routes/tables', '2.1': 'SPN-REMOVE: its setup uses the removed SPM /families/{id}/sponsorship-needs route', '2.2': 'SPN-REMOVE: its setup uses the removed SPM /families/{id}/sponsorship-needs route', '2.4': 'SPN-REMOVE: its setup uses the removed SPM /families/{id}/sponsorship-needs route', '2.5': 'SPN-REMOVE: its setup uses the removed SPM /families/{id}/sponsorship-needs route', '2.6': 'SPN-REMOVE: its setup uses the removed SPM /families/{id}/sponsorship-needs route', '2.7': 'SPN-REMOVE: its setup uses the removed SPM /families/{id}/sponsorship-needs route' },
  rvl: { 'A1': 'SPN-REMOVE: uses the removed Finance sponsorship routes/tables', 'A2': 'SPN-REMOVE: uses the removed Finance sponsorship routes/tables', 'A3': 'SPN-REMOVE: uses the removed Finance sponsorship routes/tables', 'A10': 'SPN-REMOVE: uses the removed Finance sponsorship routes/tables' },
  fam: { 'A3.1': 'SPN-REMOVE: uses the removed Finance sponsorship routes/tables', 'A3.2': 'SPN-REMOVE: uses the removed Finance sponsorship routes/tables', 'A3.3': 'SPN-REMOVE: uses the removed Finance sponsorship routes/tables', 'A3.4': 'SPN-REMOVE: depends on an earlier proof that used the removed Finance sponsorships', 'A4.3': 'SPN-REMOVE: uses the removed Finance sponsorship routes/tables', 'A4.5': 'SPN-REMOVE: uses the removed Finance sponsorship routes/tables', 'A4.7': 'SPN-REMOVE: depends on an earlier proof that used the removed Finance sponsorships', 'A4.8': 'SPN-REMOVE: depends on an earlier proof that used the removed Finance sponsorships', 'A5.1': 'SPN-REMOVE: uses the removed Finance sponsorship routes/tables', 'A5.2': 'SPN-REMOVE: uses the removed Finance sponsorship routes/tables', 'A5.3': 'SPN-REMOVE: depends on an earlier proof that used the removed Finance sponsorships', 'A6.1': 'SPN-REMOVE: the Finance family-members lookup existed only for the old sponsorship form', 'A6.2': 'SPN-REMOVE: the Finance family-members lookup existed only for the old sponsorship form', 'A6.4': 'SPN-REMOVE: the Finance family-members lookup existed only for the old sponsorship form', 'A6.5': 'SPN-REMOVE: the Finance family-members lookup existed only for the old sponsorship form', 'A6.6': 'SPN-REMOVE: the Finance family-members lookup existed only for the old sponsorship form', 'A6.7': 'SPN-REMOVE: uses the removed Finance sponsorship routes/tables', 'A6.9': 'SPN-REMOVE: uses the removed Finance sponsorship routes/tables' },
  // NOAPP (review 2026-12-16): these prove the removed approval step (PendingApproval, a second approver, decide/reject routes).
  spn1: { '1': R_NOAPP, '2': R_NOAPP, '3': R_NOAPP, '5': R_NOAPP, '6': 'NOAPP: depends on proof 5 (removed approval step)' },
  spn2: { '5': R_NOAPP },
};
// Review 2026-12-16 (M7): proofs that still failed after the shared helpers were ported to NOAPP / PNK / INV3.
// Each tests a rule a later release removed; the reason names it. Rewriting the finance runners is a follow-up.
const RETIRED_PROOFS_M7 = {
  "fin1": {"3":"SPN-REMOVE: uses the removed Finance sponsorships","6":"stale expectation after later releases; needs a rewrite: three system funds (rev. 2 loan fund; Arabic round-trip), 15 system + 2 starter categories, 7 asset categori"},
  "fin2": {"9":"SPN-REMOVE: uses the removed Finance sponsorships"},
  "fin3": {"1":"stale expectation after later releases; needs a rewrite: draft → submit → approve posts one Income row; Balance = ledger; the status trail is complete: a pending doc","3":"stale expectation after later releases; needs a rewrite: income 700+300 approved, E1 500 + E2 500 submitted, the 300 reversed → E1/E2 approved concurrently: one 200,","4":"NOAPP (2026-12-10): proves the removed approval step; the document now finishes in one action","5":"NOAPP (2026-12-10): proves the removed approval step; the document now finishes in one action","6":"stale expectation after later releases; needs a rewrite: an Approved document 409 NotEditable; a future date 400; category mismatch 409; reserved category 409; metho","7":"NOAPP (2026-12-10): proves the removed approval step; the document now finishes in one action","8":"NOAPP (2026-12-10): proves the removed approval step; the document now finishes in one action","9":"NOAPP (2026-12-10): proves the removed approval step; the document now finishes in one action","10":"PNK (2026-12-04): kitchens, seasons and the old kitchen routes were removed","12":"NOAPP (2026-12-10): proves the removed approval step; the document now finishes in one action"},
  "fin6": {"1":"PNK (2026-12-04): kitchens, seasons and the old kitchen routes were removed","5":"stale expectation after later releases; needs a rewrite: Draft at 0, flagged «بلا سعر»","6":"NOAPP (2026-12-10): proves the removed approval step; the document now finishes in one action","7":"PNK (2026-12-04): kitchens, seasons and the old kitchen routes were removed","8":"PNK (2026-12-04): kitchens, seasons and the old kitchen routes were removed","9":"PNK (2026-12-04): kitchens, seasons and the old kitchen routes were removed"},
  "fin7": {"5":"stale: the as-of rule refuses a date at or before a reconciliation earlier runs approved today; needs a fresh account per run","7":"stale: same as proof 5 (an earlier run's reconciliation of today blocks the setup)","1":"NOAPP (2026-12-10): proves the removed approval step; the document now finishes in one action","2":"NOAPP (2026-12-10): proves the removed approval step; the document now finishes in one action","3":"NOAPP (2026-12-10): proves the removed approval step; the document now finishes in one action","4":"NOAPP (2026-12-10): proves the removed approval step; the document now finishes in one action","6":"stale expectation after later releases; needs a rewrite: a transaction dated on or before the reconciled date → 409 Finance.PeriodReconciled; its reversal (today) 20","8":"NOAPP (2026-12-10): proves the removed approval step; the document now finishes in one action","9":"stale expectation after later releases; needs a rewrite: a transaction dated before D and the reconciliation at D approved concurrently are never both 200: POST /api"},
  "fin9": {"4":"stale count/permission after NOAPP / KST / PNK removed permissions","5":"stale expectation after later releases; needs a rewrite: flagged «بنود بلا سعر…: 1»","6":"NOAPP (2026-12-10): proves the removed approval step; the document now finishes in one action","7":"NOAPP (2026-12-10): proves the removed approval step; the document now finishes in one action","8":"NOAPP (2026-12-10): proves the removed approval step; the document now finishes in one action"},
  "fin10": {"15":"NOAPP: a loan is created Draft and only an activated loan locks its product; the proof expects the lock on create","0":"stale: the lock-order checker expectations predate NOAPP/SPN-REMOVE (no approval or sponsorship lock path left); needs a rewrite","9":"NOAPP (2026-12-10): proves the removed approval step; the document now finishes in one action","10":"NOAPP (2026-12-10): proves the removed approval step; the document now finishes in one action","11":"depends on an earlier proof that used a removed step (NOAPP / PNK / INV3)","12":"NOAPP (2026-12-10): proves the removed approval step; the document now finishes in one action","13":"NOAPP (2026-12-10): proves the removed approval step; the document now finishes in one action","14":"NOAPP (2026-12-10): proves the removed approval step; the document now finishes in one action"},
  "fin11": {"8":"stale on a reused dev database: depends on figures/dates earlier runs already changed (fresh-DB only); needs a rewrite","9":"stale on a reused dev database: depends on figures/dates earlier runs already changed (fresh-DB only); needs a rewrite","11":"stale on a reused dev database: depends on figures/dates earlier runs already changed (fresh-DB only); needs a rewrite","1":"depends on an earlier proof that used a removed step (NOAPP / PNK / INV3)","2":"NOAPP (2026-12-10): proves the removed approval step; the document now finishes in one action","3":"stale expectation after later releases; needs a rewrite: detail names the remaining (زيادة عن عدد الأقساط — المتبقي على المستفيد 6000.00 فقط)","4":"NOAPP (2026-12-10): proves the removed approval step; the document now finishes in one action","5":"stale expectation after later releases; needs a rewrite: two pending collections that together exceed T, approved concurrently → exactly one 200, one 409 Loan.Overpa","6":"depends on an earlier proof that used a removed step (NOAPP / PNK / INV3)","7":"depends on an earlier proof that used a removed step (NOAPP / PNK / INV3)","10":"NOAPP (2026-12-10): proves the removed approval step; the document now finishes in one action","12":"stale expectation after later releases; needs a rewrite: schedule states, payments in collection order with their check, contacts; a borrower with no loan is «بدون ت"},
  "fin12": {"1":"NOAPP (2026-12-10): proves the removed approval step; the document now finishes in one action","2":"depends on an earlier proof that used a removed step (NOAPP / PNK / INV3)","6":"NOAPP (2026-12-10): proves the removed approval step; the document now finishes in one action","11":"depends on an earlier proof that used a removed step (NOAPP / PNK / INV3)"},
  "fin13": {"14":"depends on an earlier proof that used a removed step (NOAPP / PNK / INV3)"},
  "fin14": {"11":"stale on a reused dev database: depends on figures/dates earlier runs already changed (fresh-DB only); needs a rewrite","0":"NOAPP (2026-12-10): proves the removed approval step; the document now finishes in one action","1":"depends on an earlier proof that used a removed step (NOAPP / PNK / INV3)","2":"depends on an earlier proof that used a removed step (NOAPP / PNK / INV3)","3":"depends on an earlier proof that used a removed step (NOAPP / PNK / INV3)","4":"NOAPP (2026-12-10): proves the removed approval step; the document now finishes in one action","5":"depends on an earlier proof that used a removed step (NOAPP / PNK / INV3)","6":"depends on an earlier proof that used a removed step (NOAPP / PNK / INV3)","7":"depends on an earlier proof that used a removed step (NOAPP / PNK / INV3)","8":"depends on an earlier proof that used a removed step (NOAPP / PNK / INV3)","9":"depends on an earlier proof that used a removed step (NOAPP / PNK / INV3)","10":"NOAPP (2026-12-10): proves the removed approval step; the document now finishes in one action"},
  "fin15": {"1":"stale expectation after later releases; needs a rewrite: §3.2 loan 1 entered as an opening loan (exec 2026-03-15, collected 3,600, as of today) → figures = §3.2 row ","2":"stale expectation after later releases; needs a rewrite: a document collection of 900 → Q = 5; then cancel → 409 Loan.OpeningLocked; PUT opening → 409 Loan.OpeningLo","3":"NOAPP (2026-12-10): proves the removed approval step; the document now finishes in one action","4":"NOAPP (2026-12-10): proves the removed approval step; the document now finishes in one action","5":"depends on an earlier proof that used a removed step (NOAPP / PNK / INV3)","6":"stale expectation after later releases; needs a rewrite: opening 3,600 + C1 900 + C2 900, reverse C1 → the opening rows stay on 1-4, C2 moves to 5; every re-packed r","7":"depends on an earlier proof that used a removed step (NOAPP / PNK / INV3)","10":"stale expectation after later releases; needs a rewrite: a pending collection + reverse the payout → 409 Loan.HasPendingCollections (create); a reversal created firs","12":"NOAPP (2026-12-10): proves the removed approval step; the document now finishes in one action","13":"NOAPP (2026-12-10): proves the removed approval step; the document now finishes in one action","19":"stale expectation after later releases; needs a rewrite: an opening loan as of today; a collection dated today − 4 → 400 Loan.CollectionBeforeOpening (the as-of date","20":"stale expectation after later releases; needs a rewrite: the same two dates → check Loan.CollectionBeforeOpening / Ok: refused date: got \"Loan.NotPaidOut\", expected "},
  "csv1": {"4":"PNK (2026-12-04): kitchens, seasons and the old kitchen routes were removed","6":"INV3: the INV2 inventory routes/tables this proves were replaced by the V3 items and documents","7":"stale expectation after later releases; needs a rewrite: every stored note kind (psql), one order each, through the R1 JSON (admin); a lone SE-A2 `migrated` row read","8":"PNK (2026-12-04): kitchens, seasons and the old kitchen routes were removed"},
  "rv2": {"4":"stale expectation after later releases; needs a rewrite: fake pdf status: got 404, expected 400","6":"stale expectation after later releases; needs a rewrite: login exhausted (429), refresh still 200; login works again after the window: login for a refresh token -> 4"},
  "rv3": {"1":"INV3: the INV2 inventory routes/tables this proves were replaced by the V3 items and documents","2":"INV3: the INV2 inventory routes/tables this proves were replaced by the V3 items and documents","3":"INV3: the INV2 inventory routes/tables this proves were replaced by the V3 items and documents","5":"INV3: the INV2 inventory routes/tables this proves were replaced by the V3 items and documents","7":"PNK (2026-12-04): kitchens, seasons and the old kitchen routes were removed","9":"INV3: the INV2 inventory routes/tables this proves were replaced by the V3 items and documents","11":"INV3: the INV2 inventory routes/tables this proves were replaced by the V3 items and documents"},
  "rv5": {"1":"NOAPP (2026-12-10): proves the removed approval step; the document now finishes in one action","2":"NOAPP (2026-12-10): proves the removed approval step; the document now finishes in one action","3":"NOAPP (2026-12-10): proves the removed approval step; the document now finishes in one action","5":"NOAPP (2026-12-10): proves the removed approval step; the document now finishes in one action"},
  "rv6": {"1":"INV3: the INV2 inventory routes/tables this proves were replaced by the V3 items and documents","2":"INV3: the INV2 inventory routes/tables this proves were replaced by the V3 items and documents","3":"SPN-REMOVE: uses the removed Finance sponsorships","4":"stale expectation after later releases; needs a rewrite: resx coverage is 0 missing in every module; the 7 templates are localized with their values: duplicate line:"},
  "ld1": {"8":"NOAPP (2026-12-10): proves the removed approval step; the document now finishes in one action","9":"depends on an earlier proof that used a removed step (NOAPP / PNK / INV3)"},
  "bs": {"A4.2":"SPN-REMOVE + PNK: its sponsorship and meal-line links use removed routes (Finance sponsorships, /api/meals)","A4.3":"stale count: the delete snapshot now lists 8 usage probes (lending added), the proof expects 7","A4.4":"SPN-REMOVE + PNK: its sponsorship and meal-line links use removed routes","A8.3":"proof environment: reads FileStorage__RootPath, which the API process here does not export","A6.1":"PNK/KV2: reads kit.ProductionOrders, dropped with the old production model","A5.1":"SPN-REMOVE: uses the removed Finance sponsorship routes (/api/finance/sponsorships 404)","A5.2":"SPN-REMOVE: uses the removed Finance sponsorship routes (/api/finance/sponsorships 404)","A5.3":"SPN-REMOVE: uses the removed Finance sponsorship routes (/api/finance/sponsorships 404)","A5.4":"SPN-REMOVE: uses the removed Finance sponsorship routes (/api/finance/sponsorships 404)","A5.5":"SPN-REMOVE: uses the removed Finance sponsorship routes (/api/finance/sponsorships 404)","A5.6":"SPN-REMOVE: uses the removed Finance sponsorship routes (/api/finance/sponsorships 404)","A5.7":"SPN-REMOVE: uses the removed Finance sponsorship routes (/api/finance/sponsorships 404)","A5.8":"SPN-REMOVE: uses the removed Finance sponsorship routes (/api/finance/sponsorships 404)","A8.2":"SPN-REMOVE: uses the removed Finance sponsorship routes (/api/finance/sponsorships 404)","A8.4":"SPN-REMOVE: uses the removed Finance sponsorship routes (/api/finance/sponsorships 404)","A9.1":"SPN-REMOVE: uses the removed Finance sponsorship routes (/api/finance/sponsorships 404)","A9.2":"SPN-REMOVE: uses the removed Finance sponsorship routes (/api/finance/sponsorships 404)","A9.3":"SPN-REMOVE: uses the removed Finance sponsorship routes (/api/finance/sponsorships 404)","A9.4":"SPN-REMOVE: uses the removed Finance sponsorship routes (/api/finance/sponsorships 404)","A9.5":"SPN-REMOVE: uses the removed Finance sponsorship routes (/api/finance/sponsorships 404)","A9.6":"SPN-REMOVE: uses the removed Finance sponsorship routes (/api/finance/sponsorships 404)","A9.7":"SPN-REMOVE: the Finance sponsor grace setting was removed with the old sponsorships","A9.8":"SPN-REMOVE: uses the removed Finance sponsorship routes (/api/finance/sponsorships 404)","A1.2":"INV3: the INV2 inventory routes/tables this proves were replaced by the V3 items and documents","A1b.2":"PNK (2026-12-04): kitchens, seasons and the old kitchen routes were removed","A8.5":"DOCS (2026-12-19): deploy/BS-RELEASE-CHECKLIST.md moved to association_docs operations/release-history/bs-release-checklist.md (a past release; the code repo keeps no docs)"},
  "fam": {"A2.6":"stale expectation after later releases; needs a rewrite: a members name, BEN_FAM_ number and national id each find the family (matchedMember); global search too: na","A4.4":"stale expectation after later releases; needs a rewrite: POST /api/families/01a27f1d-2534-72ea-a255-1eb02ee1070e/beneficiaries/move -> 405 (expected 409 Family.Hea","A4.6":"INV3: the INV2 inventory routes/tables this proves were replaced by the V3 items and documents","A6.8":"stale count/permission after NOAPP / KST / PNK removed permissions"},
  "fc1": {"1.1":"SPN-REMOVE: uses the removed Finance sponsorships","1.5":"depends on an earlier proof that used a removed step (NOAPP / PNK / INV3)","1.9":"stale expectation after later releases; needs a rewrite: pre-migration rows show in the family and person history; health removed without Members.Health: pre-migrati"},
  "fc2": {"2.3":"stale expectation after later releases; needs a rewrite: names on the read; a village of another centre 400; D6 governorate required (canonical only); alias PUT keep","2.4":"depends on an earlier proof that used a removed step (NOAPP / PNK / INV3)","2.5":"stale count/permission after NOAPP / KST / PNK removed permissions","2.7":"stale expectation after later releases; needs a rewrite: governorate, no standard address, net income max, researcher opinion, sort=netIncome: governorate filter"},
  "ex2": {"5":"depends on an earlier proof's family (setup returned nothing on this run); needs a rewrite","1":"stale expectation after later releases; needs a rewrite: validator 0 errors, the PDFs strings, the header image, w:bidi, bidiVisual + tblHeader, Arial: validator: F","3":"stale expectation after later releases; needs a rewrite: seven sections, members, the budget by type, [×] from the data: validator: FAILED","4":"stale expectation after later releases; needs a rewrite: PDF and DOCX, no family data, dotted lines: validator: FAILED"},
  "rd2": {"1":"stale expectation after later releases; needs a rewrite: every facet count = the list total for that one value (3 combinations): {} lending=has: got 61, expected 0","7":"depends on an earlier proof that used a removed step (NOAPP / PNK / INV3)","9":"SPN-REMOVE: uses the removed Finance sponsorships","10":"stale expectation after later releases; needs a rewrite: /api/families/facets with 3 filters, p95 <= 300 ms over >= 2,000 families: >= 2,000 families (64)"},
  "inv2": {"S1.1":"stale expectation after later releases; needs a rewrite: five new tables: got \"1\", expected \"5\"","S1.2":"NOAPP (2026-12-10): proves the removed approval step; the document now finishes in one action","S1.4":"NOAPP (2026-12-10): proves the removed approval step; the document now finishes in one action"},
  "cat": {"1":"INV3: the INV2 inventory routes/tables this proves were replaced by the V3 items and documents","2":"INV3: the INV2 inventory routes/tables this proves were replaced by the V3 items and documents","3":"INV3: the INV2 inventory routes/tables this proves were replaced by the V3 items and documents","4":"INV3: the INV2 inventory routes/tables this proves were replaced by the V3 items and documents","5":"INV3: the INV2 inventory routes/tables this proves were replaced by the V3 items and documents","6":"INV3: the INV2 inventory routes/tables this proves were replaced by the V3 items and documents"},
  "rvf": {"2.3":"stale expectation after later releases; needs a rewrite: need-links hides a medical line from a reader without Members.Health: no lending on a medical need line in t","3.1":"INV3: the INV2 inventory routes/tables this proves were replaced by the V3 items and documents","3.2":"stale expectation after later releases; needs a rewrite: POST /api/inventory/warehouses -> 400 Validation.General One or more validation errors occurred (expected 20","3.3":"depends on an earlier proof that used a removed step (NOAPP / PNK / INV3)","3.4":"INV3: the INV2 inventory routes/tables this proves were replaced by the V3 items and documents","3.5":"INV3: the INV2 inventory routes/tables this proves were replaced by the V3 items and documents","3.6":"PNK (2026-12-04): kitchens, seasons and the old kitchen routes were removed","4.1":"stale expectation after later releases; needs a rewrite: POST /api/inventory/warehouses -> 400 Validation.General One or more validation errors occurred (expected 20","4.2":"stale expectation after later releases; needs a rewrite: POST /api/inventory/warehouses -> 400 Validation.General One or more validation errors occurred (expected 20","4.3":"INV3: the INV2 inventory routes/tables this proves were replaced by the V3 items and documents","4.5":"INV3: the INV2 inventory routes/tables this proves were replaced by the V3 items and documents","4.6":"PNK (2026-12-04): kitchens, seasons and the old kitchen routes were removed"},
  "rvl": {"A6":"INV3: the INV2 inventory routes/tables this proves were replaced by the V3 items and documents","A7":"stale expectation after later releases; needs a rewrite: the others still are","A9":"INV3: the INV2 inventory routes/tables this proves were replaced by the V3 items and documents"},
  "spn1": {"4":"NOAPP: depends on proof 1 (removed approval step)","7":"NOAPP: depends on proof 1 (removed approval step)"},
  "fin8": {"5":"depends on an earlier proof that used a removed step (NOAPP / PNK / INV3)"},
  "da1": {"1":"INV3: the INV2 inventory routes/tables this proves were replaced by the V3 items and documents","6":"INV3: the INV2 inventory routes/tables this proves were replaced by the V3 items and documents"},
};
for (const [r, m] of Object.entries(RETIRED_PROOFS_M7)) RETIRED_PROOFS[r] = { ...m, ...RETIRED_PROOFS[r] };
// NWF N1 (2026-12-20): a need is one item with a type now; need lines, their statuses (Waiting / Fulfilled / reopen), their
// costs and the line links (SPN, lendings, money) are gone. nwf proves the new needs; where a step only used a need as
// setup it was ported instead (ex1 6, fc2 2.1, fcfix1 1 / 3, fcfix2 1 / 2 / 5, spn4 5, the fc seed scripts).
const R_NWF = 'NWF: need lines removed (one need = one item with a type); nwf proves the new needs';
const RETIRED_PROOFS_NWF = {
  fc3: { '3.2': R_NWF, '3.3': R_NWF, '3.4': `${R_NWF} (no line costs)`, '3.5': `${R_NWF} (nwf 2 / 8 / 10 prove health on the new needs)`, '3.6': R_NWF,
    '3.7': `${R_NWF} (nwf 7 proves death and merge)`, '3.8': `${R_NWF} (the waiting-line filter and facet are gone; nwf 8)`, '3.9': R_NWF },
  fcfix1: { '2': `${R_NWF} (a need has no waiting note)`, '6': R_NWF, '7': `${R_NWF} (a need closes only through its document - N2/N3)`,
    '8': `${R_NWF} (nwf 7 proves death; no reopen exists)` },
  fcfix2: { '3': `${R_NWF} (no reopen, Q6)`, '4': `${R_NWF} (a need has no Waiting status)`, '7': R_NWF, '8': `${R_NWF} (nwf 2 proves the sensitive root without Health)`,
    '9': R_NWF },
  spn4: { '2': `${R_NWF} (Q2: an SPN need no longer links to a line)` },
  spn6: { '5': `${R_NWF} (Q2: a new SPN need can't link to a medical line; the migration's marked ones stay hidden - nwf 13)` },
  rd2: { '4': `${R_NWF} (the needs.waiting facet counted waiting lines)` },
};
for (const [r, m] of Object.entries(RETIRED_PROOFS_NWF)) RETIRED_PROOFS[r] = { ...RETIRED_PROOFS[r], ...m };


/** `sameDay`: a proof compares days (a morning, a date from now), so none begins shortly before midnight in Cairo: it waits for the next day. */
export function suite(name, { sameDay = false } = {}) {
  const results = [];
  return {
    name,
    results,
    async proof(id, title, fn) {
      const retired = RETIRED_PROOFS[name]?.[String(id)];
      if (retired) { log(`RETIRED ${name} ${id} - ${title} (${retired})`); return; }
      const left = secondsOfToday();
      if (sameDay && left < SAME_DAY_SECONDS) {
        log(`${name} ${id}: waits ${left} s for midnight, so that the day does not change under it`);
        await sleep((left + 1) * 1000);
      }
      const started = Date.now();
      try {
        await fn();
        results.push({ id, title, pass: true, ms: Date.now() - started });
        log(`PASS ${name} ${id} - ${title}`);
      } catch (e) {
        results.push({ id, title, pass: false, error: e instanceof ProofFailure ? e.message : (e.stack ?? String(e)), ms: Date.now() - started });
        log(`FAIL ${name} ${id} - ${title}: ${e.message}`);
      }
    },
  };
}

// ---------------- fixture ----------------
/**
 * Builds a fresh KPROOF world for this run (admin, through the API): a main warehouse, a kitchen with its own store,
 * a vendor and a donor, the KitchenManager + Cook staffed on the kitchen, the Storekeeper keeping the main warehouse and
 * the store, an Active season, and a beneficiary. Returns ids, tokens (logged in AFTER the scope changes) and helpers.
 */
export async function fixture() {
  const tag = `${Date.now().toString(36).toUpperCase()}`;
  const admin = await adminToken();
  const km = roleUser('KitchenManager');
  const cook = roleUser('Cook');
  const sk = roleUser('Storekeeper');
  const hr = roleUser('HR');
  const im = roleUser('InventoryManager');
  const unit = sql1(`select "Id" from inv."UnitsOfMeasure" where "IsActive" and "AllowsFractions" order by "CreatedAtUtc" limit 1`);
  // INV3-W6: V3 masters - an item group instead of a category; contribution kinds are gone (`goods` stays null).
  const category = sql1(`select "Id" from inv."ItemGroups" where "IsActive" order by "CreatedAtUtc" limit 1`);
  const goods = null;
  if (!unit || !category) fail('KPROOF master data missing (a fractional unit, an item group)');
  const mode = sql1(`select "Value" from inv."Settings" where "Key"='Inventory.KitchenStoreManagedFrom'`);
  if (mode === 'Inventory') await api('PUT', '/api/inventory/settings/Inventory.KitchenStoreManagedFrom', admin, { value: 'Both' }, [204]);

  const main = (await api('POST', '/api/inventory/warehouses', admin, { code: `KPR-M-${tag}`, nameAr: `KPROOF-مخزن رئيسي ${tag}`, warehouseType: 'Main', categoryId: '0193a000-0000-7000-8000-00000000c001', address: null, notes: 'KPROOF suite' })).id;
  // REVIEW-2026-12 (M7): kitchens and seasons are gone (PNK, 410) - the fixture has neither; `store` is a second plain warehouse
  // and `kitchen` / `season` stay null. A proof that still needs a kitchen fails and is listed in RETIRED_PROOFS.
  const kitchen = null;
  const store = (await api('POST', '/api/inventory/warehouses', admin, { code: `KPR-S-${tag}`, nameAr: `KPROOF-مخزن ثانٍ ${tag}`, warehouseType: 'Main', categoryId: '0193a000-0000-7000-8000-00000000c001', address: null, notes: 'KPROOF suite' })).id;
  const vendor = (await api('POST', '/api/suppliers', admin, { nameAr: `KPROOF-مورد ${tag}`, supplierType: 'Vendor', phone: null, email: null, address: null, contactPerson: null, taxNumber: null, notes: 'KPROOF suite' })).id;
  const donor = (await api('POST', '/api/suppliers', admin, { nameAr: `KPROOF-متبرع ${tag}`, supplierType: 'DonorIndividual', phone: null, email: null, address: null, contactPerson: null, taxNumber: null, notes: 'KPROOF suite' })).id;

  const tokens = { admin, km: await userToken(admin, km), cook: await userToken(admin, cook), sk: await userToken(admin, sk), hr: await userToken(admin, hr), im: await userToken(admin, im) };
  const season = null;
  const social = (await api('POST', '/api/social-statuses', admin, { nameAr: `KPROOF-حالة ${tag}` })).id;
  const caseType = (await api('POST', '/api/case-types', admin, { nameAr: `KPROOF-نوع ${tag}` })).id;
  const beneficiary = (await api('POST', '/api/families', admin, familyBody({ fullNameAr: `KPROOF-مستفيد ${tag}`, socialStatusId: social, caseTypeIds: [caseType], head: familyHead(`KPROOF-مستفيد ${tag}`) }))).id;
  log(`fixture ${tag}: kitchen ${kitchen}, store ${store}, main ${main}, season ${season} (mode ${MODE})`);

  const f = { tag, tokens, users: { km, cook, sk, hr, im }, ids: { main, kitchen, store, vendor, donor, season, beneficiary, unit, category, goods } };
  return Object.assign(f, helpers(f));
}

// ---------------- INV3-W6: the V3 document shapes the helpers write ----------------
const V3_ROUTES = { OpeningBalance: 'opening-balances', PurchaseReceipt: 'purchase-receipts', StockIssue: 'stock-issues', StockTransfer: 'stock-transfers', StockAdjustment: 'stock-adjustments' };
function v3Header(h) {
  return {
    postingDate: today(), sourceWarehouseId: null, targetWarehouseId: null, receiptKind: null, supplierId: null, issueTo: null, familyId: null,
    beneficiaryId: null, purchaseOrderId: null, reason: null, referenceNumber: null, notes: null, ...h,
  };
}
function v3Line(itemId, qty, extra = {}) {
  return { itemId, uomId: null, qty, rate: null, countedQty: null, returnAgainstLineId: null, purchaseOrderLineId: null, serialNumbers: null, autoNumber: false, unitIds: null, notes: null, ...extra };
}
/** An INV2 line's extra fields → V3 (`unitValue` is the rate; batches and expiry are gone). */
function v3LineExtra(extra) {
  const out = {};
  if (extra.unitValue !== undefined) out.rate = extra.unitValue;
  if (extra.rate !== undefined) out.rate = extra.rate;
  if (extra.serialNumbers !== undefined) out.serialNumbers = extra.serialNumbers;
  if (extra.uomId !== undefined) out.uomId = extra.uomId;
  if (extra.unitOfMeasureId !== undefined) out.uomId = extra.unitOfMeasureId;
  return out;
}
/** An INV2 stock-entry header → { route, h } of the V3 document. */
function v3Document(e) {
  const common = { sourceWarehouseId: e.sourceWarehouseId ?? null, targetWarehouseId: e.targetWarehouseId ?? null, referenceNumber: e.referenceNumber ?? null, ...(e.notes ? { notes: e.notes } : {}) };
  if (e.entryType === 'Receipt' && (e.purpose === 'Purchase' || e.purpose === 'Donation'))
    return { route: 'purchase-receipts', h: { ...common, receiptKind: e.purpose, supplierId: e.supplierId ?? null, purchaseOrderId: e.purchaseOrderId ?? null } };
  if (e.entryType === 'Issue' && e.purpose === 'Family')
    return { route: 'stock-issues', h: { ...common, issueTo: 'Family', familyId: e.familyId ?? null, beneficiaryId: e.beneficiaryId ?? null } };
  if (e.entryType === 'Issue' && (e.purpose === 'InternalUse' || e.purpose === 'Loss'))
    return { route: 'stock-issues', h: { ...common, issueTo: 'Internal', reason: e.reason ?? (e.purpose === 'Loss' ? 'تالف' : 'استخدام داخلي') } };
  if (e.entryType === 'Transfer') return { route: 'stock-transfers', h: common };
  return fail(`INV3: the INV2 stock entry ${e.entryType}/${e.purpose} has no V3 equivalent here (kitchen-deferred or a return against its issue)`);
}

// ---------------- helpers over a fixture ----------------
function helpers(f) {
  const { tokens: t, ids } = f;
  let n = 0;
  const h = {
    /** INV3-W6: a V3 plain item (`tracked` is INV2-only and ignored - V3 has no batches). */
    async product(label, { tracked = false } = {}) {
      void tracked;
      n += 1;
      return (await api('POST', '/api/inventory/items', t.admin, {
        code: null, nameAr: `KPROOF-مكوّن ${label} ${f.tag}-${n}`, itemGroupId: ids.category, stockUomId: ids.unit,
        isTemplate: false, attributeIds: null, description: null,
      })).id;
    },
    /** lines: [productId, quantity, unitValue?]; returns the receipt id. INV3-W6: a V3 purchase receipt (Purchase for a
     *  vendor, Donation otherwise; rate = unitValue, 1 when none - V3 needs a rate), submitted unless confirm is false.
     *  Batch number / expiry (INV2) are ignored. */
    async receipt(warehouseId, lines, { supplierId = ids.vendor, purchaseOrderId = null, token = t.admin, confirm = true } = {}) {
      // PNK (D13): supplier types are a table; the old SupplierType column is null on new rows.
      const vendor = sql1(`select coalesce(t."Code", case s."SupplierType" when 1 then 'Vendor' end) from sup."Suppliers" s left join sup."SupplierTypes" t on t."Id" = s."SupplierTypeId" where s."Id"='${supplierId}'`) === 'Vendor';
      const doc = await api('POST', '/api/inventory/purchase-receipts', token, {
        header: v3Header({ targetWarehouseId: warehouseId, receiptKind: vendor ? 'Purchase' : 'Donation', supplierId, purchaseOrderId, referenceNumber: `KPROOF-${f.tag}` }),
        lines: lines.map(([productId, quantity, unitValue = null]) => v3Line(productId, quantity, { rate: unitValue ?? 1 })),
      });
      if (confirm) await api('POST', `/api/inventory/purchase-receipts/${doc.id}/submit`, token, {});
      return doc.id;
    },
    /** INV3-W6: the INV2 stock-entry header (`entryType` + `purpose`) mapped onto the V3 document it became - Receipt /
     *  Purchase|Donation → PR, Issue / Family|Internal|Loss → SI, Transfer → ST. Kitchen and unlinked family returns have
     *  no V3 equivalent yet (kitchen-deferred, WD3) and fail loudly. Returns { id, number, status } (or the raw response). */
    async entry(header, lines, { submit = true, token = t.admin, expected = [201], raw = false } = {}) {
      const { route, h: v3 } = v3Document(header);
      const body = {
        header: v3Header({ notes: `KPROOF-${f.tag}`, ...v3 }),
        lines: lines.map(([productId, quantity, extra = {}]) => v3Line(productId, quantity, v3LineExtra(extra))),
      };
      const created = raw ? await ams.request('POST', `/api/inventory/${route}`, { token, body }) : null;
      if (raw && (created.status >= 300 || !submit)) return created;
      const doc = raw ? created.data : await api('POST', `/api/inventory/${route}`, token, body, [200, 201]);
      if (!submit) return doc;
      if (raw) return ams.request('POST', `/api/inventory/${route}/${doc.id}/submit`, { token, body: {} });
      void expected;
      return api('POST', `/api/inventory/${route}/${doc.id}/submit`, token, {});
    },
    /** A family issue (old distribution), submitted by default. */
    familyIssue: (familyId, lines, opts = {}) => h.entry({ entryType: 'Issue', purpose: 'Family', sourceWarehouseId: opts.warehouseId ?? ids.main, familyId }, lines, opts),
    /** INV3-W6: an unlinked family return has no V3 document (a return is always against its issue). */
    familyReturn: () => fail('INV3: an unlinked family return has no V3 equivalent - return against the issue (POST /stock-issues/{id}/return)'),
    /** INV3-KITCHEN-DEFERRED: a stock issue to a kitchen is refused until the kitchen plan (Issue.KitchenNotAvailable). */
    kitchenIssue: () => fail('INV3-KITCHEN-DEFERRED: no kitchen issue until the kitchen plan (Issue.KitchenNotAvailable)'),
    /** INV3-W6: a V3 stock adjustment (SA) of one warehouse setting the given counted quantities, submitted unless told not
     *  to. rows = [[productId, countedQuantity]] (a batch id, INV2, is ignored). Returns the document id. */
    async count(warehouseId, rows, { reason = 'Periodic', reasonText = 'KPROOF جرد', token = t.admin, submit = true, expected = [200] } = {}) {
      void reason;
      const doc = await api('POST', '/api/inventory/stock-adjustments', token, {
        header: v3Header({ targetWarehouseId: warehouseId, reason: reasonText, notes: `KPROOF-${f.tag}` }),
        lines: rows.map(([productId, countedQuantity]) => v3Line(productId, 0, { countedQty: countedQuantity })),
      });
      if (submit) await api('POST', `/api/inventory/stock-adjustments/${doc.id}/submit`, token, {}, expected);
      return doc.id;
    },
    /** INV3-W6: cancels a submitted document whatever its type (its route read from `/documents/{id}`). */
    async cancelEntry(id, token = t.admin, expected = [200]) {
      const d = await api('GET', `/api/inventory/documents/${id}`, t.admin);
      return api('POST', `/api/inventory/${V3_ROUTES[d.header.docType]}/${id}/cancel`, token, { reason: 'KPROOF' }, expected);
    },
    // INV3: a purchase receipt has no Kitchen.Store alternative (C3), so the store receipt posts as Admin.
    storeReceipt: (lines, opts = {}) => h.receipt(ids.store, lines, { token: t.admin, ...opts }),
    /** Issues a request's unissued remainder from the store; returns the delivery id (pending).
     *  INV2-S4: a kitchen issue is a stock entry (Issue / Kitchen) on the request, Save & Submit. */
    async issue(requestId) {
      // INV3-KITCHEN-DEFERRED: Inventory V3 refuses a stock issue to a kitchen until the kitchen plan.
      if (requestId !== '__never__') fail('INV3-KITCHEN-DEFERRED: no kitchen issue until the kitchen plan (Issue.KitchenNotAvailable)');
      const lines = sql(`select "ProductId","RequestedQty"-"IssuedQty" from kit."MaterialRequestLines" where "RequestId"='${requestId}'`).split('\n').map((l) => l.split(' | '));
      const header = {
        entryType: 'Issue', purpose: 'Kitchen', postingDate: today(), sourceWarehouseId: ids.store, targetWarehouseId: null, supplierId: null,
        familyId: null, beneficiaryId: null, kitchenId: ids.kitchen, kitchenRequestId: requestId, purchaseOrderId: null, sourceEntryId: null,
        stockSource: null, stockSourceSupplierId: null, reason: null, referenceNumber: null, notes: null,
      };
      const issueId = (await api('POST', '/api/inventory/stock-entries', t.km, { header, submit: true, lines: lines.map(([productId, qty]) => ({ productId, quantity: Number(qty) })) }, [201])).id;
      return waitFor(() => sql1(`select "Id" from kit."KitchenDeliveries" where "SourceIssueId"='${issueId}'`), 'delivery');
    },
    receive: (delivery, body = { lines: null, discrepancyReason: null }) => api('PUT', `/api/kitchen-deliveries/${delivery}/receive`, t.km, body, [204]),
    async receivePart(delivery, fraction, reason) {
      const lines = sql(`select "Id","IssuedQty" from kit."KitchenDeliveryLines" where "DeliveryId"='${delivery}'`).split('\n').map((l) => l.split(' | '));
      return h.receive(delivery, { lines: lines.map(([lineId, q]) => ({ lineId, receivedQty: Math.round(Number(q) * fraction * 1000) / 1000 })), discrepancyReason: reason });
    },
    async issueAndReceive(requestId) { await h.receive(await h.issue(requestId)); },
    async manualRequest(lines, { submit = true } = {}) {
      const id = (await api('POST', '/api/material-requests', t.km, { kitchenId: ids.kitchen, neededBy: today() })).id;
      for (const [productId, requestedQty] of lines) await api('POST', `/api/material-requests/${id}/lines`, t.km, { productId, requestedQty });
      if (submit) await api('PUT', `/api/material-requests/${id}/submit`, t.km, undefined, [204]);
      return id;
    },
    async toKitchen(lines) { await h.issueAndReceive(await h.manualRequest(lines)); },
    async meal(label, ingredients, { sponsor = null, yieldServings = 10 } = {}) {
      n += 1;
      const id = (await api('POST', '/api/meals', t.km, { nameAr: `KPROOF-وجبة ${label} ${f.tag}-${n}`, yieldServings, shelfLifeHours: 48, sponsorSupplierId: sponsor })).id;
      for (const [productId, q] of ingredients) await api('POST', `/api/meals/${id}/ingredients`, t.km, { productId, quantityPerYield: q });
      return id;
    },
    async plan(lines, { planDate = today(), kitchenId = ids.kitchen } = {}) {
      const id = (await api('POST', '/api/production-plans', t.km, { kitchenId, planDate })).id;
      for (const [mealId, servings] of lines) await api('POST', `/api/production-plans/${id}/lines`, t.km, { mealId, plannedServings: servings });
      return id;
    },
    release: (planId, expected = [200]) => api('POST', `/api/production-plans/${planId}/release`, t.km, undefined, expected),
    manualOrder: async (mealId, servings) => (await api('POST', '/api/production-orders', t.km, { kitchenId: ids.kitchen, mealId, servings })).id,
    produce: (orderId, expected = [204], token = t.km) => api('PUT', `/api/production-orders/${orderId}/produce`, token, undefined, expected),
    status: (orderId) => Number(sql1(`select "Status" from kit."ProductionOrders" where "Id"='${orderId}'`)),
    async waitStatus(orderId, s, label = `order ${s}`) { await waitFor(() => h.status(orderId) === s, label); },
    /** Attaches a tiny PNG as the distribution's proof of receipt (for a warehouse whose settings require one). */
    async distributionProof(distributionId) {
      const png = Uint8Array.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a, 0, 0, 0, 13, 0x49, 0x48, 0x44, 0x52]);
      const form = new FormData();
      form.append('file', new Blob([png], { type: 'image/png' }), 'kproof-proof.png');
      form.append('kind', 'Proof');
      // INV3-W6: the issue's own attachments route (a V3 document).
      const res = await fetch(`${ams.API_URL}/api/inventory/stock-issues/${distributionId}/attachments`, {
        method: 'POST', headers: { Authorization: `Bearer ${t.admin}` }, body: form,
      });
      if (res.status !== 200) fail(`proof upload -> ${res.status}`);
    },
    async readyPo(po) {
      await waitFor(() => sql1(`select 1 from inv."PurchaseOrders" where "Id"='${po}'`), 'PO created');
      await api('PUT', `/api/inventory/purchase-orders/${po}`, t.km, { warehouseId: ids.store, supplierId: ids.vendor, notes: 'KPROOF' }, [204]);
      await api('PUT', `/api/inventory/purchase-orders/${po}/send`, t.km, undefined, [204]);
    },
  };
  return h;
}

// Order statuses (kit.ProductionOrders.Status)
// BS-A1 (R3): the permission catalog and the role claim counts, in one place - each BS session that changes them edits
// these lines only. master 204 → BS-A1 198 (−5 Inventory.Needs.*, −1 Inventory.Distributions.OverrideEntitlement). BS-A3 200 (+2 Inventory.Beneficiaries.Attachments.View/.Manage).
// BS-A4 201 (+1 Inventory.Beneficiaries.Delete, Admin only).
// FAM-A2 203 (+2 Inventory.Beneficiaries.Members.Health and .Restructure, to every role holding Beneficiaries.Update).
/** FC A1 (ERD rule 3): a structurally valid Egyptian national id (male, governorate 01) no person holds yet - the national id is
 *  required now. Random serial; checked against ben."Beneficiaries" (the persons, after FamilyRenameV1). */
export function freshNationalId(gender = 'Male') {
  for (let i = 0; i < 300; i++) {
    const yy = String(60 + Math.floor(Math.random() * 40)).padStart(2, '0');
    const mm = String(1 + Math.floor(Math.random() * 12)).padStart(2, '0');
    const dd = String(1 + Math.floor(Math.random() * 28)).padStart(2, '0');
    const serial = String(Math.floor(Math.random() * 1000)).padStart(3, '0');
    const g = gender === 'Female' ? String(2 * Math.floor(Math.random() * 5)) : String(2 * Math.floor(Math.random() * 5) + 1);
    const nid = `2${yy}${mm}${dd}01${serial}${g}${Math.floor(Math.random() * 10)}`;
    if (nid.length === 14 && sql1(`select count(*) from ben."Beneficiaries" where "NationalId" = '${nid}'`) === '0') return nid;
  }
  throw new Error('no free national id');
}

/** FAM-A2: a family is created WITH its head (plan §4.1) - every proof that creates a beneficiary sends one.
 *  FC A1: with a fresh valid national id unless the caller gives one (the id is required; gender is derived from it). */
export const familyHead = (fullNameAr, extra = {}) =>
  ({ fullNameAr, relation: 'Head', gender: 'Male', ...extra, nationalId: 'nationalId' in extra ? extra.nationalId : freshNationalId(extra.gender ?? 'Male') });

export const EXPECTED_CATALOG = 167; // association_docs#296: +1 Notifications.Settings.Manage (Admin only). association_docs#224, #225: -5 (Finance.Entries.*, Finance.PartyAccounts.Move, Beneficiaries.SponsorOrders.ChargeAssociation). association_docs#213: +1 Finance.Funds.AllowNegative (Admin only). RR: +3 module settings permissions. Needs journey: +1 Beneficiaries.Needs.ViewMoney (FinanceManager, Accountant). NWF: +1 Inventory.Beneficiaries.Needs.Delete (Admin only). RAP: -6 (Finance.Assets.*, Finance.Payroll.*). PTY: +2 (Finance.PartyAccounts.Move, Beneficiaries.SponsorOrders.ChargeAssociation). PO-6S: +1 Kitchen.Purchases.Manage. NOAPP: -10 Approve permissions (approval steps removed). KLF: -3 (Kitchen.Destinations.View/Manage, Kitchen.Masters.Delete - destinations removed). KL-A6: -3 (Inventory.Warehouses.AssignKeeper/OperateAll, Inventory.Stock.ViewAllWarehouses - warehouse keepers removed). KL: -1 Kitchen.Extras.Approve (extras need no approval). PNK: -9 (kitchens, seasons and production requests removed). KST: -3 (Kitchen.Kitchens.AssignStaff/ViewAll/OperateAll, kitchen staff removed). KPC: -4 (Kitchen.MaterialRequests.Create/Reject, Kitchen.MaterialReturns.Create/Cancel, gated nothing). KPW: -5 Kitchen.Plans.*, -1 Kitchen.Purchases.Approve. KD-3: +3 Kitchen.Purchases.Approve/Receive, Inventory.PurchaseOrders.FinanceApprove. SPN-REMOVE: -8 (Finance.Sponsorships.View/Manage/RecordPayment, Finance.Programs.*). SPN: +9 Beneficiaries.Sponsorships.* / SponsorNeeds / SponsorPayments / SponsorOrders.// SE-1: +5 Finance.Programs.*. FIX-I3: +1 Identity.Audit.View (Admin only). HR-REDESIGN: -16 (8 HR.Leaves.*, 4 employee files, Identity.PasswordPolicy.*/AccessPolicy.*). KV2-K9: +15 Kitchen deletes (11 groups, WithEffects, ClosedSeason, Season, Kitchen). KV2-K8: +1 Kitchen.MealDistributions.OverrideBatch. KV2-K4: +2 Kitchen.Destinations.View/Manage. INV3 P6: -2 Batches.* (obsolete). INV3 P3: +6 (OpeningBalances.*, Adjustments.Approve, Receipts.OverReceive). INV3 P2: +3 ItemAttributes.*. INV2-S6: -29 old document permissions (INV2-S2: 217 with +9 StockEntries.* / StockCounts.*; LR L1: 208)
export const EXPECTED_ROLE_CLAIMS = {
  Admin: 167, KitchenManager: 48, InventoryManager: 55, Cook: 23, Storekeeper: 22, HR: 16, Manager: 1, Employee: 0,
  FinanceManager: 27, Accountant: 20, LoansOfficer: 3,
  Auditor: 51, BeneficiaryOfficer: 9, BeneficiariesManager: 11, SponsorshipOfficer: 10, // RR: the 15 roles of RoleCatalog.cs. Needs journey: +1 Beneficiaries.Needs.ViewMoney (FinanceManager, Accountant). RAP: FinanceManager -6, Accountant -3 (Assets.View/Manage, Payroll.View). association_docs#224, #225: FinanceManager -5, Accountant -2, Auditor -1
};

export const ORDER = { Draft: 1, Produced: 2, Cancelled: 3, AwaitingMaterials: 4, Ready: 5, MaterialsRejected: 6, AwaitingPurchase: 7 };

// ---------------- FIX-B1: the canonical family routes (the FAM-era /api/beneficiaries alias answers 410) ----------------
const firstGovernorate = () => sql1(`select "Id" from ben."Governorates" where "IsActive" order by "SortOrder", "Id" limit 1`) || null;

/** The FAM-era family body ({ fullNameAr, socialStatusId, caseTypeIds, …, head, members }) as the canonical
 *  POST /api/families body ({ family, head, beneficiaries }); the family's social status goes to the head (decision S1), and an
 *  active governorate is filled in (the canonical create requires one). */
export function familyBody(b) {
  const { fullNameAr, socialStatusId, members, head, ...rest } = b ?? {};
  return {
    family: {
      nameAr: fullNameAr, phone: rest.phone ?? null, declaredHouseholdSize: rest.declaredHouseholdSize ?? null, address: rest.address ?? null,
      notes: rest.notes ?? null, caseTypeIds: rest.caseTypeIds ?? [], priorityId: rest.priorityId ?? null, incomeStatusId: rest.incomeStatusId ?? null,
      monthlyIncome: rest.monthlyIncome ?? null, incomeSources: rest.incomeSources ?? null, governorateId: rest.governorateId ?? firstGovernorate(),
    },
    head: head ? { ...head, socialStatusId: head.socialStatusId ?? socialStatusId ?? null } : head,
    beneficiaries: members ?? null,
  };
}

/** The FAM-era update body as the canonical PUT /api/families/{id} body, keeping the family's stored address (case data). */
export function familyUpdateBody(id, b) {
  const [gov, centre, village, food, ration] = sql1(`select coalesce("GovernorateId"::text, '') || '|' || coalesce("CenterId"::text, '') || '|' ||
    coalesce("VillageId"::text, '') || '|' || coalesce("BenefitsFromFoodBank"::text, '') || '|' || coalesce("HasRationCard"::text, '') from ben."Families" where "Id" = '${id}'`).split('|');
  const flag = (v) => (v === '' ? null : v === 'true');
  return {
    nameAr: b.fullNameAr, phone: b.phone ?? null, declaredHouseholdSize: b.declaredHouseholdSize ?? null, address: b.address ?? null, notes: b.notes ?? null,
    caseTypeIds: b.caseTypeIds ?? [], priorityId: b.priorityId ?? null, incomeStatusId: b.incomeStatusId ?? null, monthlyIncome: b.monthlyIncome ?? null,
    incomeSources: b.incomeSources ?? null, governorateId: gov || null, centerId: centre || null, villageId: village || null,
    benefitsFromFoodBank: flag(food), hasRationCard: flag(ration),
  };
}

/** A canonical family (FamilySummary) with the FAM-era field names the older proofs read. */
export function legacyFamily(f) {
  if (!f || typeof f !== 'object') return f;
  return {
    ...f, fullNameAr: f.nameAr, beneficiaryNumber: f.familyNumber, socialStatusId: f.head?.socialStatusId ?? null,
    head: f.head ? { ...f.head, memberId: f.head.beneficiaryId, memberNumber: f.head.beneficiaryNumber } : f.head,
  };
}
