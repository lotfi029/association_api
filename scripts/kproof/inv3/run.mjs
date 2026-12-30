// INV3: the Inventory V3 proof runner (C5 - the pure classes are proved through their endpoints; no test project).
//   node scripts/kproof/inv3/run.mjs [masters ...]
// Uses AMS_API_URL / AMS_KPROOF_DB like the kproof suite (proofs/lib.mjs, with its AMS_KPROOF_CONFIRM guard).
import { adminToken, log } from '../proofs/lib.mjs';
import masters from './masters.mjs';
import engine from './engine.mjs';
import docs from './docs.mjs';
import lending from './lending.mjs';
import reports from './reports.mjs';
import webaf from './webaf.mjs';
import rv from './rv.mjs';
import ua from './ua.mjs';
import po from './po.mjs';
import waits from './waits.mjs';
import items from './items.mjs';
import prices from './prices.mjs';
import suppliers from './suppliers.mjs';
import drafts from './drafts.mjs';
import corrections from './corrections.mjs';
import overview from './overview.mjs';
import exported from './export.mjs';

const RUNNERS = { masters, engine, docs, lending, reports, webaf, rv, ua, po, waits, items, prices, suppliers, drafts, corrections, overview, export: exported };
const chosen = process.argv.slice(2);
const names = chosen.length ? chosen : Object.keys(RUNNERS);
const admin = await adminToken();
let failed = 0;
for (const n of names) {
  log(`=== ${n}`);
  const results = await RUNNERS[n](admin);
  for (const r of results.filter((x) => !x.pass)) { failed++; log(`FAILED ${n} ${r.id}: ${r.error}`); }
  log(`${n}: ${results.filter((x) => x.pass).length}/${results.length} pass`);
}
process.exit(failed ? 1 : 0);
