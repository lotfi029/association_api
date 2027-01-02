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

import { adminToken, api, DB, eq, fixture, log, MODE, sql1, suite } from './lib.mjs';
import fin1 from './fin1.mjs';
import fin2 from './fin2.mjs';
import fin3 from './fin3.mjs';
import fin6 from './fin6.mjs';
import fin7 from './fin7.mjs';
import fin8 from './fin8.mjs';
import fin9 from './fin9.mjs';
import fin10 from './fin10.mjs';
import fin15 from './fin15.mjs';
import wa from './wa.mjs';
import csv1 from './csv1.mjs';
import rv1 from './rv1.mjs';
import rv2 from './rv2.mjs';
import sec3 from './sec3.mjs';
import rv3 from './rv3.mjs';
import rv5 from './rv5.mjs';
import rv6 from './rv6.mjs';
import da1 from './da1.mjs';
import ld1 from './ld1.mjs';
import inv2 from './inv2.mjs';
import cat from './cat.mjs';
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
import rvf from './rvf.mjs';
import rvl from './rvl.mjs';
import fixid from './fixid.mjs';
import spn1 from './spn1.mjs';
import spn2 from './spn2.mjs';
import spn3 from './spn3.mjs';
import spn4 from './spn4.mjs';
import spn5 from './spn5.mjs';
import spn6 from './spn6.mjs';
import spn7 from './spn7.mjs';
import rap from './rap.mjs';
import lwo1 from './lwo1.mjs';
import lpd1 from './lpd1.mjs';
import frd from './frd.mjs';
import nwf from './nwf.mjs';
import op71 from './op71.mjs';
import op80 from './op80.mjs';
import op120 from './op120.mjs';
import op122 from './op122.mjs';
import rr from './rr.mjs';
import hrlist from './hrlist.mjs';
import hrdetail from './hrdetail.mjs';
import hredit from './hredit.mjs';
import hrroles from './hrroles.mjs';
import hrexcept from './hrexcept.mjs';
import hrreset from './hrreset.mjs';
import hrmap from './hrmap.mjs';
import hrdelrole from './hrdelrole.mjs';
import hrrestore from './hrrestore.mjs';
import hrstale from './hrstale.mjs';
import pfd1 from './pfd1.mjs';
import acw1 from './acw1.mjs';
import fbl1 from './fbl1.mjs';
import fdp1 from './fdp1.mjs';
import sum1 from './sum1.mjs';
import fck1 from './fck1.mjs';
import ffl1 from './ffl1.mjs';
import src1 from './src1.mjs';
import reg1 from './reg1.mjs';
import rvp1 from './rvp1.mjs';
import cat1 from './cat1.mjs';
import fmo1 from './fmo1.mjs';
import dft1 from './dft1.mjs';
import cfd1 from './cfd1.mjs';
import mcb1 from './mcb1.mjs';
import sfd1 from './sfd1.mjs';
import mfd1 from './mfd1.mjs';
import pkt1 from './pkt1.mjs';
import fcu1 from './fcu1.mjs';
import exf1 from './exf1.mjs';
import exb1 from './exb1.mjs';
import exk1 from './exk1.mjs';
import expdf from './expdf.mjs';
import ntf from './ntf.mjs';
import ntfset from './ntfset.mjs';
import ntfinv from './ntfinv.mjs';
import ntfrcv from './ntfrcv.mjs';
import ntffam from './ntffam.mjs';
import ntfspn from './ntfspn.mjs';
import ntfkl from './ntfkl.mjs';
import ntfkm from './ntfkm.mjs';
import ntffin from './ntffin.mjs';
import ntfemp from './ntfemp.mjs';
import ntfopen from './ntfopen.mjs';
import ntfpush from './ntfpush.mjs';
import { apiLogCount } from './finlib.mjs';
import { refreshTokens } from './rvlib.mjs';

