// INV3 P4 step 9 (C1): the shapes of the ILendingDirectory-backed Families reads and the Inventory lending reads, after V3,
// against the captures taken before the wipe (docs/inv3-baseline, P0). Field names only (values differ by design): every
// object's key set, recursively, with array elements merged. A captured shape that is empty (no rows then) is skipped.
//   node scripts/kproof/inv3/shape.mjs <familyId> <memberId> <unitId> <lendingId> <supplierId>
import { readFileSync } from 'node:fs';
import { adminToken, api, log, sql1 } from '../proofs/lib.mjs';

const base = 'docs/inv3-baseline';
const summary = JSON.parse(readFileSync(`${base}/capture-summary.json`, 'utf8'));
const [family, member, unit, lending, supplier] = process.argv.slice(2);
const old = { family: '01a1cf11-71c3-704c-9003-f6d797a1d657', member: '01a1cf11-71c3-7c3b-ba88-ad912e398a4a', unit: '01a1cf13-5bed-7c27-960c-7c9c0ec305be', lending: '01a1cf13-5bfe-7c4b-8735-050794f45879', product: '01a1d0fa-2af8-79f1-838f-d7908dad339a', supplier: '01a1d3e6-3c79-73d2-9543-6a525fae0b1d' };

// A map keyed by data (ids, enum names - the facets, the member counts) is a value, not a shape.
const isValueMap = (path, name) => /\.facets\.[a-z]+$/.test(path) || (name === 'fam-lendings-member-counts' && path === '$');
// The plan's own change to the unit DTOs (§2b: the source document instead of the batch) - Inventory-only reads.
const PLANNED = { 'inv-unit-detail': ['batchId', 'sourceReceiptId'], 'inv-units-list': ['batchId'] };
let current = '';
function shape(v, path = '$', out = new Map()) {
  if (Array.isArray(v)) { out.set(`${path}#rows`, new Set([String(v.length)])); for (const x of v) shape(x, `${path}[]`, out); }
  else if (v && typeof v === 'object' && !isValueMap(path, current)) {
    const keys = out.get(path) ?? new Set();
    for (const [k, x] of Object.entries(v)) { keys.add(k); shape(x, `${path}.${k}`, out); }
    out.set(path, keys);
  }
  return out;
}

const admin = await adminToken();
let diffs = 0;
for (const [name, info] of Object.entries(summary)) {
  if (!info.json || name === 'inv-product-history') continue; // product history became the item page (plan §2b) - compared separately
  const path = info.path.replace(old.family, family).replace(old.member, member).replace(old.unit, unit).replace(old.lending, lending).replace(old.supplier, supplier);
  current = name;
  const before = shape(JSON.parse(readFileSync(`${base}/${name}.json`, 'utf8')));
  const after = shape(await api('GET', path, admin));
  const lines = [];
  for (const [p, keys] of before) {
    if (p.endsWith('#rows')) continue;
    if (!after.has(p)) {
      const arr = p.endsWith('[]') ? p.slice(0, -2) : null;
      if (arr && after.get(`${arr}#rows`)?.has('0')) { log(`  (${name} ${p}: no rows now - not comparable)`); continue; }
      if (keys.size) lines.push(`  ${p}: missing now (had ${[...keys].join(',')})`);
      continue;
    }
    const now = after.get(p);
    const gone = [...keys].filter((k) => !now.has(k) && !(PLANNED[name] ?? []).includes(k));
    const added = [...now].filter((k) => !keys.has(k));
    if (gone.length) lines.push(`  ${p}: removed ${gone.join(',')}`);
    if (added.length) lines.push(`  ${p}: added ${added.join(',')}`);
  }
  log(`${lines.length ? 'DIFF' : 'same'} ${name} (${path.replace(/\?.*/, '')})${lines.length ? '\n' + lines.join('\n') : ''}`);
  diffs += lines.filter((l) => l.includes('removed') || l.includes('missing')).length;
}
log(`shape: ${diffs} removed/missing field group(s)`);
process.exit(diffs ? 1 : 0);
