// RVF-LOW (the items RVF left open): one proof per fixed item. Run it against the build before RVF-LOW first - every proof
// must fail there. Each makes its own KPROOF data through the API and checks against psql or the API log.
//
//   A1   a sponsorship body with `"model": 2.5` (and a mistyped field) is a 400 Request.InvalidBody, never a 500
//   A2   a caller outside the fund never waits on (or holds) another fund's sponsor key - the out-of-scope 404 comes at
//        once while the key is held elsewhere (apply-balance and cancel-credit)
//   A3   the monthly sponsorship dashboard answers an out-of-scope fundId with 404
//   A4   a restructure move asks each blocker probe once, whatever the number of people moved
//   A5   a split family gets an address: the source's when none is given, the given one otherwise
//   A6   a 20-line entry naming batches is checked without a query per line
//   A7   the two unused inventory settings are not listed and can't be updated (404)
//   A9   tracing by the untracked batch number is a 400; a number naming two batches is a 409
//   A10  clearing a sponsor's grace days brings the default back (isDefault)
import { spawn } from 'node:child_process';
import { MODE, api, eq, familyHead, log, ok, sql1, suite } from './lib.mjs';
import { apiLogCount, createAccount, expectError, financeFixture } from './finlib.mjs';

const DB = process.env.AMS_KPROOF_DB ?? 'ams_modular';
const commands = () => apiLogCount('Executed DbCommand');

/** The SponsorLock key (SponsorLock.KeyFor): tag 0x5350 in the high 16 bits, the id's last 6 bytes in the low 48. */
const sponsorKey = (id) => ((0x5350n << 48n) | BigInt(`0x${id.replace(/-/g, '').slice(-12)}`)).toString();

/** Holds a transaction-scoped advisory key in a separate psql session for `seconds`; resolves when the session ends. */
function holdKey(key, seconds) {
  const q = `begin; select pg_advisory_xact_lock(${key}); select pg_sleep(${seconds}); commit;`;
  const local = MODE === 'LOCAL';
  const child = local
    ? spawn('docker', ['exec', 'ams-modular-postgres', 'psql', '-U', 'postgres', '-d', DB, '-c', q], { stdio: 'ignore' })
    : spawn('psql', ['-h', 'localhost', '-p', '5544', '-U', 'postgres', '-d', DB, '-c', q], { stdio: 'ignore', env: process.env });
  return new Promise((resolve) => child.on('exit', resolve));
}

async function waitHeld(key) {
  for (let i = 0; i < 40; i++) {
    if (sql1(`select count(*) from pg_locks where locktype = 'advisory' and granted
      and ((classid::bigint << 32) | objid::bigint) = ${key}`) !== '0') return;
    await new Promise((r) => setTimeout(r, 100));
  }
  throw new Error('the advisory key was never held');
}

async function timed(fn) {
  const t0 = Date.now();
  const r = await fn();
  return { r, ms: Date.now() - t0 };
}

