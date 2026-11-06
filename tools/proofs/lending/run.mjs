// LR proof runner (plan §15.7). Builds one tagged world through the API, then runs the phase runners asked for:
//   AMS_KPROOF_DB=ams_modular AMS_KPROOF_CONFIRM=ams_modular node tools/proofs/lending/run.mjs [l2 l3 l4l5 l6b1 l7 fix1 fix2 fix3]
// Prints PASS/FAIL per proof and exits 1 on any failure. The data it creates is tagged KPROOF-LR-<tag> and never committed.
import { log } from '../../../scripts/kproof/proofs/lib.mjs';
import { world } from './lrlib.mjs';
import l2 from './l2.mjs';
import l3 from './l3.mjs';
import l4l5 from './l4l5.mjs';
import l6b1 from './l6b1.mjs';
import l7 from './l7.mjs';
import fix1 from './fix1.mjs';
import fix2 from './fix2.mjs';
import fix3 from './fix3.mjs';

const RUNNERS = { l2, l3, l4l5, l6b1, l7, fix1, fix2, fix3 };
const names = process.argv.slice(2).length ? process.argv.slice(2) : Object.keys(RUNNERS);
const w = await world();
const results = [];
for (const name of names) {
  if (!RUNNERS[name]) throw new Error(`unknown runner ${name}`);
  results.push(...(await RUNNERS[name](w)).map((r) => ({ runner: name, ...r })));
}
const failed = results.filter((r) => !r.pass);
log(`LR: ${results.length - failed.length}/${results.length} passed`);
for (const f of failed) log(`  FAIL ${f.runner} ${f.id}: ${f.error}`);
process.exit(failed.length ? 1 : 0);