// KV2-K0 (E5): runners whose PURPOSE is a kitchen feature KV2 removes. They called the old production-plan / production-order
// / delivery / kitchen-stock routes (now 410 Gone) and the INV3-deferred issue helpers that already failed on the inv-v3 base.
// The kv2 runners (scripts/kproof/kv2/run.mjs) prove the replacements. Kept here so the regression total stays honest.
export const RETIRED = {
  // PTY close-out (E2): four runners that failed at setup in the P5 full run because the features they prove are gone.
  ds: 'INV3: reads inv."Stock" and batches (the pre-V3 stock engine); V3 has one stock engine with StockBalances and no batches - inv2/cat/the INV3 proofs cover it',
  fin11: 'association_docs#319 (2027-01): each of its proofs was already retired in lib.mjs (half rest on a removed step such as the approval, half on figures that need a rewrite), and nothing reads its loans any more',
  fin12: 'association_docs#224 (2026-12): the simple entries and their open amounts were removed (410 Finance.RouteGone); fcu1 proves the removal, fin15 9 kept the one rule that is about documents',
  pty: 'association_docs#225 (2026-12): the party accounts, their ledger and their moves were removed (410 Finance.RouteGone); fcu1 proves the removal and the rules that stayed (stopped sponsor, merged family, deletion, supplier types), pkt1 / fmo1 the money of a program and a family',
  fin13: 'RAP 2026-12: fixed assets removed (the routes, rules and permissions are gone; the rap runner proves the removal)',
  fin14: 'RAP 2026-12: payroll removed (the routes, rules and permissions are gone; the rap runner proves the removal)',
  fin4: 'NOAPP: grants Finance.Transactions.Approve, removed with the approval engine (no approve route, 410 Approval.RouteGone); posting is the submit - fin1-fin3/fin6 prove it',
  rv4: 'KPC/PNK: needs /api/material-requests (410 Kitchen.RouteGone) and kitchens; the kitchen material-request flow was removed',
  uom: 'INV3: proves V2 multi-unit balances per (item, unit), batches and /api/inventory/products; V3 has one stock unit per item (other units only through a conversion) and no batches',
  fin5: 'SPN-REMOVE: the old Finance installment sponsorships (/api/finance/sponsorships) were removed - spn1-spn5 prove the new engine',
  fixs1: 'SPN-REMOVE: the Monthly sponsorship late rule (/api/finance/sponsors/*) was removed',
  spm: 'SPN-REMOVE: the Monthly sponsorship model (SPM) was removed',
  prg1: 'SPN-REMOVE: SE programs (/api/finance/programs) were removed', prg2: 'SPN-REMOVE: SE support entries were removed',
  prg3: 'SPN-REMOVE: SE program orders were removed', prg4: 'SPN-REMOVE: SE program insight was removed',
  kw: 'KW plan release -> materials -> produce: /api/production-plans/{id}/release, /api/production-orders/{id}/produce, /api/kitchen-deliveries/{id}/receive',
  ks1: 'KS kitchen store separation + staff dashboard: old /api/kitchen/stock, issue helper (INV3-deferred)',
  ks2: 'KS meal sponsor (D2 removes it), /api/kitchen/meals/{id}/availability, /api/kitchen/production-requests (old shape)',
  se1: 'SE seasons with old production plans/orders: /api/production-plans, /api/production-orders/{id}/cancel',
  se2: 'SE split release + top-up: /api/production-orders/{id}/request-materials, /api/production-plans/{id}/release',
  se3: 'SE R1/R2 on orders: /api/kitchen/reports/production/{orderId}, /production-plan/{planId}',
  fix1: 'FIX-1 PO close-short / readiness on orders: /api/production-orders/*, /api/production-plans/*',
  fix2: 'FIX-2 PO variance / CSV on orders: /api/kitchen/reports/production/{orderId}(/csv)',
  fix4: 'FIX-4 expiry cut-off / zero shares: /api/production-plans/{id}/requirements, release',
  fix5: 'FIX-5 meal cost / batch money: /api/production-orders/{id}/meal-cost, /batch-money',
  fix6: 'FIX-6 servings per batch / lock rule on orders: /api/production-orders/{id}/produce, /api/kitchen-deliveries/{id}',
  kx: 'FR-017 extras on orders: /api/kitchen/extras (re-pointed to lines in K6; kv2 k6 proves them)',
  kxf6: 'extras follow-ups on orders: /api/kitchen/extras/*',
};

const RUNNERS = { fin1, fin2, fin3, fin6, fin7, fin8, fin9, fin10, fin15, wa, csv1, rv1, rv2, rv3, rv5, rv6, da1, ld1, bs, fam, fc1, fc2, fc3, ex1, ex2, fcfix1, fcfix2, rd2, inv2, cat, rvf, rvl, fixid, sec3, spn1, spn2, spn3, spn4, spn5, spn6, spn7, rap, lwo1, lpd1, frd, nwf, op71, op80, op120, op122, rr, pfd1, acw1, fbl1, fdp1, sum1, fck1, src1, reg1, rvp1, cat1, fmo1, dft1, cfd1, mcb1, sfd1, ffl1, mfd1, pkt1, fcu1, exf1, exb1, exk1, expdf, hrlist, hrdetail, hredit, hrroles, hrexcept, hrreset, hrmap, hrdelrole, hrrestore, hrstale, ntf, ntfset, ntfinv, ntfrcv, ntffam, ntfspn, ntfkl, ntfkm, ntffin, ntfemp, ntfopen, ntfpush };
const chosen = process.argv.slice(2).filter((a) => !a.startsWith('--'));
const names = chosen.length ? chosen : Object.keys(RUNNERS);
for (const n of names) if (RETIRED[n]) throw new Error(`runner ${n} is retired (KV2): ${RETIRED[n]}`);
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
  // association_docs#296: every record the notification runners made was told to who «ما يصلني» offers its kind to.
  if (names.some((n) => n.startsWith('ntf'))) {
    const s = suite('ntfkinds');
    await s.proof(1, 'Each kind is offered to who its records are told to', async () => eq(apiLogCount('offers them to'), 0, 'the API log'));
    summary.push({ name: 'ntfkinds', results: s.results });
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
