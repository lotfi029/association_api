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
//   both at a copy to run the suite anywhere but the dev database; never at production.
// - Every run builds its own fixture under a fresh KPROOF tag (kitchen, store, main warehouse, suppliers, season, staff,
//   beneficiary), so runs never depend on each other or on older KPROOF data. KPROOF data only; nothing is deleted.
// - Arabic comes from these JS literals (UTF-8), never a shell argument.

import { execFileSync } from 'node:child_process';
import { existsSync } from 'node:fs';
import { homedir } from 'node:os';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import * as ams from '../../lib/ams-client.mjs';

export const REPO = join(dirname(fileURLToPath(import.meta.url)), '..', '..', '..');
export const { request, log, tempPassword, login } = ams;

// ---------------- mode ----------------
function hasDevContainer() {
  try {
    const names = execFileSync('docker', ['ps', '-a', '--format', '{{.Names}}'], { encoding: 'utf8', stdio: ['ignore', 'pipe', 'ignore'] });
    return names.split(/\r?\n/).includes('ams-modular-postgres');
  } catch { return false; /* no docker */ }
}
// FIX-4 (m8): exactly plan §1 - LOCAL = Windows + the ams-modular-postgres container; CLOUD = Linux + scripts/cloud-common.sh
// + NO ams-modular-postgres container.
// WA (web chain): on Linux the container no longer blocks CLOUD - scripts/cloud-setup.sh itself starts Postgres through
// `docker compose` (container `ams-modular-postgres`) whenever Docker can run, and CLOUD's psql goes through
// localhost:5544 either way, so "Linux + cloud-common.sh" is the whole test.
function detectMode() {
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
  const args = ['-U', 'postgres', '-d', DB, '-At', '-F', ' | ', '-v', 'ON_ERROR_STOP=1', '-c', q];
  const out = MODE === 'LOCAL'
    ? execFileSync('docker', ['exec', 'ams-modular-postgres', 'psql', ...args], { encoding: 'utf8' })
    : execFileSync('psql', ['-h', 'localhost', '-p', '5544', ...args], { encoding: 'utf8', env: process.env });
  return out.trim();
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
function kproofPassword() {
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
export const dayOffset = (n) => cairo(new Date(Date.now() + n * 86400000));

// ---------------- harness ----------------
export function suite(name) {
  const results = [];
  return {
    name,
    results,
    async proof(id, title, fn) {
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
  const category = sql1(`select "Id" from inv."ProductCategories" where "IsActive" order by "CreatedAtUtc" limit 1`);
  const goods = sql1(`select "Id" from inv."ContributionKinds" where "IsActive" and "RoutesToInventory" order by "CreatedAtUtc" limit 1`);
  if (!unit || !category || !goods) fail('KPROOF master data missing (a fractional unit, a category, a goods contribution kind)');
  const mode = sql1(`select "Value" from inv."Settings" where "Key"='Inventory.KitchenStoreManagedFrom'`);
  if (mode === 'Inventory') await api('PUT', '/api/inventory/settings/Inventory.KitchenStoreManagedFrom', admin, { value: 'Both' }, [204]);

  const main = (await api('POST', '/api/inventory/warehouses', admin, { code: `KPR-M-${tag}`, nameAr: `KPROOF-مخزن رئيسي ${tag}`, warehouseType: 'Main', address: null, notes: 'KPROOF suite' })).id;
  const kitchen = (await api('POST', '/api/kitchens', admin, { nameAr: `KPROOF-مطبخ ${tag}`, location: null })).id;
  const store = (await api('POST', '/api/inventory/warehouses', admin, { code: `KPR-S-${tag}`, nameAr: `KPROOF-مخزن المطبخ ${tag}`, warehouseType: 'Main', address: null, notes: 'KPROOF suite', kitchenId: kitchen })).id;
  const vendor = (await api('POST', '/api/suppliers', admin, { nameAr: `KPROOF-مورد ${tag}`, supplierType: 'Vendor', phone: null, email: null, address: null, contactPerson: null, taxNumber: null, notes: 'KPROOF suite' })).id;
  const donor = (await api('POST', '/api/suppliers', admin, { nameAr: `KPROOF-متبرع ${tag}`, supplierType: 'DonorIndividual', phone: null, email: null, address: null, contactPerson: null, taxNumber: null, notes: 'KPROOF suite' })).id;
  for (const u of [km, cook]) await api('POST', `/api/kitchens/${kitchen}/staff`, admin, { employeeId: u.id });
  for (const w of [main, store]) await api('POST', `/api/inventory/warehouses/${w}/keepers`, admin, { employeeId: sk.id });

  const tokens = { admin, km: await userToken(admin, km), cook: await userToken(admin, cook), sk: await userToken(admin, sk), hr: await userToken(admin, hr), im: await userToken(admin, im) };
  const season = (await api('POST', '/api/kitchen/seasons', tokens.km, { kitchenId: kitchen, nameAr: `KPROOF-موسم ${tag}`, startDate: today(), endDate: dayOffset(60) })).id;
  await api('POST', `/api/kitchen/seasons/${season}/activate`, tokens.km, undefined, [204]);
  await waitFor(() => sql1(`select 1 from inv."Warehouses" where "Id"='${store}' and "IsActive"`), 'store active');
  const social = (await api('POST', '/api/social-statuses', admin, { nameAr: `KPROOF-حالة ${tag}` })).id;
  const caseType = (await api('POST', '/api/case-types', admin, { nameAr: `KPROOF-نوع ${tag}` })).id;
  const beneficiary = (await api('POST', '/api/beneficiaries', admin, { fullNameAr: `KPROOF-مستفيد ${tag}`, socialStatusId: social, caseTypeIds: [caseType], head: familyHead(`KPROOF-مستفيد ${tag}`) })).id;
  log(`fixture ${tag}: kitchen ${kitchen}, store ${store}, main ${main}, season ${season} (mode ${MODE})`);

  const f = { tag, tokens, users: { km, cook, sk, hr, im }, ids: { main, kitchen, store, vendor, donor, season, beneficiary, unit, category, goods } };
  return Object.assign(f, helpers(f));
}

// ---------------- helpers over a fixture ----------------
function helpers(f) {
  const { tokens: t, ids } = f;
  let n = 0;
  const h = {
    async product(label, { tracked = false } = {}) {
      n += 1;
      return (await api('POST', '/api/inventory/products', t.admin, {
        sku: null, nameAr: `KPROOF-مكوّن ${label} ${f.tag}-${n}`, categoryId: ids.category, unitOfMeasureId: ids.unit,
        isBatchTracked: tracked, shelfLifeDays: null, description: null,
      })).id;
    },
    /** lines: [productId, quantity, unitValue?, batchNumber?, expiryDate?]; returns the receipt id.
     *  INV2-S4: a receipt is a stock entry (Receipt / Purchase for a vendor, Donation otherwise), Save & Submit (D1). */
    async receipt(warehouseId, lines, { supplierId = ids.vendor, purchaseOrderId = null, token = t.admin, confirm = true } = {}) {
      const vendor = sql1(`select "SupplierType" from sup."Suppliers" where "Id"='${supplierId}'`) === '1';
      const header = {
        entryType: 'Receipt', purpose: vendor ? 'Purchase' : 'Donation', postingDate: today(), sourceWarehouseId: null, targetWarehouseId: warehouseId,
        supplierId, familyId: null, beneficiaryId: null, kitchenId: null, kitchenRequestId: null, purchaseOrderId, sourceEntryId: null,
        stockSource: null, stockSourceSupplierId: null, reason: null, referenceNumber: `KPROOF-${f.tag}`, notes: null,
      };
      const body = { header, submit: confirm, lines: lines.map(([productId, quantity, unitValue = null, batchNumber = null, expiryDate = null]) => ({ productId, quantity, unitValue, batchNumber, expiryDate })) };
      return (await api('POST', '/api/inventory/stock-entries', token, body, [201])).id;
    },
    /** INV2-S4: a stock entry (header fields over a blank header), Save & Submit unless submit is false; returns the
     *  response body ({ id, number, status }) - or the raw response when raw is true (refusal proofs). */
    async entry(header, lines, { submit = true, token = t.admin, expected = [201], raw = false } = {}) {
      const body = {
        header: {
          entryType: null, purpose: null, postingDate: today(), sourceWarehouseId: null, targetWarehouseId: null, supplierId: null, familyId: null,
          beneficiaryId: null, kitchenId: null, kitchenRequestId: null, purchaseOrderId: null, sourceEntryId: null, stockSource: null,
          stockSourceSupplierId: null, reason: null, referenceNumber: null, notes: `KPROOF-${f.tag}`, ...header,
        },
        lines: lines.map(([productId, quantity, extra = {}]) => ({ productId, quantity, ...extra })),
        submit,
      };
      return raw ? ams.request('POST', '/api/inventory/stock-entries', { token, body }) : api('POST', '/api/inventory/stock-entries', token, body, expected);
    },
    /** INV2-S4: a family issue (old distribution), Save & Submit by default. */
    familyIssue: (familyId, lines, opts = {}) => h.entry({ entryType: 'Issue', purpose: 'Family', sourceWarehouseId: opts.warehouseId ?? ids.main, familyId, stockSource: 'Any' }, lines, opts),
    /** INV2-S4: an unlinked family return (old FromBeneficiary return). */
    familyReturn: (familyId, lines, opts = {}) => h.entry({ entryType: 'Receipt', purpose: 'FamilyReturn', targetWarehouseId: opts.warehouseId ?? ids.main, familyId, reason: 'KPROOF' }, lines, opts),
    /** INV2-S4: a kitchen issue on a request (old kitchen issue + confirm); returns the entry id. */
    async kitchenIssue(requestId, lines, { warehouseId = ids.store, token = t.km } = {}) {
      return (await h.entry({ entryType: 'Issue', purpose: 'Kitchen', sourceWarehouseId: warehouseId, kitchenId: ids.kitchen, kitchenRequestId: requestId }, lines, { token })).id;
    },
    /** INV2-S5: a periodic stock count of one warehouse that sets the given rows and is submitted (unless submit is false).
     *  rows = [[productId, countedQuantity, batchId = null]]; a row not in the snapshot is added. Returns the count id. */
    async count(warehouseId, rows, { reason = 'Periodic', reasonText = 'KPROOF جرد', token = t.admin, submit = true, expected = [200] } = {}) {
      const c = await api('POST', '/api/inventory/stock-counts', token, { warehouseId, countDate: today(), isOpening: false, reason, reasonText, notes: `KPROOF-${f.tag}` }, [201]);
      const items = (await api('GET', `/api/inventory/stock-counts/${c.id}`, token)).items;
      const lines = rows.map(([productId, countedQuantity, batchId = null]) => {
        const it = items.find((i) => i.productId === productId && (i.batchId ?? null) === batchId);
        return it ? { itemId: it.id, countedQuantity } : { productId, batchId, countedQuantity };
      });
      await api('PUT', `/api/inventory/stock-counts/${c.id}`, token, { countDate: today(), reason, reasonText, notes: null, lines, removeItemIds: null }, [204]);
      if (submit) await api('POST', `/api/inventory/stock-counts/${c.id}/submit`, token, undefined, expected);
      return c.id;
    },
    cancelEntry: (id, token = t.admin, expected = [204]) => api('POST', `/api/inventory/stock-entries/${id}/cancel`, token, { reason: 'KPROOF' }, expected),
    storeReceipt: (lines, opts = {}) => h.receipt(ids.store, lines, { token: t.km, ...opts }),
    /** Issues a request's unissued remainder from the store; returns the delivery id (pending).
     *  INV2-S4: a kitchen issue is a stock entry (Issue / Kitchen) on the request, Save & Submit. */
    async issue(requestId) {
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
      const res = await fetch(`${ams.API_URL}/api/inventory/stock-entries/${distributionId}/attachments`, {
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

export const EXPECTED_CATALOG = 195; // INV3 P6: -2 Batches.* (obsolete). INV3 P3: +6 (OpeningBalances.*, Adjustments.Approve, Receipts.OverReceive). INV3 P2: +3 ItemAttributes.*. INV2-S6: -29 old document permissions (INV2-S2: 217 with +9 StockEntries.* / StockCounts.*; LR L1: 208)
export const EXPECTED_ROLE_CLAIMS = {
  Admin: 195, KitchenManager: 48, InventoryManager: 68, Cook: 26, Storekeeper: 23, HR: 27, Manager: 7, Employee: 3,
  FinanceManager: 41, Accountant: 25, LoansOfficer: 3,
};

export const ORDER = { Draft: 1, Produced: 2, Cancelled: 3, AwaitingMaterials: 4, Ready: 5, MaterialsRejected: 6, AwaitingPurchase: 7 };
