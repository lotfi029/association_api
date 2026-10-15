// KXF-6 (P6): captures the raw bytes of a fixed set of ProblemDetails responses so a later build can be compared byte for
// byte (`--compare <dir>`). Each body is stored exactly as sent, with only the per-request `"traceId":"…"` member removed.
//   node scripts/kproof/kxf6-problem-capture.mjs --setup                              # once: a Draft adjustment with one line
//   node scripts/kproof/kxf6-problem-capture.mjs --out <dir>                          # capture
//   node scripts/kproof/kxf6-problem-capture.mjs --out <dir2> --compare <dir>         # capture + compare
// --compare reports, per case: identical, or the difference with the new "args" member removed (it must then be identical).
// CLOUD only (scripts/cloud-common.sh + load_ams_env): admin@local through ams-client.mjs; AMS_API_URL (default :5280); psql
// on localhost:5544, database AMS_KPROOF_DB (default ams_modular). Writes: only the --setup adjustment (a KPROOF Draft); every
// captured call is a failing request, which the command decorator rolls back.
import { execFileSync } from 'node:child_process';
import { existsSync, mkdirSync, readFileSync, readdirSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { API_URL, call, fail, log, loginAdmin, run } from '../lib/ams-client.mjs';

const arg = (name) => { const i = process.argv.indexOf(name); return i < 0 ? null : (process.argv[i + 1] ?? true); };
const db = process.env.AMS_KPROOF_DB || 'ams_modular';
const statePath = join(process.env.KXF6_STATE_DIR || '/tmp/claude-0/kxf6', `problem-setup-${db}.json`);
const sql1 = (q) => execFileSync('psql', ['-h', 'localhost', '-p', '5544', '-U', 'postgres', '-d', db, '-Atc', q], { encoding: 'utf8' }).trim();
const zero = '00000000-0000-0000-0000-000000000000';

async function raw(method, path, token, body, lang) {
  const headers = { Accept: 'application/json', Authorization: `Bearer ${token}` };
  if (lang) headers['Accept-Language'] = lang;
  if (body !== undefined) headers['Content-Type'] = 'application/json; charset=utf-8';
  const res = await fetch(API_URL + path, { method, headers, body: body === undefined ? undefined : JSON.stringify(body) });
  const text = (await res.text()).replace(/,"traceId":"[^"]*"/, '');
  return `${res.status}\n${text}`;
}

run(async () => {
  const token = await loginAdmin();
  if (arg('--setup')) {
    const row = sql1(`select s."ProductId"||'|'||s."BatchId"||'|'||s."WarehouseId" from inv."Stock" s join inv."Warehouses" w on w."Id"=s."WarehouseId"
      join inv."Products" p on p."Id"=s."ProductId" where w."KitchenId" is null and w."IsActive" and p."IsBatchTracked" and p."IsActive" and s."Quantity" > 0 order by s."ProductId" limit 1`);
    if (!row) fail('no tracked stock row in an active main warehouse');
    const [productId, batchId, warehouseId] = row.split('|');
    const today = new Date().toISOString().slice(0, 10);
    const id = (await call('POST', '/api/inventory/adjustments', { token, body: { warehouseId, adjustmentDate: today, reason: 'Other', reasonText: 'KPROOF KXF6 args' } })).id;
    await call('POST', `/api/inventory/adjustments/${id}/items`, { token, body: { productId, batchId, countedQuantity: 1 } });
    mkdirSync(join(statePath, '..'), { recursive: true });
    writeFileSync(statePath, JSON.stringify({ adjustmentId: id, productId, batchId }));
    log(`setup: Draft adjustment ${id} with one line (${productId} / ${batchId}) -> ${statePath}`);
    return;
  }
  const out = arg('--out');
  if (!out) fail('--out <dir> is required');
  if (!existsSync(statePath)) fail(`run --setup first (${statePath})`);
  const setup = JSON.parse(readFileSync(statePath, 'utf8'));
  const approved = sql1(`select e."Id" from kit."ProductionExtras" e join kit."ProductionOrders" o on o."Id"=e."ProductionOrderId"
    where e."Status"=2 and o."Status" not in (2,3) order by e."Number" limit 1`);
  if (!approved) fail('no Approved extra on an open order');

  const cases = {
    'kit-404-extra': ['GET', `/api/kitchen/extras/${zero}`],
    'inv-404-receipt': ['GET', `/api/inventory/receipts/${zero}`],
    'fin-404-account': ['GET', `/api/finance/accounts/${zero}`],
    'kit-400-validation': ['POST', '/api/kitchen/extras', {}],
    'kit-409-not-pending': ['PUT', `/api/kitchen/extras/${approved}/approve`, {}],
    'kit-409-reduce-args': ['PUT', `/api/kitchen/extras/${approved}/reduce`, { quantity: 999999, note: 'KPROOF KXF6 args' }],
    'kit-409-reduce-args-en': ['PUT', `/api/kitchen/extras/${approved}/reduce`, { quantity: 999999, note: 'KPROOF KXF6 args' }, 'en'],
    'inv-409-duplicate-line-args': ['POST', `/api/inventory/adjustments/${setup.adjustmentId}/items`, { productId: setup.productId, batchId: setup.batchId, countedQuantity: 2 }],
  };
  mkdirSync(out, { recursive: true });
  for (const [name, [method, path, body, lang]] of Object.entries(cases)) {
    writeFileSync(join(out, `${name}.txt`), await raw(method, path, token, body, lang));
  }
  log(`captured ${Object.keys(cases).length} responses into ${out}`);

  const compare = arg('--compare');
  if (!compare) return;
  let identical = 0, argsOnly = 0, other = 0;
  for (const file of readdirSync(compare).sort()) {
    const before = readFileSync(join(compare, file), 'utf8');
    const after = readFileSync(join(out, file), 'utf8');
    if (before === after) { identical += 1; log(`${file}: byte-identical`); continue; }
    const stripped = after.replace(/,"args":\[[^\]]*\]/, '');
    if (stripped === before) { argsOnly += 1; log(`${file}: identical apart from ${after.match(/"args":\[[^\]]*\]/)[0]}`); continue; }
    other += 1;
    log(`${file}: DIFFERENT\n  before: ${before}\n  after:  ${after}`);
  }
  log(`compare with ${compare}: ${identical} byte-identical, ${argsOnly} identical apart from "args", ${other} different`);
  if (other) process.exitCode = 1;
});
