// KX (FR-017, exec review R4): captures the R1 production report (JSON + CSV, raw response bytes) of every Produced
// order in one database, so a later build can be compared byte for byte (`--compare <dir>`).
//
//   node scripts/kproof/kx-r1-capture.mjs --out docs/kx-baseline/r1-pre            # capture
//   node scripts/kproof/kx-r1-capture.mjs --out <dir2> --compare docs/kx-baseline/r1-pre
//
// CLOUD only (scripts/cloud-common.sh + load_ams_env): admin@local through ams-client.mjs; AMS_API_URL (default :5280);
// psql on localhost:5544, database AMS_KPROOF_DB (default ams_modular). Read-only: GET requests only. Never prints a
// token or a password.
import { execFileSync } from 'node:child_process';
import { mkdirSync, readFileSync, readdirSync, writeFileSync, existsSync } from 'node:fs';
import { join } from 'node:path';
import { API_URL, loginAdmin, log } from '../lib/ams-client.mjs';

const arg = (name) => { const i = process.argv.indexOf(name); return i > 0 ? process.argv[i + 1] : undefined; };
const out = arg('--out');
const compare = arg('--compare');
if (!out) throw new Error('--out <dir> is required');
const db = process.env.AMS_KPROOF_DB || 'ams_modular';
process.env.PGPASSWORD ??= 'postgres';

const ids = execFileSync('psql', ['-h', 'localhost', '-p', '5544', '-U', 'postgres', '-d', db, '-At', '-c',
  'select "Id" from kit."ProductionOrders" where "Status" = 2 order by "Number"'], { encoding: 'utf8' })
  .split('\n').map((s) => s.trim()).filter(Boolean);
const only = arg('--orders');
const orderIds = only ? ids.filter((id) => only.split(',').includes(id)) : ids;

// The CSV sections as they stood before KX (KX-A5 adds `extras`; it is compared separately).
const SECTIONS = ['quantities', 'ingredients', 'cost', 'money', 'timeline', 'people', 'documents'];
const token = await loginAdmin();
mkdirSync(out, { recursive: true });
async function raw(path) {
  const res = await fetch(API_URL + path, { headers: { Authorization: `Bearer ${token}`, 'Accept-Language': 'ar' } });
  if (res.status !== 200) throw new Error(`GET ${path} -> ${res.status}`);
  return Buffer.from(await res.arrayBuffer());
}
for (const id of orderIds) {
  writeFileSync(join(out, `${id}.json`), await raw(`/api/kitchen/reports/production/${id}`));
  for (const section of SECTIONS) {
    writeFileSync(join(out, `${id}.${section}.csv`), await raw(`/api/kitchen/reports/production/${id}/csv?section=${section}`));
  }
}
log(`captured ${orderIds.length} produced orders (${orderIds.length * (1 + SECTIONS.length)} files) from ${db} into ${out}`);

if (compare) {
  let same = 0; const diff = []; const missing = [];
  for (const f of readdirSync(compare)) {
    const now = join(out, f);
    if (!existsSync(now)) { missing.push(f); continue; }
    if (Buffer.compare(readFileSync(join(compare, f)), readFileSync(now)) === 0) same++; else diff.push(f);
  }
  log(`compare with ${compare}: ${same} byte-identical, ${diff.length} different, ${missing.length} missing`);
  for (const f of diff) log(`  DIFF ${f}`);
  for (const f of missing) log(`  MISSING ${f}`);
  if (diff.length || missing.length) process.exit(1);
}
