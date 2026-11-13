// KITCHEN-API-FIX (FIX-3, C11/F3): the kitchen regression suite. One node process holds every token.
//
//   LOCAL (Windows):  the admin env copied into this one process, e.g. from PowerShell:
//     $env:AMS_ADMIN_USER=[Environment]::GetEnvironmentVariable('AMS_ADMIN_USER','User')
//     $env:AMS_ADMIN_PASSWORD=[Environment]::GetEnvironmentVariable('AMS_ADMIN_PASSWORD','User')
//     node scripts/kproof/proofs/run.mjs [kw ds ks1 ...]
//   CLOUD (Linux):    source scripts/cloud-common.sh && load_ams_env && node scripts/kproof/proofs/run.mjs
//
// The API must be running (AMS_API_URL, default :5280); AMS_KPROOF_DB names the database (default ams_modular) and
// AMS_KPROOF_CONFIRM must repeat that name (FIX-4 m8 target guard). Each run builds a fresh KPROOF fixture (lib.mjs) and runs the chosen runners (all by
// default) in order; a failing proof is reported and the run goes on. Exit code 1 if anything failed. Prints a summary;
// never prints a password or token.

import { adminToken, api, DB, fixture, log, MODE, sql1 } from './lib.mjs';
import kw from './kw.mjs';
import ds from './ds.mjs';
import ks1 from './ks1.mjs';
import ks2 from './ks2.mjs';
import se1 from './se1.mjs';
import se2 from './se2.mjs';
import se3 from './se3.mjs';
import fix1 from './fix1.mjs';
import fix2 from './fix2.mjs';
import fix4 from './fix4.mjs';
import fix5 from './fix5.mjs';
import fix6 from './fix6.mjs';
import fin1 from './fin1.mjs';
import fin2 from './fin2.mjs';
import fin3 from './fin3.mjs';
import fin4 from './fin4.mjs';
import fin5 from './fin5.mjs';
import fin6 from './fin6.mjs';
import fin7 from './fin7.mjs';
import fin8 from './fin8.mjs';
import fin9 from './fin9.mjs';
import fin10 from './fin10.mjs';
import fin11 from './fin11.mjs';
import fin12 from './fin12.mjs';
import fin13 from './fin13.mjs';
import fin14 from './fin14.mjs';
import fin15 from './fin15.mjs';
import wa from './wa.mjs';
import csv1 from './csv1.mjs';
import rv1 from './rv1.mjs';
import rv2 from './rv2.mjs';
import rv3 from './rv3.mjs';
import rv4 from './rv4.mjs';
import rv5 from './rv5.mjs';
import rv6 from './rv6.mjs';
import da1 from './da1.mjs';
import ld1 from './ld1.mjs';
import kx from './kx.mjs';
import kxf6 from './kxf6.mjs';
import inv2 from './inv2.mjs';
import cat from './cat.mjs';
import uom from './uom.mjs';
import fam from './fam.mjs';
import bs from './bs.mjs';
import fc1 from './fc1.mjs';
import fc2 from './fc2.mjs';
import fc3 from './fc3.mjs';
import ex1 from './ex1.mjs';
import fcfix1 from './fcfix1.mjs';
import fcfix2 from './fcfix2.mjs';
import ex2 from './ex2.mjs';
import rd2 from './rd2.mjs';
import spm from './spm.mjs';
import rvf from './rvf.mjs';
import rvl from './rvl.mjs';
import { refreshTokens } from './rvlib.mjs';

const RUNNERS = { kw, ds, ks1, ks2, se1, se2, se3, fix1, fix2, fix4, fix5, fix6, fin1, fin2, fin3, fin4, fin5, fin6, fin7, fin8, fin9, fin10, fin11, fin12, fin13, fin14, fin15, wa, csv1, rv1, rv2, rv3, rv4, rv5, rv6, da1, ld1, kx, kxf6, bs, fam, fc1, fc2, fc3, ex1, ex2, fcfix1, fcfix2, rd2, spm, inv2, cat, uom, rvf, rvl };
const chosen = process.argv.slice(2).filter((a) => !a.startsWith('--'));
const names = chosen.length ? chosen : Object.keys(RUNNERS);
for (const n of names) if (!RUNNERS[n]) throw new Error(`unknown runner ${n} (known: ${Object.keys(RUNNERS).join(', ')})`);

const started = Date.now();
// FIX-4 (m8): the fixture and ks1 change the global Inventory.KitchenStoreManagedFrom - put it back at the end, also on failure.
const MANAGED_FROM = 'Inventory.KitchenStoreManagedFrom';
const originalManagedFrom = sql1(`select "Value" from inv."Settings" where "Key"='${MANAGED_FROM}'`);
const summary = [];
let f;
try {
  f = await fixture();
  // Finance rev. 2 (L8): the fixture tokens live 15 minutes and the suite now runs longer than that before its later
  // runners (csv1, rv*); refresh them before any runner that starts more than 10 minutes after the last refresh.
  let refreshedAt = Date.now();
  for (const name of names) {
    if (Date.now() - refreshedAt > 10 * 60 * 1000) {
      await refreshTokens(f);
      refreshedAt = Date.now();
    }
    log(`=== ${name}`);
    let results;
    try {
      results = await RUNNERS[name](f);
    } catch (e) {
      results = [{ id: 'setup', title: 'runner setup', pass: false, error: e.message }];
    }
    summary.push({ name, results });
  }
} finally {
  // FIX-6 (n7b): restore only a setting that existed and changed; say truthfully what happened; a failed restore is logged,
  // never thrown - it must not hide the error that got us here.
  try {
    if (!originalManagedFrom) {
      log(`${MANAGED_FROM}: not present before the run - nothing to restore`);
    } else {
      const now = sql1(`select "Value" from inv."Settings" where "Key"='${MANAGED_FROM}'`);
      if (now !== originalManagedFrom) {
        await api('PUT', `/api/inventory/settings/${MANAGED_FROM}`, f?.tokens.admin ?? await adminToken(), { value: originalManagedFrom }, [204]);
        log(`${MANAGED_FROM}: ${now} -> ${originalManagedFrom} (restored)`);
      } else {
        log(`${MANAGED_FROM}: ${originalManagedFrom} (unchanged)`);
      }
    }
  } catch (e) {
    log(`${MANAGED_FROM}: restore to ${originalManagedFrom} FAILED - ${e.message} (put it back by hand)`);
  }
}

const total = summary.reduce((n, s) => n + s.results.length, 0);
const passed = summary.reduce((n, s) => n + s.results.filter((r) => r.pass).length, 0);
console.log('');
console.log(`KITCHEN REGRESSION SUITE - mode ${MODE}, db ${DB}, fixture ${f.tag}, ${Math.round((Date.now() - started) / 1000)} s`);
console.log('| Runner | Proofs | Passed | Failed |');
console.log('|---|---|---|---|');
for (const s of summary) {
  const p = s.results.filter((r) => r.pass).length;
  console.log(`| ${s.name} | ${s.results.length} | ${p} | ${s.results.length - p} |`);
}
console.log(`| **total** | **${total}** | **${passed}** | **${total - passed}** |`);
for (const s of summary) {
  for (const r of s.results.filter((x) => !x.pass)) console.log(`FAIL ${s.name} ${r.id} - ${r.title}: ${r.error}`);
}
process.exit(passed === total ? 0 : 1);
