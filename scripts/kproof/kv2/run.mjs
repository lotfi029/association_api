// KV2: the Kitchen V2 proof runner.   node scripts/kproof/kv2/run.mjs [k3 k4 ...]
// Uses AMS_API_URL / AMS_KPROOF_DB like the kproof suite (proofs/lib.mjs, with its AMS_KPROOF_CONFIRM guard). Runs
// check-readiness-lock.mjs first (the lock-order gate).
import { execFileSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';
import { adminToken, log } from '../proofs/lib.mjs';
import k3 from './k3.mjs';
import k4 from './k4.mjs';
import k5 from './k5.mjs';
import k6 from './k6.mjs';
import k7 from './k7.mjs';
import k8 from './k8.mjs';
import k9 from './k9.mjs';
import k10 from './k10.mjs';
import kz from './kz.mjs';
import rv from './rv.mjs';
import kw from './kw.mjs';
import kfix from './kfix.mjs';
import kr from './kr.mjs';
import kn from './kn.mjs';
import kd from './kd.mjs';
import koc from './koc.mjs';
import kpw from './kpw.mjs';
import kh from './kh.mjs';
import msp from './msp.mjs';
import pnk from './pnk.mjs';
import kl from './kl.mjs';
import kla6 from './kla6.mjs';
import mcs from './mcs.mjs';
import klf from './klf.mjs';
import int from './int.mjs';
import rvw from './rvw.mjs';
import krp from './krp.mjs';
import kro from './kro.mjs';

const RUNNERS = { k3, k4, k5, k6, k7, k8, k9, k10, kz, rv, kw, kfix, kr, kd, kn, koc, kpw, kh, msp, pnk, kl, kla6, mcs, klf, int, krp, rvw, kro };
// KPW (2026-12-02): whole runners that drive the removed planning / production-run routes (410). kpw and koc prove the
// replacements (start, finish, manual return, purchase orders per line, other costs). Their source stays as history.
const RETIRED = {
  k5: 'KPW: operational / meal plans and the plan-end job removed (410)',
  k7: 'KPW: production runs, close-out and close-short removed (410) - kpw proves start/finish/return',
  k8: 'KPW: its fixture produces through the removed production-runs route',
  k9: 'KPW: its fixture produces through the removed production-runs route',
  k10: 'KPW: its fixture uses the removed plans and production runs',
  kfix: 'KPW: its fixture produces through the removed production-runs route',
  k3: 'PNK: kitchens, seasons and production requests removed (410) - pnk proves the stand-alone line',
  k4: 'PNK: kitchens, seasons and production requests removed (410) - pnk proves the stand-alone line',
  k6: 'PNK: kitchens, seasons and production requests removed (410) - pnk proves the stand-alone line',
  kz: 'PNK: kitchens, seasons and production requests removed (410) - pnk proves the stand-alone line',
  rv: 'PNK: kitchens, seasons and production requests removed (410) - pnk proves the stand-alone line',
  kw: 'PNK: kitchens, seasons and production requests removed (410) - pnk proves the stand-alone line',
  kr: 'PNK: kitchens, seasons and production requests removed (410) - pnk proves the stand-alone line',
  kd: 'PNK: kitchens, seasons and production requests removed (410) - pnk proves the stand-alone line',
  kn: 'PNK: kitchens, seasons and production requests removed (410) - pnk proves the stand-alone line',
  koc: 'PNK: kitchens, seasons and production requests removed (410) - pnk proves the stand-alone line',
  kpw: 'PNK: kitchens, seasons and production requests removed (410) - pnk proves the stand-alone line',
  kh: 'PNK: kitchens, seasons and production requests removed (410) - pnk proves the stand-alone line',
  msp: 'PNK: kitchens, seasons and production requests removed (410) - pnk proves the stand-alone line',
};
// FIX: fileURLToPath (a URL pathname is /D:/... on Windows).
execFileSync('node', [fileURLToPath(new URL('../check-readiness-lock.mjs', import.meta.url))], { stdio: 'inherit' });
const chosen = process.argv.slice(2);
const names = chosen.length ? chosen : Object.keys(RUNNERS).filter((n) => !RETIRED[n]);
const admin = await adminToken();
let failed = 0;
const totals = [];
for (const n of names) {
  if (!RUNNERS[n]) throw new Error(`unknown runner ${n} (known: ${Object.keys(RUNNERS).join(', ')})`);
  if (RETIRED[n]) { log(`RETIRED ${n} (${RETIRED[n]})`); continue; }
  log(`=== ${n}`);
  const results = await RUNNERS[n](admin);
  for (const r of results.filter((x) => !x.pass)) { failed++; log(`FAILED ${n} ${r.id}: ${r.error}`); }
  totals.push(`${n}: ${results.filter((x) => x.pass).length}/${results.length}`);
  log(`${n}: ${results.filter((x) => x.pass).length}/${results.length} pass`);
}
log(`KV2 runners: ${totals.join(', ')}`);
process.exit(failed ? 1 : 0);
