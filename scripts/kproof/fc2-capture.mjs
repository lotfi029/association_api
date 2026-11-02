// FC-FIX-2 (Part B): captures the families module's read responses as raw text - the list with every sort and the main
// filters, the first families' detail / history / needs / money / housing / research, the waiting lists and the case
// lookups - so a build after a performance change can be compared byte for byte.
//   node scripts/kproof/fc2-capture.mjs --out <file.json>                       # capture
//   node scripts/kproof/fc2-capture.mjs --out <file2.json> --compare <file.json> # capture + compare (exit 1 on a diff)
// Reads only. The output holds real dev data: write it OUTSIDE the repository (../backups/), never commit it.
// AMS_API_URL (default :5280).
import { readFileSync, writeFileSync } from 'node:fs';
import { API_URL, fail, log, loginAdmin, run } from '../lib/ams-client.mjs';

const arg = (name) => { const i = process.argv.indexOf(name); return i < 0 ? null : (process.argv[i + 1] ?? true); };
const enc = encodeURIComponent;

const LIST = [
  '/api/families?page=0&pageSize=50',
  '/api/families?page=1&pageSize=50&includeInactive=true',
  '/api/families?page=0&pageSize=50&sort=priorityRank',
  '/api/families?page=0&pageSize=50&sort=membersCount',
  '/api/families?page=0&pageSize=50&sort=netIncome',
  '/api/families?page=0&pageSize=50&sort=openNeedsCost',
  '/api/families?page=0&pageSize=50&hasOrphans=true',
  '/api/families?page=0&pageSize=50&missingIdentity=true',
  '/api/families?page=0&pageSize=50&status=Waiting',
  '/api/families?page=0&pageSize=50&hasOpenNeeds=true',
  `/api/families?page=0&pageSize=50&searchText=${enc('محمد')}`,
  '/api/waiting-list?kind=family',
  '/api/waiting-list?kind=beneficiary',
  '/api/waiting-list?kind=line',
  '/api/waiting-list/counts',
  '/api/families/lookups/need-tree',
  '/api/need-categories/tree',
  ...['governorates', 'centers', 'villages', 'income-types', 'expense-types', 'document-types']
    .map((k) => `/api/families/lookups/case/${k}`),
];

const PER_FAMILY = (id) => [
  `/api/families/${id}`,
  `/api/families/${id}/beneficiaries`,
  `/api/families/${id}/history`,
  `/api/families/${id}/events`,
  `/api/families/${id}/needs`,
  `/api/families/${id}/incomes`,
  `/api/families/${id}/expenses`,
  `/api/families/${id}/housing`,
  `/api/families/${id}/research`,
];

async function get(path, token) {
  const res = await fetch(`${API_URL}${path}`, { headers: { authorization: `Bearer ${token}` } });
  return { status: res.status, total: res.headers.get('x-total-count'), body: await res.text() };
}

run(async () => {
  const out = arg('--out');
  if (!out) fail('--out <file.json> is required');
  const token = await loginAdmin();
  const result = {};
  for (const path of LIST) {
    result[path] = await get(path, token);
  }
  // The richest families first (most needs), then a few by number - deterministic on unchanged data.
  const first = JSON.parse(result['/api/families?page=0&pageSize=50&sort=openNeedsCost'].body);
  const ids = [...new Set(first.slice(0, 8).map((f) => f.id))];
  for (const id of ids) {
    for (const path of PER_FAMILY(id)) {
      result[path] = await get(path, token);
    }
  }
  log(`${Object.keys(result).length} response(s) captured`);
  writeFileSync(out, JSON.stringify(result));
  const base = arg('--compare');
  if (base) {
    const before = JSON.parse(readFileSync(base, 'utf8'));
    let diffs = 0;
    for (const path of Object.keys(before)) {
      const a = JSON.stringify(before[path]);
      const b = JSON.stringify(result[path]);
      if (a !== b) {
        diffs += 1;
        log(`DIFFERENT: ${path} (${before[path]?.status} → ${result[path]?.status})`);
      }
    }
    if (diffs) fail(`${diffs} of ${Object.keys(before).length} response(s) differ`);
    log(`all ${Object.keys(before).length} responses identical`);
  }
});
