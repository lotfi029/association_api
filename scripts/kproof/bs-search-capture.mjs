// BS-A1b (REMOVE-NAMEEN-PLAN §4 NE-A1 "check that the Arabic ar_eg_icu search still finds the same rows"): captures the
// ids an Arabic query returns from every search that used to look at an English column too - beneficiaries, employees,
// products, kitchens, suppliers and the global search - so the build after the column drop can be compared row for row.
//   node scripts/kproof/bs-search-capture.mjs --out <file.json>                     # capture
//   node scripts/kproof/bs-search-capture.mjs --out <file2.json> --compare <file.json> # capture + compare (exit 1 on a diff)
// Writes nothing to the database (reads only). CLOUD: scripts/cloud-common.sh + load_ams_env; AMS_API_URL (default :5280).
import { readFileSync, writeFileSync } from 'node:fs';
import { call, fail, log, loginAdmin, run } from '../lib/ams-client.mjs';

const arg = (name) => { const i = process.argv.indexOf(name); return i < 0 ? null : (process.argv[i + 1] ?? true); };
const enc = encodeURIComponent;

// Arabic terms present in the KPROOF data (users.json lastNameAr, the fixture's names).
const QUERIES = {
  beneficiaries: `/api/beneficiaries?includeInactive=true&searchText=${enc('مستفيد')}`,
  employees: `/api/employees?page=0&pageSize=100&searchText=${enc('مدير')}`,
  products: `/api/kitchen/lookups/products?take=100&search=${enc('مكوّن')}`,
  kitchens: `/api/finance/lookups/kitchens?take=100&search=${enc('مطبخ')}`,
  suppliers: `/api/suppliers/lookup?activeOnly=false&search=${enc('مورد')}`,
  globalBeneficiary: `/api/search?take=50&q=${enc('مستفيد')}`,
  globalEmployee: `/api/search?take=50&q=${enc('مدير')}`,
};

const ids = (body) => {
  const rows = Array.isArray(body) ? body : (body.items ?? body.groups?.flatMap((g) => g.items ?? g.hits ?? []) ?? []);
  return rows.map((r) => r.id ?? r.Id).filter(Boolean).sort();
};

run(async () => {
  const out = arg('--out');
  if (!out) fail('--out <file.json> is required');
  const token = await loginAdmin();
  const result = {};
  for (const [name, path] of Object.entries(QUERIES)) {
    const body = await call('GET', path, { token });
    result[name] = ids(body);
    log(`${name}: ${result[name].length} row(s)`);
  }
  writeFileSync(out, JSON.stringify(result, null, 2));
  const base = arg('--compare');
  if (base) {
    const before = JSON.parse(readFileSync(base, 'utf8'));
    let diffs = 0;
    for (const name of Object.keys(QUERIES)) {
      const a = JSON.stringify(before[name]);
      const b = JSON.stringify(result[name]);
      log(`${name}: ${a === b ? 'identical' : 'DIFFERENT'} (${before[name]?.length} → ${result[name].length})`);
      if (a !== b) diffs += 1;
    }
    if (diffs) fail(`${diffs} search(es) differ`);
    log('every Arabic search returns the same rows');
  }
});