export default async function rvl(f) {
  const s = suite('rvl');
  const admin = f.tokens.admin;
  const tag = `RVL${Date.now().toString(36).toUpperCase()}`;
  const today = sql1(`select (now() at time zone 'Africa/Cairo')::date`);
  const cur = `${today.slice(0, 7)}-01`;
  const fin = await financeFixture(f, { scoped: true }); // the kitchen accountant sees the Kitchen fund only
  const outsider = fin.tokens.kitchenaccountant;

  // a fresh fund the outsider can't see, an account, a sponsor and a family
  const fundId = (await api('POST', '/api/finance/funds', admin, { code: `RL${Date.now().toString(36).slice(-6).toUpperCase()}`, nameAr: `KPROOF-صندوق ${tag}`, notes: 'KPROOF rvl' }, [201])).id;
  const account = await createAccount(admin, { nameAr: `KPROOF-خزينة ${tag}`, fundId, date: `${cur.slice(0, 8)}01` });
  const sponsor = (await api('POST', '/api/suppliers', admin, {
    nameAr: `KPROOF-كافل ${tag}`, supplierType: 'DonorIndividual', phone: '01000000' + String(Math.floor(Math.random() * 900) + 100),
    email: null, address: null, contactPerson: null, taxNumber: null, notes: 'KPROOF rvl' }, [201])).id;
  const family = sql1(`select "Id" from ben."Families" where "Status" = 1 and "MergedIntoId" is null order by "CreatedAtUtc" desc limit 1`);
  const sponsorshipBody = (extra = {}) => ({ model: 2, sponsorSupplierId: sponsor, familyId: family, beneficiaryId: null, fundId, categoryId: null,
    monthlyAmount: 300, startMonth: cur, endMonth: null, needLineId: null, markNeedSponsored: false, notes: 'KPROOF rvl', ...extra });

  await s.proof('A1', 'a body with "model": 2.5 or a mistyped field is a 400, never a 500', async () => {
    // 2.5 is not the monthly model, so the body is read as the legacy create - which refuses it as a 400 (its own validation)
    await expectError('POST', '/api/finance/sponsorships', admin, sponsorshipBody({ model: 2.5 }), 400);
    await expectError('POST', '/api/finance/sponsorships', admin, sponsorshipBody({ monthlyAmount: 'ثلاثمائة' }), 400, 'Request.InvalidBody');
  });

  await s.proof('A2', 'an outsider gets its 404 at once while the sponsor key is held elsewhere', async () => {
    await api('POST', '/api/finance/sponsorships', admin, sponsorshipBody(), [201]);
    const payment = await api('POST', `/api/finance/sponsors/${sponsor}/payments`, admin, {
      amount: 300, date: today, accountId: account, paymentMethod: 'Cash', reference: null, notes: 'KPROOF rvl', month: cur, monthAmount: 300 }, [201]);
    const key = sponsorKey(sponsor);
    const held = holdKey(key, 6);
    await waitHeld(key);
    const apply = await timed(() => expectError('POST', `/api/finance/sponsors/${sponsor}/apply-balance`, outsider,
      { month: cur, amount: 10, fundId }, 404, 'Finance.FundNotFound'));
    const cancel = await timed(() => expectError('POST', `/api/finance/sponsor-credits/${payment.creditId}/cancel`, outsider, undefined, 404, 'Sponsorship.CreditNotFound'));
    log(`rvl A2: key ${key} held; apply-balance 404 in ${apply.ms} ms, cancel-credit 404 in ${cancel.ms} ms`);
    ok(apply.ms < 3000, `apply-balance did not wait on the held key (${apply.ms} ms)`);
    ok(cancel.ms < 3000, `cancel-credit did not wait on the held key (${cancel.ms} ms)`);
    await held;
  });

  await s.proof('A3', 'the monthly dashboard answers an out-of-scope fundId with 404', async () => {
    await expectError('GET', `/api/finance/sponsorships/month?fundId=${fundId}`, outsider, undefined, 404, 'Finance.FundNotFound');
    await api('GET', `/api/finance/sponsorships/month?fundId=${fundId}`, admin, undefined, [200]);
  });

  // ── Beneficiaries ──────────────────────────────────────────────────────────────────────────────────────────────────
  const caseType = sql1(`select "Id" from ben."CaseTypes" where "IsActive" order by "CreatedAtUtc" limit 1`);
  const gov1 = sql1(`select "Id" from ben."Governorates" where "IsActive" order by "Code" limit 1`);
  const gov2 = sql1(`select "Id" from ben."Governorates" where "IsActive" order by "Code" offset 1 limit 1`);
  const register = async (label, sons) => {
    const id = (await api('POST', '/api/families', admin, {
      family: { nameAr: `KPROOF-أسرة ${label} ${tag}`, phone: null, declaredHouseholdSize: null, address: null, notes: null, caseTypeIds: [caseType],
        priorityId: null, incomeStatusId: null, monthlyIncome: null, incomeSources: null, governorateId: gov1 },
      head: familyHead(`KPROOF-عائل ${label} ${tag}`),
      beneficiaries: Array.from({ length: sons }, (_, i) => familyHead(`KPROOF-ابن ${i + 1} ${label} ${tag}`, { relation: 'Son' })),
    }, [201])).id;
    const sonIds = sql1(`select string_agg("Id"::text, ',' order by "BeneficiaryNumber") from ben."Beneficiaries" where "FamilyId" = '${id}' and not "IsHead"`).split(',');
    return { id, sons: sonIds };
  };
  // a split's new head carries no relation (it heads the new family); everyone else is a Son of the target's head
  const move = (src, ids, target) => api('POST', `/api/families/${src}/members/move`, admin, {
    beneficiaryIds: ids, relations: ids.filter((b) => b !== target.newFamily?.headMemberId).map((b) => ({ beneficiaryId: b, relation: 'Son' })), target,
    reasonKind: 'Other', reasonText: 'KPROOF rvl' });

  await s.proof('A4', 'a move asks each blocker probe once, whatever the number of people moved', async () => {
    const dest = await register('هدف', 0);
    const a = await register('نقل-1', 1);
    const b = await register('نقل-4', 4);
    // the Inventory lending probe is the one that reads "LendingItems" during a move: count its queries in the API log
    const probeReads = () => apiLogCount('"LendingItems"');
    let c0 = probeReads();
    await move(a.id, a.sons, { existingFamilyId: dest.id, newFamily: null });
    const one = probeReads() - c0;
    c0 = probeReads();
    await move(b.id, b.sons, { existingFamilyId: dest.id, newFamily: null });
    const four = probeReads() - c0;
    log(`rvl A4: lending-probe queries for a 1-person move ${one}, a 4-person move ${four}`);
    ok(one >= 1, 'the probe is asked');
    eq(four, one, 'four people cost the probe the same as one');
  });

  await s.proof('A5', "a split family gets the source's address, or the one given", async () => {
    const src = await register('فصل', 2);
    const r1 = await move(src.id, [src.sons[0]], { existingFamilyId: null, newFamily: { nameAr: `KPROOF-أسرة مفصولة ${tag}`, phone: null,
      declaredHouseholdSize: 1, address: null, notes: null, caseTypeIds: [caseType], priorityId: null, incomeStatusId: null, monthlyIncome: null,
      incomeSources: null, headMemberId: src.sons[0] } });
    eq(sql1(`select coalesce("GovernorateId"::text, '') from ben."Families" where "Id" = '${r1.targetFamilyId}'`), gov1, "the source's governorate");
    const r2 = await move(src.id, [src.sons[1]], { existingFamilyId: null, newFamily: { nameAr: `KPROOF-أسرة مفصولة 2 ${tag}`, phone: null,
      declaredHouseholdSize: 1, address: null, notes: null, caseTypeIds: [caseType], priorityId: null, incomeStatusId: null, monthlyIncome: null,
      incomeSources: null, headMemberId: src.sons[1], governorateId: gov2 } });
    eq(sql1(`select coalesce("GovernorateId"::text, '') from ben."Families" where "Id" = '${r2.targetFamilyId}'`), gov2, 'the given governorate');
  });

  // ── Inventory ──────────────────────────────────────────────────────────────────────────────────────────────────────
  await s.proof('A6', 'a 20-line entry naming its batches is checked without a query per line', async () => {
    const p = await f.product('BATCHES', { tracked: true });
    const expiry = sql1(`select ((now() at time zone 'Africa/Cairo')::date + 90)::text`);
    await f.receipt(f.ids.main, Array.from({ length: 20 }, (_, i) => [p, 1, 1, `RVL-${tag}-${i + 1}`, expiry]), { supplierId: f.ids.donor });
    const batches = sql1(`select string_agg("Id"::text, ',' order by "BatchNumber") from inv."ProductBatches" where "ProductId" = '${p}'`).split(',');
    eq(batches.length, 20, 'twenty batches');
    const draft = async (lines) => {
      const c0 = commands();
      await f.entry({ entryType: 'Issue', purpose: 'Family', sourceWarehouseId: f.ids.main, familyId: f.ids.beneficiary, stockSource: 'Any' },
        lines.map((b) => [p, 1, { batchId: b }]), { submit: false });
      return commands() - c0;
    };
    const two = await draft(batches.slice(0, 2));
    const twenty = await draft(batches);
    log(`rvl A6: commands for a draft naming 2 batches ${two}, 20 batches ${twenty}`);
    ok(twenty - two <= 3, `18 more lines add at most 3 commands, not a query each (${two} → ${twenty})`);
  });

  await s.proof('A7', 'the unused inventory settings are not listed and refuse an update', async () => {
    const keys = (await api('GET', '/api/inventory/settings', admin)).map((x) => x.key);
    ok(!keys.includes('Inventory.DefaultWarehouseId') && !keys.includes('Inventory.TransactionRetentionYears'), 'neither is listed');
    ok(keys.includes('Inventory.ExpiryWarningDays'), 'the others still are');
    await expectError('PUT', '/api/inventory/settings/Inventory.TransactionRetentionYears', admin, { value: '5' }, 404, 'Setting.NotFound');
    await expectError('PUT', '/api/inventory/settings/Inventory.DefaultWarehouseId', admin, { value: '(none)' }, 404, 'Setting.NotFound');
  });

  await s.proof('A9', 'tracing the untracked number is a 400; a number naming two batches is a 409', async () => {
    const plain = await f.product('PLAIN');
    await f.receipt(f.ids.main, [[plain, 2, 1]], { supplierId: f.ids.donor });
    await f.receipt(f.ids.main, [[plain, 2, 3]], { supplierId: f.ids.donor });
    await expectError('GET', `/api/inventory/reports/batch-traceability?productId=${plain}&batchNumber=${encodeURIComponent('(none)')}`, admin, undefined, 400, 'Batch.UntrackedNumber');
    const tracked = await f.product('TWICE', { tracked: true });
    const expiry = sql1(`select ((now() at time zone 'Africa/Cairo')::date + 90)::text`);
    const number = `RVL-DUP-${tag}`;
    await f.receipt(f.ids.main, [[tracked, 1, 1, number, expiry]], { supplierId: f.ids.donor });
    // an old batch kept inactive (BR-007: never deleted) lets the same number be received again
    sql1(`update inv."ProductBatches" set "IsActive" = false where "ProductId" = '${tracked}' and "BatchNumber" = '${number}' returning 1`);
    await f.receipt(f.ids.main, [[tracked, 1, 1, number, expiry]], { supplierId: f.ids.donor });
    eq(sql1(`select count(*) from inv."ProductBatches" where "ProductId" = '${tracked}' and "BatchNumber" = '${number}'`), '2', 'two batches share the number');
    await expectError('GET', `/api/inventory/reports/batch-traceability?productId=${tracked}&batchNumber=${encodeURIComponent(number)}`, admin, undefined, 409, 'Batch.AmbiguousNumber');
  });

  await s.proof('A10', "clearing a sponsor's grace days brings the default back", async () => {
    await api('PUT', `/api/finance/sponsors/${sponsor}/settings`, admin, { graceDays: 5 }, [204]);
    const custom = await api('GET', `/api/finance/sponsors/${sponsor}/settings`, admin);
    eq(`${custom.graceDays}/${custom.isDefault}`, '5/false', 'the custom value');
    await api('PUT', `/api/finance/sponsors/${sponsor}/settings`, admin, { graceDays: null }, [204]);
    const back = await api('GET', `/api/finance/sponsors/${sponsor}/settings`, admin);
    eq(back.isDefault, true, 'the default again');
    eq(sql1(`select count(*) from fin."SponsorSettings" where "SupplierId" = '${sponsor}'`), '0', 'no own row');
  });

  return s.results;
}
